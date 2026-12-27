#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>

#include "config.h"
#include "detector.h"
#include "dpi.h"
#include "runtime.h"
#include "steam_sns_adapter.h"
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
role=host
log_level=debug
log_file=logs\join.log
status_file=status\join.txt

[tcp]
enabled=true
listen_host=127.0.0.1
listen_port=27015
[detect]
enabled=true
interval_ms=250
min_port=1024
max_port=65535
exclude_ports=27036, 27060

[steam]
enabled=true
prompt_on_join=true

[compatibility]
host_on=Steam.AcceptConnection
join_on=Steam.ConnectP2P,EOS.SendPacket
reset_on=Steam.CloseListenSocket
)";
    SLB_CHECK(WriteFileBytes(path, text));
    slb::BridgeConfig config;
    std::string error;
    SLB_CHECK(slb::LoadConfigFile(path, config, error));
    SLB_CHECK(error.empty());
    SLB_CHECK(config.role == slb::Role::Host);
    const auto once = path + L".slb-launch";
    SLB_CHECK(WriteFileBytes(once, "# SteamLanBridge (GUI)\n[bridge]\nrole=host\n[diagnostics]\nenabled=true\n"));
    slb::BridgeConfig diagnostic;
    SLB_CHECK(slb::LoadConfigFile(path, diagnostic, error));
    SLB_CHECK(diagnostic.single_launch && diagnostic.diagnostics && !diagnostic.steam_enabled);
    SLB_CHECK(!std::filesystem::exists(once));
    SLB_CHECK(slb::SaveConfigFile(diagnostic.config_path, diagnostic, error));
    SLB_CHECK(slb::LoadConfigFile(path, config, error));
    SLB_CHECK(!config.single_launch && !config.diagnostics && config.steam_enabled);
    SLB_CHECK(config.listen_host == "127.0.0.1");
    SLB_CHECK(config.listen_port == 27015);
    SLB_CHECK(config.detection.interval_ms == 250);
    SLB_CHECK(config.detection.exclude_ports.size() == 2);
    SLB_CHECK(config.steam_enabled);
    SLB_CHECK(config.steam_prompt_on_join);
    SLB_CHECK(config.role_triggers && config.role_triggers->host.contains("Steam.AcceptConnection"));
    SLB_CHECK(config.role_triggers->join.size() == 2 && config.role_triggers->join.contains("EOS.SendPacket"));
    SLB_CHECK(config.log_file.find("logs") != std::string::npos);
    config.log_file = slb::WideToUtf8(TempPath(L"test #1\\slb.log"));
    config.status_file = slb::WideToUtf8(TempPath(L"test ; game\\status.txt"));
    SLB_CHECK(slb::SaveConfigFile(config.config_path, config, error));
    slb::BridgeConfig reloaded;
    SLB_CHECK(slb::LoadConfigFile(path, reloaded, error));
    SLB_CHECK(reloaded.role_triggers && reloaded.role_triggers->join == config.role_triggers->join);
    SLB_CHECK(reloaded.role_triggers->reset.contains("Steam.CloseListenSocket"));
    SLB_CHECK(reloaded.log_file == config.log_file && reloaded.status_file == config.status_file);
    HANDLE reader = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    SLB_CHECK(reader != INVALID_HANDLE_VALUE);
    config.listen_port = 33333;
    const bool replaced = slb::SaveConfigFile(config.config_path, config, error);
    CloseHandle(reader);
    SLB_CHECK(!replaced && !error.empty());
    SLB_CHECK(slb::LoadConfigFile(path, reloaded, error));
    SLB_CHECK(reloaded.listen_port == 27015);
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

bool TestTunnelListener() {
    sockaddr_in address{};
    address.sin_family = AF_INET;
    address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    auto reserve = [&]() {
        SOCKET server = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        address.sin_port = 0;
        int size = sizeof(address);
        if (bind(server, reinterpret_cast<sockaddr*>(&address), size) != 0 ||
            getsockname(server, reinterpret_cast<sockaddr*>(&address), &size) != 0) {
            closesocket(server);
            return INVALID_SOCKET;
        }
        return server;
    };
    SOCKET first = reserve();
    SLB_CHECK(first != INVALID_SOCKET);
    slb::SteamSnsAdapter adapter;
    slb::SteamSnsAdapter::Options options;
    options.host = true;
    options.listen_host = "127.0.0.1";
    options.host_listen_port = ntohs(address.sin_port);
    options.prompt_on_join = true;
    std::string error;
    closesocket(first);
    SLB_CHECK(adapter.Start(options, error));

    auto rejects_plain = [&](uint16_t port, const std::string& request = "plain-request") {
        SOCKET client = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        address.sin_port = htons(port);
        DWORD timeout = 5000;
        setsockopt(client, SOL_SOCKET, SO_RCVTIMEO, reinterpret_cast<const char*>(&timeout), sizeof(timeout));
        const int length = static_cast<int>(request.size());
        char reply{};
        bool rejected = false;
        if (connect(client, reinterpret_cast<sockaddr*>(&address), sizeof(address)) == 0 &&
            send(client, request.data(), length, 0) == length) {
            int received = recv(client, &reply, 1, 0);
            rejected = received == 0 || (received == SOCKET_ERROR && WSAGetLastError() == WSAECONNRESET);
        }
        closesocket(client);
        return rejected && adapter.ConnectionCount() == 0;
    };

    SOCKET second = reserve();
    SLB_CHECK(second != INVALID_SOCKET);
    const uint16_t next = ntohs(address.sin_port);
    SLB_CHECK(!adapter.ChangeHostPort(next, error));
    closesocket(second);
    SLB_CHECK(rejects_plain(options.host_listen_port));
    SLB_CHECK(adapter.ChangeHostPort(next, error));
    SLB_CHECK(rejects_plain(next));
    SLB_CHECK(rejects_plain(next, "SL"));
    DWORD before = 0;
    SLB_CHECK(GetProcessHandleCount(GetCurrentProcess(), &before));
    for (int i = 0; i < 24; ++i) SLB_CHECK(rejects_plain(next));
    DWORD after = 0;
    SLB_CHECK(GetProcessHandleCount(GetCurrentProcess(), &after));
    SLB_CHECK(after < before + 12);
    adapter.Stop();
    return true;
}

