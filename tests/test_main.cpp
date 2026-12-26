#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>

#include "config.h"
#include "detector.h"
#include "dpi.h"
#include "runtime.h"
#include "tcp_bridge.h"
#include "udp_bridge.h"
#include "ui_text.h"

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <iterator>
#include <string>
#include <thread>
#include <vector>

namespace {

int g_failures = 0;

#define SLB_CHECK(condition)                                                               \
    do {                                                                                   \
        if (!(condition)) {                                                                \
            std::cerr << "    CHECK FAILED: " #condition " (line " << __LINE__ << ")\n"; \
            return false;                                                                  \
        }                                                                                  \
    } while (false)

template <typename Predicate>
bool WaitUntil(Predicate predicate, int timeout_ms = 3000) {
    const auto deadline = std::chrono::steady_clock::now() + std::chrono::milliseconds(timeout_ms);
    while (std::chrono::steady_clock::now() < deadline) {
        if (predicate()) return true;
        std::this_thread::sleep_for(std::chrono::milliseconds(20));
    }
    return predicate();
}

class TcpEchoServer {
public:
    ~TcpEchoServer() { Stop(); }

    bool Start() {
        listener_ = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        if (listener_ == INVALID_SOCKET) return false;
        sockaddr_in address{};
        address.sin_family = AF_INET;
        address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
        address.sin_port = 0;
        if (bind(listener_, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) == SOCKET_ERROR) return false;
        if (listen(listener_, 4) == SOCKET_ERROR) return false;
        sockaddr_in actual{};
        int length = sizeof(actual);
        if (getsockname(listener_, reinterpret_cast<sockaddr*>(&actual), &length) == SOCKET_ERROR) return false;
        port_ = ntohs(actual.sin_port);
        stop_.store(false);
        thread_ = std::thread([this] { Run(); });
        started_ = true;
        return true;
    }

    void Stop() {
        if (!started_) return;
        started_ = false;
        stop_.store(true);
        if (thread_.joinable()) thread_.join();
        if (listener_ != INVALID_SOCKET) {
            closesocket(listener_);
            listener_ = INVALID_SOCKET;
        }
    }

    uint16_t Port() const { return port_; }

private:
    void Run() {
        while (!stop_.load()) {
            fd_set read_set;
            FD_ZERO(&read_set);
            FD_SET(listener_, &read_set);
            timeval timeout{0, 100 * 1000};
            const int selected = select(0, &read_set, nullptr, nullptr, &timeout);
            if (selected <= 0 || !FD_ISSET(listener_, &read_set)) continue;
            SOCKET client = accept(listener_, nullptr, nullptr);
            if (client == INVALID_SOCKET) continue;
            char buffer[4096];
            while (!stop_.load()) {
                fd_set client_read;
                FD_ZERO(&client_read);
                FD_SET(client, &client_read);
                timeval client_timeout{0, 100 * 1000};
                const int ready = select(0, &client_read, nullptr, nullptr, &client_timeout);
                if (ready == 0) continue;
                if (ready == SOCKET_ERROR) break;
                const int received = recv(client, buffer, sizeof(buffer), 0);
                if (received == 0) {
                    // Some request/response protocols send the final reply only after EOF.
                    send(client, "!", 1, 0);
                    break;
                }
                if (received < 0) break;
                int sent = 0;
                while (sent < received) {
                    const int n = send(client, buffer + sent, received - sent, 0);
                    if (n <= 0) break;
                    sent += n;
                }
                if (sent != received) break;
            }
            closesocket(client);
        }
    }

    SOCKET listener_ = INVALID_SOCKET;
    uint16_t port_ = 0;
    std::atomic<bool> stop_{false};
    std::thread thread_;
    bool started_ = false;
};

class UdpEchoServer {
public:
    ~UdpEchoServer() { Stop(); }

    bool Start() {
        socket_ = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
        if (socket_ == INVALID_SOCKET) return false;
        sockaddr_in address{};
        address.sin_family = AF_INET;
        address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
        address.sin_port = 0;
        if (bind(socket_, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) == SOCKET_ERROR) return false;
        sockaddr_in actual{};
        int length = sizeof(actual);
        if (getsockname(socket_, reinterpret_cast<sockaddr*>(&actual), &length) == SOCKET_ERROR) return false;
        port_ = ntohs(actual.sin_port);
        stop_.store(false);
        thread_ = std::thread([this] { Run(); });
        started_ = true;
        return true;
    }

