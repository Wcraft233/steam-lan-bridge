#include "runtime.h"

#include "log.h"
#include "net.h"
#include "notify.h"
#include "overlay_ui.h"
#include "steam_sns_adapter.h"
#include "tcp_bridge.h"
#include "udp_bridge.h"
#include "ui_text.h"

#include <windows.h>

#include <chrono>
#include <cstdio>
#include <ctime>
#include <filesystem>
#include <sstream>
#include <thread>
#include <vector>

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

    local_ipv4_ = DetectLocalIPv4();
    SLB_LOG_INFO("local IPv4 for direct display: %s", local_ipv4_.c_str());

    bool overlay_enabled = false;
    if (config_.ui_mode == "overlay") {
        overlay_enabled = overlay::Initialize();
        if (overlay_enabled) {
            SLB_LOG_INFO("in-game overlay UI enabled");
        } else {
            SLB_LOG_INFO("in-game overlay UI unavailable; using external dialogs");
        }
    }

    const bool join_steam_prompt = config_.steam_enabled && config_.role == Role::Join && config_.steam_prompt_on_join;
    if (!config_.tcp.enabled && !config_.udp.enabled && !config_.detection.enabled && !join_steam_prompt) {
        error = "nothing to do: TCP, UDP and detection are all disabled";
        SLB_LOG_ERROR("%s", error.c_str());
        return false;
    }

    auto stop_sns = [this]() {
        if (sns_adapter_) {
            sns_adapter_->Stop();
            sns_adapter_.reset();
        }
        sns_host_port_ = 0;
    };

#if defined(_M_X64)
    if (config_.steam_enabled) {
        SteamSnsAdapter::Options sns_options;
        sns_options.host = config_.role == Role::Host;
        sns_options.join_listen_port = sns_options.host ? 0 : config_.tcp.listen_port;
        sns_options.prompt_on_join = config_.steam_prompt_on_join;
        sns_options.suggested_host = config_.steam_last_join_host;
        sns_options.suggested_port = config_.steam_last_join_port;
        sns_options.host_listen_port = config_.tcp.listen_port;
        sns_options.request_host_listen_port = [this](uint16_t port) { return RequestHostListenPort(port); };
        sns_options.remember_join_target = [this](const std::string& host, uint16_t port) {
            RememberJoinTarget(host, port);
        };
        sns_options.use_overlay_ui = overlay_enabled;
        if (sns_options.host) {
            sns_options.fallback_host = config_.tcp.target_host;
            sns_options.fallback_port = config_.tcp.target_port;
        }
        sns_adapter_ = std::make_unique<SteamSnsAdapter>();
        uint16_t tunnel_port = 0;
        if (!sns_adapter_->Start(sns_options, tunnel_port, error)) {
            SLB_LOG_ERROR("Steam SNS adapter failed to start: %s", error.c_str());
            sns_adapter_.reset();
            return false;
        }
        sns_host_port_ = sns_options.host ? tunnel_port : 0;
        if (sns_options.host) {
            SLB_LOG_INFO("Steam SNS adapter ready: host tunnel 127.0.0.1:%u", static_cast<unsigned>(tunnel_port));
        } else if (sns_options.prompt_on_join) {
            SLB_LOG_INFO("Steam SNS adapter ready: join with address prompt");
        } else {
            SLB_LOG_INFO("Steam SNS adapter ready: join via local TCP listener %u",
                         static_cast<unsigned>(sns_options.join_listen_port));
        }
    }
#else
    if (config_.steam_enabled) {
        SLB_LOG_INFO("Steam SNS adapter requires x64; continuing with the direct bridge");
    }