bool TestSteamDefaults() {
    const std::wstring path = TempPath(L"steam_defaults.ini");
    std::error_code ec;
    SLB_CHECK(WriteFileBytes(path,
        "[bridge]\nrole=host\n[tcp]\nenabled=true\nlisten_host=127.0.0.1\nlisten_port=30001\n"
        "target_host=127.0.0.1\ntarget_port=27015\n[udp]\nenabled=true\n[detect]\nenabled=true\n"));
    slb::BridgeConfig config;
    std::string error;
    SLB_CHECK(slb::LoadConfigFile(path, config, error));
    SLB_CHECK(config.steam_enabled);
    SLB_CHECK(config.steam_prompt_on_join);
    SLB_CHECK(slb::SaveConfigFile(config.config_path, config, error));
    {
        std::ifstream input{std::filesystem::path(path)};
        std::string saved{std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>()};
        SLB_CHECK(saved.find("[udp]") == std::string::npos);
        SLB_CHECK(saved.find("target_") == std::string::npos);
        SLB_CHECK(saved.find("listen_port=30001") != std::string::npos);
    }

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
    SLB_CHECK(!config.role_triggers);
    for (const char* rules : {"host_on=Steam.CreateLobby\n", "join_on=Other.Method\n",
             "join_on=Steam.ConnectP2P,Steam.ConnectP2P\n",
             "host_on=Steam.CreateLobby\njoin_on=Steam.ConnectP2P\nreset_on=Steam.CreateLobby\n"}) {
        SLB_CHECK(WriteFileBytes(path, std::string("[bridge]\nrole=join\n[compatibility]\n") + rules));
        SLB_CHECK(!slb::LoadConfigFile(path, config, error));
    }
    SLB_CHECK(WriteFileBytes(path, "[bridge]\nrole=join\n[compatibility]\nskip=true\njoin_on=EOS.SendPacket\n"));
    SLB_CHECK(slb::LoadConfigFile(path, config, error) && !config.role_triggers);
    SLB_CHECK(WriteFileBytes(path, "[bridge]\nrole=join\n[detect]\nenabled=false\n[steam]\nenabled=false\n"));
    SLB_CHECK(!slb::LoadConfigFile(path, config, error));
    for (const auto* obsolete : {
        "[tcp]\nenabled=true\nlisten_port=30001\ntarget_port=27015\n[steam]\nenabled=false\n",
        "[udp]\nenabled=true\nlisten_port=30002\ntarget_port=27015\n",
        "[bridge]\nrole=join\n[steam]\nenabled=true\nprompt_on_join=false\n"}) {
        SLB_CHECK(WriteFileBytes(path, obsolete));
        SLB_CHECK(!slb::LoadConfigFile(path, config, error));
    }
    SLB_CHECK(WriteFileBytes(path,
        "[bridge]\nrole=join\n[steam]\nenabled=true\nprompt_on_join=false\n"
        "last_join_host=host.example.com\nlast_join_port=33001\n"));
    SLB_CHECK(slb::LoadConfigFile(path, config, error));
    SLB_CHECK(config.steam_last_join_host == "host.example.com" && config.steam_last_join_port == 33001);

    std::filesystem::remove(path, ec);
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

bool TestDetectionOnlyStatus() {
    const std::wstring status_path = TempPath(L"runtime_status.txt");
    const std::wstring log_path = TempPath(L"runtime_log.txt");
    std::error_code ec;
    std::filesystem::remove(status_path, ec);

    slb::BridgeConfig config;
    config.diagnostics = true;
    config.steam_enabled = true;
    config.ui_mode = "overlay";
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
        return status_text.find("bridge.mode=diagnostic\n") != std::string::npos &&
               status_text.find("steam.adapter=disabled\n") != std::string::npos;
    });
    SLB_CHECK(wrote);
    SLB_CHECK(status_text.find("tunnel.") == std::string::npos);
    SLB_CHECK(status_text.find("direct.") == std::string::npos);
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
    const auto shortcut = dir / L"ui-hotkey.txt";
    SLB_CHECK(ReadShortcut(root).Label() == "F8");
    SLB_CHECK(WriteFileBytes(shortcut.wstring(), "Ctrl+F11"));
    SLB_CHECK(ReadShortcut(root).Label() == "Ctrl+F11");
    std::filesystem::remove(shortcut);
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
        {"tunnel listener, port change and plain connection rejection", TestTunnelListener},
        {"socket protocol detector", TestSocketDetector},
        {"passive diagnostic mode", TestDetectionOnlyStatus},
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