    void Stop() {
        if (!started_) return;
        started_ = false;
        stop_.store(true);
        if (thread_.joinable()) thread_.join();
        if (socket_ != INVALID_SOCKET) {
            closesocket(socket_);
            socket_ = INVALID_SOCKET;
        }
    }

    uint16_t Port() const { return port_; }

private:
    void Run() {
        while (!stop_.load()) {
            fd_set read_set;
            FD_ZERO(&read_set);
            FD_SET(socket_, &read_set);
            timeval timeout{0, 100 * 1000};
            const int selected = select(0, &read_set, nullptr, nullptr, &timeout);
            if (selected <= 0 || !FD_ISSET(socket_, &read_set)) continue;
            char buffer[4096];
            sockaddr_in peer{};
            int peer_length = sizeof(peer);
            const int received = recvfrom(socket_, buffer, sizeof(buffer), 0,
                                          reinterpret_cast<sockaddr*>(&peer), &peer_length);
            if (received >= 0) {
                sendto(socket_, buffer, received, 0, reinterpret_cast<const sockaddr*>(&peer), peer_length);
            }
        }
    }

    SOCKET socket_ = INVALID_SOCKET;
    uint16_t port_ = 0;
    std::atomic<bool> stop_{false};
    std::thread thread_;
    bool started_ = false;
};

std::wstring TempPath(const wchar_t* suffix) {
    return (std::filesystem::temp_directory_path() /
            (L"slb_test_" + std::to_wstring(GetCurrentProcessId()) + L"_" + suffix)).wstring();
}

bool WriteFileBytes(const std::wstring& path, const std::string& content) {
    std::ofstream output(std::filesystem::path(path), std::ios::binary | std::ios::trunc);
    if (!output) return false;
    output << content;
    return static_cast<bool>(output);
}

bool TestConfigParsing() {
    const std::wstring path = TempPath(L"config.ini");
    const std::string text = R"(
[bridge]
role=join
log_level=debug
log_file=logs\join.log
status_file=status\join.txt

[tcp]
enabled=true
listen_host=127.0.0.1
listen_port=27015
target_host=host.example.com
target_port=30001
connect_timeout_ms=2500

[udp]
enabled=true
listen_port=27015
target_host=host.example.com
target_port=30002
idle_timeout_sec=33

[detect]
enabled=true
interval_ms=250
min_port=1024
max_port=65535
exclude_ports=27036, 27060

[steam]
enabled=true
prompt_on_join=true
)";
    SLB_CHECK(WriteFileBytes(path, text));
    slb::BridgeConfig config;
    std::string error;
    SLB_CHECK(slb::LoadConfigFile(path, config, error));
    SLB_CHECK(error.empty());
    SLB_CHECK(config.role == slb::Role::Join);
    SLB_CHECK(config.tcp.enabled);
    SLB_CHECK(config.tcp.listen_port == 27015);
    SLB_CHECK(config.tcp.target_host == "host.example.com");
    SLB_CHECK(config.tcp.target_port == 30001);
    SLB_CHECK(config.tcp.connect_timeout_ms == 2500);
    SLB_CHECK(config.udp.enabled);
    SLB_CHECK(config.udp.listen_host == "127.0.0.1");
    SLB_CHECK(config.udp.listen_port == 27015);
    SLB_CHECK(config.udp.target_port == 30002);
    SLB_CHECK(config.udp.idle_timeout_sec == 33);
    SLB_CHECK(config.detection.interval_ms == 250);
    SLB_CHECK(config.detection.exclude_ports.size() == 2);
    SLB_CHECK(config.steam_enabled);
    SLB_CHECK(config.steam_prompt_on_join);
    SLB_CHECK(config.log_file.find("logs") != std::string::npos);
    config.log_file = slb::WideToUtf8(TempPath(L"test #1\\slb.log"));
    config.status_file = slb::WideToUtf8(TempPath(L"test ; game\\status.txt"));
    SLB_CHECK(slb::SaveConfigFile(config.config_path, config, error));
    slb::BridgeConfig reloaded;
    SLB_CHECK(slb::LoadConfigFile(path, reloaded, error));
    SLB_CHECK(reloaded.log_file == config.log_file && reloaded.status_file == config.status_file);
    HANDLE reader = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    SLB_CHECK(reader != INVALID_HANDLE_VALUE);
    config.tcp.listen_port = 33333;
    const bool replaced = slb::SaveConfigFile(config.config_path, config, error);
    CloseHandle(reader);
    SLB_CHECK(!replaced && !error.empty());
    SLB_CHECK(slb::LoadConfigFile(path, reloaded, error));
    SLB_CHECK(reloaded.tcp.listen_port == 27015);
    std::error_code ec;
    std::filesystem::remove(path, ec);