#endif

    if (config_.tcp.enabled) {
        TcpBridgeOptions options;
        options.listen_host = config_.tcp.listen_host;
        options.listen_port = config_.tcp.listen_port;
        options.target_host = config_.tcp.target_host;
        options.target_port = config_.tcp.target_port;
        options.connect_timeout_ms = config_.tcp.connect_timeout_ms;
        if (config_.steam_enabled && config_.role == Role::Host && sns_host_port_ != 0) {
            options.target_host = "127.0.0.1";
            options.target_port = sns_host_port_;
        }
        tcp_bridge_ = std::make_unique<TcpBridge>(options);
        if (!tcp_bridge_->Start(error)) {
            SLB_LOG_ERROR("TCP bridge failed to start: %s", error.c_str());
            tcp_bridge_.reset();
            stop_sns();
            return false;
        }
        SLB_LOG_INFO("TCP bridge ready: %s -> %s", tcp_bridge_->ListenText().c_str(), tcp_bridge_->TargetText().c_str());
    }

    if (config_.udp.enabled) {
        UdpBridgeOptions options;
        options.listen_host = config_.udp.listen_host;
        options.listen_port = config_.udp.listen_port;
        options.target_host = config_.udp.target_host;
        options.target_port = config_.udp.target_port;
        options.idle_timeout_sec = config_.udp.idle_timeout_sec;
        udp_bridge_ = std::make_unique<UdpBridge>(options);
        if (!udp_bridge_->Start(error)) {
            SLB_LOG_ERROR("UDP bridge failed to start: %s", error.c_str());
            if (tcp_bridge_) {
                tcp_bridge_->Stop();
                tcp_bridge_.reset();
            }
            udp_bridge_.reset();
            stop_sns();
            return false;
        }
        SLB_LOG_INFO("UDP bridge ready: %s -> %s", udp_bridge_->ListenText().c_str(), udp_bridge_->TargetText().c_str());
    }

    RefreshDetector();
    started_at_ = std::chrono::steady_clock::now();
    running_.store(true);
    status_stop_.store(false);
    try {
        status_thread_ = std::thread([this] { StatusLoop(); });
    } catch (...) {
        running_.store(false);
        if (tcp_bridge_) tcp_bridge_->Stop();
        if (udp_bridge_) udp_bridge_->Stop();
        tcp_bridge_.reset();
        udp_bridge_.reset();
        stop_sns();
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
    if (tcp_bridge_) {
        tcp_bridge_->Stop();
        SLB_LOG_INFO("TCP bridge stopped (connections=%llu, bytes=%llu)",
                     static_cast<unsigned long long>(tcp_bridge_->AcceptedConnections()),
                     static_cast<unsigned long long>(tcp_bridge_->BytesForwarded()));
        tcp_bridge_.reset();
    }
    if (udp_bridge_) {
        udp_bridge_->Stop();
        SLB_LOG_INFO("UDP bridge stopped (datagrams=%llu, bytes=%llu)",
                     static_cast<unsigned long long>(udp_bridge_->DatagramsForwarded()),
                     static_cast<unsigned long long>(udp_bridge_->BytesForwarded()));
        udp_bridge_.reset();
    }
    if (sns_adapter_) {
        sns_adapter_->Stop();
        SLB_LOG_INFO("Steam SNS adapter stopped");
        sns_adapter_.reset();
    }
    sns_host_port_ = 0;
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
    if (tcp_bridge_) exclude.push_back(tcp_bridge_->BoundPort());
    if (udp_bridge_) exclude.push_back(udp_bridge_->BoundPort());
    if (sns_host_port_ != 0) exclude.push_back(sns_host_port_);
    detector_ = std::make_unique<SocketDetector>(std::move(exclude), config_.detection.min_port, config_.detection.max_port);
}

