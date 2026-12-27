#include "runtime.h"

#include "log.h"
#include "net.h"
#include "notify.h"
#include "platform_abi.h"
#include "overlay_ui.h"
#include "steam_sns_adapter.h"
#include "ui_text.h"

#include <windows.h>

#include <chrono>
#include <cstdio>
#include <ctime>
#include <filesystem>
#include <sstream>
#include <thread>
#include <vector>

// The PUN transport is managed. A stale sample expires if the game leaves the room.
static std::atomic<ULONGLONG> pun_warnings{0};
extern "C" __declspec(dllexport) void __cdecl SlbNetworkWarnings(unsigned flags) {
    pun_warnings.store(((GetTickCount64() + 1500) << 2) | (flags & 3u));
}

#ifndef SLB_VERSION
#define SLB_VERSION "dev"
#endif

namespace slb {
namespace {

std::string LocalTimestamp() {
    const std::time_t now = std::time(nullptr);
    std::tm local{};
    localtime_s(&local, &now);
    char buffer[32]{};
    std::snprintf(buffer, sizeof(buffer), "%04d-%02d-%02d %02d:%02d:%02d",
                  local.tm_year + 1900, local.tm_mon + 1, local.tm_mday,
                  local.tm_hour, local.tm_min, local.tm_sec);
    return buffer;
}

std::string FormatPorts(const std::vector<uint16_t>& ports) {
    if (ports.empty()) return "(none)";
    std::ostringstream out;
    const size_t limit = ports.size() > 32 ? 32 : ports.size();
    for (size_t i = 0; i < limit; ++i) {
        if (i != 0) out << ", ";
        out << ports[i];
    }
    if (ports.size() > limit) out << ", ... (" << ports.size() << " total)";
    return out.str();
}

std::string DetectLocalIPv4() {
    char hostname[256]{};
    if (gethostname(hostname, static_cast<int>(sizeof(hostname))) != 0) return "127.0.0.1";

    addrinfo hints{};
    hints.ai_family = AF_INET;
    hints.ai_socktype = SOCK_STREAM;
    addrinfo* result = nullptr;
    if (getaddrinfo(hostname, nullptr, &hints, &result) != 0) return "127.0.0.1";

    std::string fallback;
    for (addrinfo* entry = result; entry != nullptr; entry = entry->ai_next) {
        if (entry->ai_family != AF_INET || entry->ai_addrlen < sizeof(sockaddr_in)) continue;
        const auto* address = reinterpret_cast<const sockaddr_in*>(entry->ai_addr);
        const uint32_t host_order = ntohl(address->sin_addr.s_addr);
        const uint8_t first = static_cast<uint8_t>((host_order >> 24) & 0xFF);
        if (first == 127 || host_order == 0) continue;

        char text[INET_ADDRSTRLEN]{};
        if (inet_ntop(AF_INET, &address->sin_addr, text, sizeof(text)) == nullptr) continue;
        const uint8_t second = static_cast<uint8_t>((host_order >> 16) & 0xFF);
        const bool is_private =
            first == 10 || (first == 172 && second >= 16 && second <= 31) || (first == 192 && second == 168);
        if (is_private) {
            freeaddrinfo(result);
            return text;
        }
        if (fallback.empty()) fallback = text;
    }
    if (result != nullptr) freeaddrinfo(result);
    return fallback.empty() ? "127.0.0.1" : fallback;
}

}  // namespace

BridgeRuntime::BridgeRuntime() = default;
BridgeRuntime::~BridgeRuntime() {
    Stop();
    if (wsa_started_) {
        WSACleanup();
        wsa_started_ = false;
    }
}

bool BridgeRuntime::Start(const BridgeConfig& config, std::string& error) {
    if (running_.load()) {
        error = "runtime already started";
        return false;
    }

    config_ = config;
    if (config_.diagnostics) {
        config_.steam_enabled = false;
        config_.detection.enabled = true;
        config_.ui_mode = "popup";
    }
    ui::language = ui::ReadLanguage(config_.config_dir);
    InitLogger(config_.log_file, config_.log_level);
    SLB_LOG_INFO("SteamLanBridge %s starting (pid=%lu, role=%s)", SLB_VERSION,
                 static_cast<unsigned long>(GetCurrentProcessId()), RoleName(config_.role));
    SLB_LOG_INFO("config=%s", config_.config_path.c_str());

    WSADATA wsa_data{};
    const int wsa_result = WSAStartup(MAKEWORD(2, 2), &wsa_data);
    if (wsa_result != 0) {
        error = "WSAStartup failed: " + WsaErrorText(wsa_result);
        SLB_LOG_ERROR("%s", error.c_str());
        return false;
    }
    wsa_started_ = true;

    if (config_.steam_enabled && config_.role == Role::Host) local_ipv4_ = DetectLocalIPv4();

    bool overlay_enabled = false;
    if (config_.ui_mode == "overlay") {
        overlay_enabled = overlay::Initialize();
        if (overlay_enabled) {
            SLB_LOG_INFO("in-game overlay UI enabled");
        } else {
            SLB_LOG_INFO("in-game overlay UI unavailable; using external dialogs");
        }
    }

    if (!config_.steam_enabled && !config_.detection.enabled) {
        error = "enable the Steam/EOS tunnel or port detection";
        return false;
    }

    if (config_.steam_enabled) {
        SteamSnsAdapter::Options sns_options;
        sns_options.host = config_.role == Role::Host;
        sns_options.listen_host = config_.listen_host;
        sns_options.prompt_on_join = config_.steam_prompt_on_join;
        sns_options.role_triggers = config_.role_triggers;
        sns_options.suggested_host = config_.steam_last_join_host;
        sns_options.suggested_port = config_.steam_last_join_port;
        sns_options.host_listen_port = config_.listen_port;
        sns_options.request_host_listen_port = [this](uint16_t port) { return RequestHostListenPort(port); };
        sns_options.remember_join_target = [this](const std::string& host, uint16_t port) {
            RememberJoinTarget(host, port);
        };
        sns_options.use_overlay_ui = overlay_enabled;
        if (sns_options.host) sns_options.shortcut = ui::ReadShortcut(config_.config_dir).Label();
        sns_adapter_ = std::make_unique<SteamSnsAdapter>();
        if (!sns_adapter_->Start(sns_options, error)) {
            SLB_LOG_ERROR("Steam/EOS adapter failed to start: %s", error.c_str());
            sns_adapter_.reset();
            return false;
        }
    }

    RefreshDetector();
    started_at_ = std::chrono::steady_clock::now();
    running_.store(true);
    status_stop_.store(false);
    try {
        status_thread_ = std::thread([this] { StatusLoop(); });
    } catch (...) {
        running_.store(false);
        sns_adapter_.reset();
        error = "could not start status thread";
        SLB_LOG_ERROR("%s", error.c_str());
        return false;
    }

    SLB_LOG_INFO("started; status file: %s", config_.status_file.c_str());
    if (overlay_enabled) {
        overlay::ShowLoadedToast(SLB_VERSION);
    } else {
        ShowModuleLoadedToast(SLB_VERSION);
    }
    return true;
}

void BridgeRuntime::Stop() {
    if (!running_.exchange(false)) return;
    status_stop_.store(true);
    if (status_thread_.joinable()) status_thread_.join();
    if (sns_adapter_) {
        sns_adapter_->Stop();
        SLB_LOG_INFO("Steam SNS adapter stopped");
        sns_adapter_.reset();
    }
    SLB_LOG_INFO("SteamLanBridge stopped");
    if (wsa_started_) {
        WSACleanup();
        wsa_started_ = false;
    }
}

void BridgeRuntime::RefreshDetector() {
    detector_.reset();
    if (!config_.detection.enabled) return;
    auto exclude = config_.detection.exclude_ports;
    if (sns_adapter_ && config_.role == Role::Host) exclude.push_back(config_.listen_port);
    detector_ = std::make_unique<SocketDetector>(std::move(exclude), config_.detection.min_port, config_.detection.max_port);
}

std::string BridgeRuntime::BuildStatus(const DetectionSnapshot& snapshot) const {
    std::ostringstream out;
    out << "SteamLanBridge " << SLB_VERSION << "\n";
    out << "updated=" << LocalTimestamp() << "\n";
    out << "pid=" << GetCurrentProcessId() << "\n";
    out << "role=" << RoleName(config_.role) << "\n";
    out << "bridge.mode=" << (config_.diagnostics ? "diagnostic" : sns_adapter_ ? "p2p" : "detect") << "\n";
    out << "config=" << config_.config_path << "\n";
    out << "steam.adapter=";
    if (sns_adapter_) {
        out << RoleName(config_.role) << "\n";
        out << "steam.adapter.connections=" << sns_adapter_->ConnectionCount() << "\n";
        if (config_.role == Role::Host) {
            const auto& host = config_.listen_host == "0.0.0.0" ? local_ipv4_ : config_.listen_host;
            out << "tunnel.listen=" << config_.listen_host << ":" << config_.listen_port << "\n";
            out << "tunnel.address=" << host << ":" << config_.listen_port << "\n";
        }
    } else {
        out << "disabled\n";
    }

    out << "detection.enabled=" << (config_.detection.enabled ? "true" : "false") << "\n";
    if (config_.detection.enabled) {
        out << "detected.tcp=" << (snapshot.TcpSeen() ? "yes" : "no") << "\n";
        out << "detected.tcp_listeners=" << FormatPorts(snapshot.tcp_listeners) << "\n";
        out << "detected.tcp_other_connections=" << snapshot.tcp_other_connections << "\n";
        out << "detected.udp=" << (snapshot.UdpSeen() ? "yes" : "no") << "\n";
        out << "detected.udp_ports=" << FormatPorts(snapshot.udp_ports) << "\n";
        out << "detected.summary=TCP:" << (snapshot.TcpSeen() ? "yes" : "no")
            << " UDP:" << (snapshot.UdpSeen() ? "yes" : "no") << "\n";
    }

    return out.str();
}

void BridgeRuntime::WriteStatusFile(const DetectionSnapshot& snapshot) {
    if (config_.status_file.empty()) return;
    const std::filesystem::path path(Utf8ToWide(config_.status_file));
    std::error_code ec;
    if (!path.parent_path().empty()) std::filesystem::create_directories(path.parent_path(), ec);
    if (!WriteTextFileAtomically(path.wstring(), BuildStatus(snapshot))) {
        SLB_LOG_WARN("cannot write status file: %s", config_.status_file.c_str());
    }
}

void BridgeRuntime::StatusLoop() {
    std::string last_observation;
    const auto shortcut = ui::ReadShortcut(config_.config_dir);
    bool key_down = false;
    ULONGLONG next_sample = 0;
    unsigned desktop_warnings = 0;
    while (!status_stop_.load()) {
        if (config_.ui_mode == "overlay" && !config_.diagnostics) overlay::PollBackends();
        if (pending_join_set_.exchange(false)) {
            std::string join_host;
            uint16_t join_port = 0;
            {
                std::lock_guard<std::mutex> lock(pending_join_mutex_);
                join_host = pending_join_host_;
                join_port = pending_join_port_;
            }
            if (!join_host.empty() && join_port != 0) {
                config_.steam_last_join_host = join_host;
                config_.steam_last_join_port = join_port;
                std::string save_error;
                if (!SaveConfigFile(config_.config_path, config_, save_error)) {
                    SLB_LOG_WARN("could not save last join target: %s", save_error.c_str());
                }
            }
        }
        if (pending_host_listen_port_set_.exchange(false)) {
            uint16_t port = 0;
            {
                std::lock_guard<std::mutex> lock(pending_host_port_mutex_);
                port = pending_host_listen_port_;
            }
            if (port != 0 && sns_adapter_ && config_.role == Role::Host && port != config_.listen_port) {
                std::string bridge_error;
                if (sns_adapter_->ChangeHostPort(port, bridge_error)) {
                    config_.listen_port = port;
                    RefreshDetector();
                    std::string save_error;
                    if (!SaveConfigFile(config_.config_path, config_, save_error)) {
                        SLB_LOG_WARN("could not save host listen port: %s", save_error.c_str());
                    }
                    SLB_LOG_INFO("Tunnel listening port updated to %u", static_cast<unsigned>(port));
                } else {
                    SLB_LOG_WARN("could not change tunnel listen port to %u: %s", static_cast<unsigned>(port),
                                 bridge_error.c_str());
                }
            }
        }
        DetectionSnapshot snapshot;
        if (config_.detection.enabled && detector_) snapshot = detector_->Poll();
        if (config_.diagnostics) {
            std::ostringstream report;
            report << "Steam=" << (GetModuleHandleW(kSteamApiLibrary) != nullptr)
                   << " EOS=" << (GetModuleHandleW(kEosLibrary) != nullptr)
                   << " TCPListeners=" << snapshot.tcp_listeners.size()
                   << " TCPConnections=" << snapshot.tcp_other_connections
                   << " UDPBindings=" << snapshot.udp_ports.size();
            if (report.str() != last_observation) {
                last_observation = report.str();
                SLB_LOG_INFO("SLB-DIAG BridgeRuntime.StatusLoop > SocketDetector.Poll > %s", last_observation.c_str());
            }
        }
        WriteStatusFile(snapshot);

        const auto interval = std::chrono::milliseconds(config_.detection.enabled ? config_.detection.interval_ms : 1000);
        const auto next = std::chrono::steady_clock::now() + interval;
        while (!status_stop_.load() && std::chrono::steady_clock::now() < next) {
            if (pending_host_listen_port_set_.load()) break;
            if (!config_.diagnostics) {
                const auto now = GetTickCount64();
                if (now >= next_sample) {
                    next_sample = now + 500;
                    const auto pun = pun_warnings.load();
                    unsigned flags = (pun >> 2) > now ? static_cast<unsigned>(pun & 3u) : 0u;
                    if (sns_adapter_) flags |= sns_adapter_->NetworkWarnings(now);
                    if (overlay::SetNetworkWarnings(flags)) flags = 0;
                    if (flags || desktop_warnings) UpdateNetworkWindow(flags);
                    desktop_warnings = flags;
                }
            }
            if (sns_adapter_ && config_.role == Role::Host && shortcut.virtual_key) {
                DWORD pid = 0;
                GetWindowThreadProcessId(GetForegroundWindow(), &pid);
                if (pid == GetCurrentProcessId()) {
                    const auto down = [](int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; };
                    const bool pressed = down(shortcut.virtual_key);
                    if (pressed && !key_down && down(VK_CONTROL) == shortcut.control &&
                        down(VK_SHIFT) == shortcut.shift && down(VK_MENU) == shortcut.alt &&
                        !down(VK_LWIN) && !down(VK_RWIN))
                        sns_adapter_->OpenSettings();
                    key_down = pressed;
                } else {
                    key_down = true; // Require a fresh press after focus returns.
                }
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(50));
        }
    }
    overlay::SetNetworkWarnings(0);
    UpdateNetworkWindow(0);
}

bool BridgeRuntime::RequestHostListenPort(uint16_t port) {
    if (port == 0) return false;
    {
        std::lock_guard<std::mutex> lock(pending_host_port_mutex_);
        pending_host_listen_port_ = port;
    }
    pending_host_listen_port_set_.store(true);
    return true;
}

void BridgeRuntime::RememberJoinTarget(const std::string& host, uint16_t port) {
    if (host.empty() || port == 0) return;
    {
        std::lock_guard<std::mutex> lock(pending_join_mutex_);
        pending_join_host_ = host;
        pending_join_port_ = port;
    }
    pending_join_set_.store(true);
}

}  // namespace slb