    const std::wstring bad_path = TempPath(L"bad_config.ini");
    SLB_CHECK(WriteFileBytes(bad_path, "[bridge]\nrole=host\n[tcp]\nenabled=true\nlisten_port=70000\ntarget_port=27015\n"));
    slb::BridgeConfig bad;
    std::string bad_error;
    SLB_CHECK(!slb::LoadConfigFile(bad_path, bad, bad_error));
    SLB_CHECK(!bad_error.empty());
    std::filesystem::remove(bad_path, ec);
    return true;
}

bool TestTcpBridge() {
    TcpEchoServer echo;
    SLB_CHECK(echo.Start());
    slb::TcpBridgeOptions options;
    options.listen_host = "127.0.0.1";
    options.listen_port = 0;
    options.target_host = "127.0.0.1";
    options.target_port = echo.Port();
    options.connect_timeout_ms = 2000;
    slb::TcpBridge bridge(options);
    std::string error;
    SLB_CHECK(bridge.Start(error));
    SLB_CHECK(bridge.BoundPort() != 0);

    SOCKET client = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    SLB_CHECK(client != INVALID_SOCKET);
    DWORD timeout = 3000;
    setsockopt(client, SOL_SOCKET, SO_RCVTIMEO, reinterpret_cast<const char*>(&timeout), sizeof(timeout));
    setsockopt(client, SOL_SOCKET, SO_SNDTIMEO, reinterpret_cast<const char*>(&timeout), sizeof(timeout));
    sockaddr_in target{};
    target.sin_family = AF_INET;
    target.sin_port = htons(bridge.BoundPort());
    inet_pton(AF_INET, "127.0.0.1", &target.sin_addr);
    SLB_CHECK(connect(client, reinterpret_cast<const sockaddr*>(&target), sizeof(target)) == 0);

    const std::string payload = "SteamLanBridge TCP echo test payload";
    SLB_CHECK(send(client, payload.data(), static_cast<int>(payload.size()), 0) == static_cast<int>(payload.size()));
    std::string reply(payload.size(), '\0');
    int total = 0;
    while (total < static_cast<int>(reply.size())) {
        const int received = recv(client, reply.data() + total, static_cast<int>(reply.size()) - total, 0);
        SLB_CHECK(received > 0);
        total += received;
    }
    SLB_CHECK(reply == payload);
    SLB_CHECK(shutdown(client, SD_SEND) == 0);
    char trailer = 0;
    SLB_CHECK(recv(client, &trailer, 1, 0) == 1 && trailer == '!');
    SLB_CHECK(recv(client, &trailer, 1, 0) == 0);
    closesocket(client);

    SLB_CHECK(WaitUntil([&] { return bridge.BytesForwarded() == payload.size() * 2 + 1; }));
    SLB_CHECK(bridge.AcceptedConnections() >= 1);
    SLB_CHECK(WaitUntil([&] { return bridge.ActiveConnections() == 0; }));
    bridge.Stop();
    echo.Stop();
    return true;
}

bool TestTcpWorkerCleanup() {
    TcpEchoServer echo;
    SLB_CHECK(echo.Start());
    slb::TcpBridge bridge({"127.0.0.1", 0, "127.0.0.1", echo.Port()});
    std::string error;
    SLB_CHECK(bridge.Start(error));
    sockaddr_in target{};
    target.sin_family = AF_INET;
    target.sin_port = htons(bridge.BoundPort());
    target.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    DWORD before = 0;
    SLB_CHECK(GetProcessHandleCount(GetCurrentProcess(), &before));
    for (int i = 0; i < 32; ++i) {
        SOCKET client = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        SLB_CHECK(client != INVALID_SOCKET);
        DWORD timeout = 3000;
        setsockopt(client, SOL_SOCKET, SO_RCVTIMEO, reinterpret_cast<const char*>(&timeout), sizeof(timeout));
        SLB_CHECK(connect(client, reinterpret_cast<const sockaddr*>(&target), sizeof(target)) == 0);
        SLB_CHECK(shutdown(client, SD_SEND) == 0);
        char trailer = 0;
        SLB_CHECK(recv(client, &trailer, 1, 0) == 1 && trailer == '!');
        closesocket(client);
    }
    SLB_CHECK(bridge.AcceptedConnections() == 32);
    // Allow a few incidental process handles, but not one per finished connection.
    SLB_CHECK(WaitUntil([&] {
        DWORD after = 0;
        return bridge.ActiveConnections() == 0 &&
               GetProcessHandleCount(GetCurrentProcess(), &after) && after <= before + 8;
    }));
    return true;
}