std::string BridgeRuntime::BuildStatus(const DetectionSnapshot& snapshot) const {
    std::ostringstream out;
    out << "SteamLanBridge " << SLB_VERSION << "\n";
    out << "updated=" << LocalTimestamp() << "\n";
    out << "pid=" << GetCurrentProcessId() << "\n";
    out << "role=" << RoleName(config_.role) << "\n";
    out << "bridge.mode=direct-connect\n";
    out << "config=" << config_.config_path << "\n";
    out << "steam.adapter=";
    if (config_.steam_enabled && sns_adapter_) {
        out << (config_.role == Role::Host ? "host" : "join") << "\n";
        out << "steam.adapter.connections=" << sns_adapter_->ConnectionCount() << "\n";
    } else if (config_.steam_enabled) {
        out << "unsupported\n";
    } else {
        out << "disabled\n";
    }

    if (tcp_bridge_) {
        out << "tcp.enabled=true\n";
        out << "tcp.listen=" << tcp_bridge_->ListenText() << "\n";
        out << "tcp.target=" << tcp_bridge_->TargetText() << "\n";
        out << "tcp.bound_port=" << tcp_bridge_->BoundPort() << "\n";
        out << "tcp.active_connections=" << tcp_bridge_->ActiveConnections() << "\n";
        out << "tcp.total_connections=" << tcp_bridge_->AcceptedConnections() << "\n";
        out << "tcp.bytes_forwarded=" << tcp_bridge_->BytesForwarded() << "\n";
    } else {
        out << "tcp.enabled=false\n";
    }

    if (udp_bridge_) {
        out << "udp.enabled=true\n";
        out << "udp.listen=" << udp_bridge_->ListenText() << "\n";
        out << "udp.target=" << udp_bridge_->TargetText() << "\n";
        out << "udp.bound_port=" << udp_bridge_->BoundPort() << "\n";
        out << "udp.active_sessions=" << udp_bridge_->ActiveSessions() << "\n";
        out << "udp.datagrams_forwarded=" << udp_bridge_->DatagramsForwarded() << "\n";
        out << "udp.bytes_forwarded=" << udp_bridge_->BytesForwarded() << "\n";
    } else {
        out << "udp.enabled=false\n";
    }

    if (config_.role == Role::Join) {
        if (tcp_bridge_) out << "direct.tcp=" << tcp_bridge_->TargetText() << "\n";
        if (udp_bridge_) out << "direct.udp=" << udp_bridge_->TargetText() << "\n";
    } else {
        if (tcp_bridge_) {
            const bool wildcard = config_.tcp.listen_host == "0.0.0.0";
            out << "direct.tcp="
                << (wildcard ? local_ipv4_ + ":" + std::to_string(tcp_bridge_->BoundPort()) : tcp_bridge_->ListenText())
                << "\n";
        }
        if (udp_bridge_) {
            const bool wildcard = config_.udp.listen_host == "0.0.0.0";
            out << "direct.udp="
                << (wildcard ? local_ipv4_ + ":" + std::to_string(udp_bridge_->BoundPort()) : udp_bridge_->ListenText())
                << "\n";
        }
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

    const uint64_t tcp_activity = tcp_bridge_ ? tcp_bridge_->BytesForwarded() : 0;
    const uint64_t udp_activity = udp_bridge_ ? udp_bridge_->BytesForwarded() : 0;
    out << "forwarded.active_protocols=";
    if (tcp_activity > 0) out << "TCP ";
    if (udp_activity > 0) out << "UDP ";
    if (tcp_activity == 0 && udp_activity == 0) out << "(no traffic yet)";
    out << "\n";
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
    while (!status_stop_.load()) {
        overlay::PollBackends();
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
            if (port != 0 && tcp_bridge_ && port != config_.tcp.listen_port) {
                TcpBridgeOptions options;
                options.listen_host = config_.tcp.listen_host;
                options.listen_port = port;
                options.target_host = "127.0.0.1";
                options.target_port = sns_host_port_;
                options.connect_timeout_ms = config_.tcp.connect_timeout_ms;
                auto new_bridge = std::make_unique<TcpBridge>(options);
                std::string bridge_error;
                if (new_bridge->Start(bridge_error)) {
                    tcp_bridge_->Stop();
                    tcp_bridge_ = std::move(new_bridge);
                    config_.tcp.listen_port = port;
                    RefreshDetector();
                    std::string save_error;
                    if (!SaveConfigFile(config_.config_path, config_, save_error)) {
                        SLB_LOG_WARN("could not save host listen port: %s", save_error.c_str());
                    }
                    SLB_LOG_INFO("TCP bridge listening port updated to %u", static_cast<unsigned>(port));
                } else {
                    SLB_LOG_WARN("could not change TCP listen port to %u: %s", static_cast<unsigned>(port),
                                 bridge_error.c_str());
                }
            }
        }
        DetectionSnapshot snapshot;
        if (config_.detection.enabled && detector_) snapshot = detector_->Poll();
        WriteStatusFile(snapshot);

        const auto interval = std::chrono::milliseconds(config_.detection.enabled ? config_.detection.interval_ms : 1000);
        const auto next = std::chrono::steady_clock::now() + interval;
        while (!status_stop_.load() && std::chrono::steady_clock::now() < next) {
            std::this_thread::sleep_for(std::chrono::milliseconds(50));
        }
    }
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