bool TestSteamDefaults() {
    const std::wstring path = TempPath(L"steam_defaults.ini");
    std::error_code ec;
    SLB_CHECK(WriteFileBytes(path,
        "[bridge]\nrole=host\n[tcp]\nenabled=true\nlisten_host=127.0.0.1\nlisten_port=30001\n"
        "target_host=127.0.0.1\ntarget_port=27015\n[udp]\nenabled=false\n[detect]\nenabled=true\n"));
    slb::BridgeConfig config;
    std::string error;
    SLB_CHECK(slb::LoadConfigFile(path, config, error));
    SLB_CHECK(config.steam_enabled);
    SLB_CHECK(config.steam_prompt_on_join);

    SLB_CHECK(WriteFileBytes(path,
        "[bridge]\nrole=host\n[tcp]\nenabled=false\n[udp]\nenabled=false\n[detect]\nenabled=true\n"));
    SLB_CHECK(slb::LoadConfigFile(path, config, error));
    SLB_CHECK(!config.steam_enabled);
    SLB_CHECK(!config.steam_prompt_on_join);

    SLB_CHECK(WriteFileBytes(path,
        "[bridge]\nrole=host\n[tcp]\nenabled=false\n[udp]\nenabled=false\n[detect]\nenabled=true\n"
        "[steam]\nenabled=true\n"));
    SLB_CHECK(!slb::LoadConfigFile(path, config, error));

    SLB_CHECK(WriteFileBytes(path,
        "[bridge]\nrole=join\n[tcp]\nenabled=false\n[udp]\nenabled=false\n[detect]\nenabled=true\n"
        "[steam]\nenabled=true\nprompt_on_join=true\n"));
    SLB_CHECK(slb::LoadConfigFile(path, config, error));
    SLB_CHECK(config.steam_enabled);
    SLB_CHECK(config.steam_prompt_on_join);
    SLB_CHECK(WriteFileBytes(path,
        "[bridge]\nrole=join\n[detect]\nenabled=false\n[steam]\nenabled=true\nprompt_on_join=true\n"));
    SLB_CHECK(slb::LoadConfigFile(path, config, error));
    SLB_CHECK(!config.detection.enabled && config.steam_enabled && config.steam_prompt_on_join);
    SLB_CHECK(WriteFileBytes(path, "[bridge]\nrole=join\n[detect]\nenabled=false\n[steam]\nenabled=false\n"));
    SLB_CHECK(!slb::LoadConfigFile(path, config, error));
    std::filesystem::remove(path, ec);
    return true;
}

bool TestUdpBridge() {
    UdpEchoServer echo;
    SLB_CHECK(echo.Start());
    slb::UdpBridgeOptions options;
    options.listen_host = "127.0.0.1";
    options.listen_port = 0;
    options.target_host = "127.0.0.1";
    options.target_port = echo.Port();
    options.idle_timeout_sec = 1;
    options.max_sessions = 16;
    slb::UdpBridge bridge(options);
    std::string error;
    SLB_CHECK(bridge.Start(error));
    SLB_CHECK(bridge.BoundPort() != 0);

    SOCKET client = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
    SLB_CHECK(client != INVALID_SOCKET);
    DWORD timeout = 3000;
    setsockopt(client, SOL_SOCKET, SO_RCVTIMEO, reinterpret_cast<const char*>(&timeout), sizeof(timeout));
    sockaddr_in target{};
    target.sin_family = AF_INET;
    target.sin_port = htons(bridge.BoundPort());
    inet_pton(AF_INET, "127.0.0.1", &target.sin_addr);

    const std::string payload = "SteamLanBridge UDP echo test payload";
    SLB_CHECK(sendto(client, payload.data(), static_cast<int>(payload.size()), 0,
                     reinterpret_cast<const sockaddr*>(&target), sizeof(target)) == static_cast<int>(payload.size()));
    char buffer[256]{};
    sockaddr_in sender{};
    int sender_length = sizeof(sender);
    const int received = recvfrom(client, buffer, sizeof(buffer), 0,
                                  reinterpret_cast<sockaddr*>(&sender), &sender_length);
    SLB_CHECK(received == static_cast<int>(payload.size()));
    SLB_CHECK(std::memcmp(buffer, payload.data(), payload.size()) == 0);
    SLB_CHECK(sendto(client, "", 0, 0, reinterpret_cast<const sockaddr*>(&target), sizeof(target)) == 0);
    SLB_CHECK(recvfrom(client, buffer, sizeof(buffer), 0, reinterpret_cast<sockaddr*>(&sender), &sender_length) == 0);
    closesocket(client);

    SLB_CHECK(WaitUntil([&] { return bridge.DatagramsForwarded() == 4; }));
    SLB_CHECK(bridge.BytesForwarded() == payload.size() * 2);
    SLB_CHECK(bridge.ActiveSessions() == 1);
    SLB_CHECK(WaitUntil([&] { return bridge.ActiveSessions() == 0; }));
    bridge.Stop();
    echo.Stop();
    return true;
}

bool TestSocketDetector() {
    SOCKET tcp = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    SLB_CHECK(tcp != INVALID_SOCKET);
    sockaddr_in tcp_address{};
    tcp_address.sin_family = AF_INET;
    tcp_address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    tcp_address.sin_port = 0;
    SLB_CHECK(bind(tcp, reinterpret_cast<const sockaddr*>(&tcp_address), sizeof(tcp_address)) == 0);
    SLB_CHECK(listen(tcp, 1) == 0);
    int length = sizeof(tcp_address);
    SLB_CHECK(getsockname(tcp, reinterpret_cast<sockaddr*>(&tcp_address), &length) == 0);
    const uint16_t tcp_port = ntohs(tcp_address.sin_port);

    SOCKET udp = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
    SLB_CHECK(udp != INVALID_SOCKET);
    sockaddr_in udp_address{};
    udp_address.sin_family = AF_INET;
    udp_address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    udp_address.sin_port = 0;
    SLB_CHECK(bind(udp, reinterpret_cast<const sockaddr*>(&udp_address), sizeof(udp_address)) == 0);
    length = sizeof(udp_address);
    SLB_CHECK(getsockname(udp, reinterpret_cast<sockaddr*>(&udp_address), &length) == 0);
    const uint16_t udp_port = ntohs(udp_address.sin_port);

    slb::SocketDetector detector({}, 1, 65535);
    const slb::DetectionSnapshot snapshot = detector.Poll();
    SLB_CHECK(std::find(snapshot.tcp_listeners.begin(), snapshot.tcp_listeners.end(), tcp_port) != snapshot.tcp_listeners.end());
    SLB_CHECK(std::find(snapshot.udp_ports.begin(), snapshot.udp_ports.end(), udp_port) != snapshot.udp_ports.end());
    SLB_CHECK(snapshot.TcpSeen());
    SLB_CHECK(snapshot.UdpSeen());

    closesocket(tcp);
    closesocket(udp);
    return true;
}

bool TestRuntimeJoinDirectDisplay() {
    const std::wstring status_path = TempPath(L"runtime_status.txt");
    const std::wstring log_path = TempPath(L"runtime_log.txt");
    std::error_code ec;
    std::filesystem::remove(status_path, ec);

    slb::BridgeConfig config;
    config.role = slb::Role::Join;
    config.tcp.enabled = true;
    config.tcp.listen_host = "127.0.0.1";
    config.tcp.listen_port = 0;
    config.tcp.target_host = "localhost";
    config.tcp.target_port = 51888;
    config.udp.enabled = false;
    config.steam_enabled = false;
    config.steam_prompt_on_join = false;
    config.detection.enabled = true;
    config.detection.interval_ms = 100;
    config.log_level = "error";
    config.log_file = slb::WideToUtf8(log_path);
    config.status_file = slb::WideToUtf8(status_path);

    slb::BridgeRuntime runtime;
    std::string error;
    SLB_CHECK(runtime.Start(config, error));
    std::string status_text;
    const bool wrote = WaitUntil([&] {
        std::ifstream input{std::filesystem::path(status_path)};
        if (!input) return false;
        status_text.assign(std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>());
        return status_text.find("bridge.mode=direct-connect\n") != std::string::npos &&
               status_text.find("direct.tcp=127.0.0.1:51888\n") != std::string::npos;
    });
    SLB_CHECK(wrote);
    SLB_CHECK(status_text.find("role=join\n") != std::string::npos);
    SLB_CHECK(status_text.find("detected.tcp_listeners=(none)\n") != std::string::npos);
    runtime.Stop();
    std::filesystem::remove(status_path, ec);
    std::filesystem::remove(log_path, ec);
    return true;
}

bool TestUiLanguage() {
    using namespace slb::ui;
    SLB_CHECK(Resolve("auto", 0x0804) == Language::Simplified);   // zh-CN
    SLB_CHECK(Resolve("auto", 0x1004) == Language::Simplified);   // zh-SG
    SLB_CHECK(Resolve("auto", 0x0404) == Language::Traditional);  // zh-TW
    SLB_CHECK(Resolve("auto", 0x0c04) == Language::Traditional);  // zh-HK
    SLB_CHECK(Resolve("auto", 0x1404) == Language::Traditional);  // zh-MO
    SLB_CHECK(Resolve("unknown", 0x040c) == Language::English);
    SLB_CHECK(Resolve("en", 0x0404) == Language::English);
    const std::filesystem::path dir(TempPath(L"ui_languages"));
    SLB_CHECK(std::filesystem::create_directory(dir));
    const auto file = dir / L"ui-language.txt";
    const std::string root = slb::WideToUtf8(dir.wstring());
    SLB_CHECK(ReadLanguage(root) == Resolve("auto", GetUserDefaultUILanguage()));
    SLB_CHECK(WriteFileBytes(file.wstring(), "\xef\xbb\xbfzh-Hant\r\n"));
    SLB_CHECK(ReadLanguage(root) == Language::Traditional);
    SLB_CHECK(WriteFileBytes(file.wstring(), "zh-Hans"));
    SLB_CHECK(ReadLanguage(root) == Language::Simplified);
    SLB_CHECK(WriteFileBytes(file.wstring(), "en"));
    SLB_CHECK(ReadLanguage(root) == Language::English);
    std::filesystem::remove(file);
    std::filesystem::remove(dir);
    return true;
}

bool TestDpiScale() {
    SLB_CHECK(slb::dpi::Scale(18, 96) == 18);
    SLB_CHECK(slb::dpi::Scale(18, 144) == 27);
    SLB_CHECK(slb::dpi::Scale(24, 192) == 48);
    SLB_CHECK(slb::dpi::Scale(18, 120) == 23);
    SLB_CHECK(slb::dpi::Scale(16, 0) == 16);
    return true;
}

}  // namespace

int main() {
    WSADATA data{};
    const int startup = WSAStartup(MAKEWORD(2, 2), &data);
    if (startup != 0) {
        std::cerr << "WSAStartup failed: " << startup << "\n";
        return 100;
    }

    struct TestCase {
        const char* name;
        bool (*function)();
    };
    const TestCase tests[] = {
        {"config parsing and validation", TestConfigParsing},
        {"Steam takeover and join prompt defaults", TestSteamDefaults},
        {"TCP bridge echo relay", TestTcpBridge},
        {"TCP worker handle cleanup", TestTcpWorkerCleanup},
        {"UDP bridge echo relay", TestUdpBridge},
        {"socket protocol detector", TestSocketDetector},
        {"runtime join direct-address display", TestRuntimeJoinDirectDisplay},
        {"DIP scaling", TestDpiScale},
        {"UI language preference", TestUiLanguage},
    };

    for (const TestCase& test : tests) {
        std::cout << "[ RUN ] " << test.name << "\n";
        const bool passed = test.function();
        std::cout << (passed ? "[ PASS ] " : "[ FAIL ] ") << test.name << "\n";
        if (!passed) ++g_failures;
    }

    WSACleanup();
    std::cout << (g_failures == 0 ? "ALL TESTS PASSED" : "TESTS FAILED") << " (" << g_failures << " failed)\n";
    return g_failures == 0 ? 0 : 1;
}
