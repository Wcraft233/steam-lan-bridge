#include "config.h"

#include <windows.h>

#include <algorithm>
#include <atomic>
#include <cerrno>
#include <cctype>
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <map>
#include <sstream>

namespace slb {
namespace {

std::string Trim(std::string s) {
    auto not_space = [](unsigned char c) { return !std::isspace(c); };
    s.erase(s.begin(), std::find_if(s.begin(), s.end(), not_space));
    s.erase(std::find_if(s.rbegin(), s.rend(), not_space).base(), s.end());
    return s;
}

std::string Lower(std::string s) {
    std::transform(s.begin(), s.end(), s.begin(), [](unsigned char c) {
        return static_cast<char>(std::tolower(c));
    });
    return s;
}

bool ParseBool(const std::string& raw, bool& value) {
    const std::string s = Lower(Trim(raw));
    if (s == "1" || s == "true" || s == "yes" || s == "on") {
        value = true;
        return true;
    }
    if (s == "0" || s == "false" || s == "no" || s == "off") {
        value = false;
        return true;
    }
    return false;
}

bool ParseEvents(const std::string& raw, const RoleTriggers::Events& allowed, RoleTriggers::Events& result) {
    if (raw.ends_with(',')) return false;
    std::istringstream stream(raw);
    std::string name;
    while (std::getline(stream, name, ',')) {
        name = Trim(name);
        if (!allowed.contains(name) || !result.insert(name).second) return false;
    }
    return true;
}

bool ParseUnsigned(const std::string& raw, unsigned long long max_value, unsigned long long& value) {
    const std::string s = Trim(raw);
    if (s.empty()) return false;

    char* end = nullptr;
    errno = 0;
    const unsigned long long parsed = std::strtoull(s.c_str(), &end, 10);
    if (errno != 0 || end == s.c_str() || *end != '\0' || parsed > max_value) return false;
    value = parsed;
    return true;
}

bool ParsePort(const std::string& raw, uint16_t& value) {
    unsigned long long parsed = 0;
    if (!ParseUnsigned(raw, 65535, parsed) || parsed == 0) return false;
    value = static_cast<uint16_t>(parsed);
    return true;
}

bool ParseUint32(const std::string& raw, uint32_t min_value, uint32_t max_value, uint32_t& value) {
    unsigned long long parsed = 0;
    if (!ParseUnsigned(raw, max_value, parsed) || parsed < min_value) return false;
    value = static_cast<uint32_t>(parsed);
    return true;
}

std::vector<uint16_t> ParsePortList(const std::string& raw, bool& ok) {
    std::vector<uint16_t> ports;
    ok = true;
    std::stringstream stream(raw);
    std::string token;
    while (std::getline(stream, token, ',')) {
        token = Trim(token);
        if (token.empty()) continue;
        uint16_t port = 0;
        if (!ParsePort(token, port)) {
            ok = false;
            return {};
        }
        ports.push_back(port);
    }
    return ports;
}

}  // namespace

const char* RoleName(Role role) {
    return role == Role::Host ? "host" : "join";
}

std::wstring Utf8ToWide(const std::string& value) {
    if (value.empty()) return {};
    const int size = MultiByteToWideChar(CP_UTF8, 0, value.data(), static_cast<int>(value.size()), nullptr, 0);
    if (size <= 0) return {};
    std::wstring result(static_cast<size_t>(size), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, value.data(), static_cast<int>(value.size()), result.data(), size);
    return result;
}

std::string WideToUtf8(const std::wstring& value) {
    if (value.empty()) return {};
    const int size = WideCharToMultiByte(CP_UTF8, 0, value.data(), static_cast<int>(value.size()), nullptr, 0, nullptr, nullptr);
    if (size <= 0) return {};
    std::string result(static_cast<size_t>(size), '\0');
    WideCharToMultiByte(CP_UTF8, 0, value.data(), static_cast<int>(value.size()), result.data(), size, nullptr, nullptr);
    return result;
}

std::string DirectoryOfUtf8(const std::string& path_utf8) {
    const std::filesystem::path path(Utf8ToWide(path_utf8));
    const std::filesystem::path parent = path.parent_path();
    return parent.empty() ? WideToUtf8(L".") : WideToUtf8(parent.wstring());
}

std::string JoinPathUtf8(const std::string& base_dir_utf8, const std::string& value) {
    const std::filesystem::path value_path(Utf8ToWide(value));
    if (value_path.is_absolute()) return WideToUtf8(value_path.wstring());
    const std::filesystem::path joined = std::filesystem::path(Utf8ToWide(base_dir_utf8)) / value_path;
    return WideToUtf8(joined.lexically_normal().wstring());
}

std::string GetEnvUtf8(const wchar_t* name) {
    return WideToUtf8(GetEnvWide(name));
}

std::wstring GetEnvWide(const wchar_t* name) {
    const DWORD size = GetEnvironmentVariableW(name, nullptr, 0);
    if (size == 0) return {};
    std::wstring value(static_cast<size_t>(size), L'\0');
    const DWORD written = GetEnvironmentVariableW(name, value.data(), size);
    if (written == 0 || written >= size) return {};
    value.resize(written);
    return value;
}

// Steam starts games out of process. Claim the manager's short-lived override once,
// keeping the regular INI intact for subsequent launches, including desktop shortcuts.
static bool TakeLaunchConfig(const std::wstring& path, std::string& contents) {
    const auto pending = path + L".slb-launch";
    HANDLE file = CreateFileW(pending.c_str(), GENERIC_READ | DELETE, 0, nullptr,
                              OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return false;
    FILETIME written{}, now{};
    GetSystemTimeAsFileTime(&now);
    const auto ticks = [](FILETIME time) {
        return (static_cast<uint64_t>(time.dwHighDateTime) << 32) | time.dwLowDateTime;
    };
    bool fresh = GetFileTime(file, nullptr, nullptr, &written) &&
                 ticks(now) - ticks(written) <= 300ULL * 10000000;
    LARGE_INTEGER size{};
    DWORD count = 0;
    bool claimed = false;
    if (GetFileSizeEx(file, &size) && size.QuadPart > 0 && size.QuadPart <= 65536) {
        contents.resize(static_cast<size_t>(size.QuadPart));
        if (ReadFile(file, contents.data(), static_cast<DWORD>(contents.size()), &count, nullptr) &&
            count == contents.size() && contents.rfind("# SteamLanBridge (GUI)", 0) == 0) {
            FILE_DISPOSITION_INFO disposition{TRUE};
            claimed = SetFileInformationByHandle(file, FileDispositionInfo, &disposition, sizeof(disposition)) != FALSE;
        }
    }
    CloseHandle(file);
    return fresh && claimed;
}

bool LoadConfigFile(const std::wstring& path, BridgeConfig& out, std::string& error) {
    out = BridgeConfig{};
    error.clear();

    std::string launch_text;
    out.single_launch = TakeLaunchConfig(path, launch_text);
    std::istringstream launch(launch_text);
    std::ifstream regular;
    if (!out.single_launch) regular.open(std::filesystem::path(path), std::ios::binary);
    std::istream& input = out.single_launch ? static_cast<std::istream&>(launch) : static_cast<std::istream&>(regular);
    if (!input) {
        error = "cannot open config file: " + WideToUtf8(path);
        return false;
    }

    const std::filesystem::path fs_path(path);
    out.config_path = WideToUtf8(fs_path.lexically_normal().wstring());
    out.config_dir = WideToUtf8(fs_path.parent_path().wstring());
    if (out.config_dir.empty()) out.config_dir = ".";

    std::map<std::string, std::string> values;
    std::string section;
    std::string line;
    bool first_line = true;
    while (std::getline(input, line)) {
        if (first_line) {
            first_line = false;
            if (line.size() >= 3 && static_cast<unsigned char>(line[0]) == 0xEF &&
                static_cast<unsigned char>(line[1]) == 0xBB &&
                static_cast<unsigned char>(line[2]) == 0xBF) {
                line.erase(0, 3);
            }
        }
        if (!line.empty() && line.back() == '\r') line.pop_back();
        line = Trim(line);
        if (line.empty() || line.front() == ';' || line.front() == '#') continue;

        // Strip a trailing comment when it is outside quoted values. This keeps
        // the annotated examples in the README valid as real config files.
        bool in_single_quotes = false;
        bool in_double_quotes = false;
        for (size_t i = 0; i < line.size(); ++i) {
            const char c = line[i];
            if (c == '\'' && !in_double_quotes) in_single_quotes = !in_single_quotes;
            if (c == '"' && !in_single_quotes) in_double_quotes = !in_double_quotes;
            if ((c == ';' || c == '#') && !in_single_quotes && !in_double_quotes) {
                if (i == 0 || std::isspace(static_cast<unsigned char>(line[i - 1])) != 0) {
                    line = Trim(line.substr(0, i));
                    break;
                }
            }
        }
        if (line.empty()) continue;

        if (line.front() == '[') {
            const auto end = line.find(']');
            if (end == std::string::npos) {
                error = "malformed section header: " + line;
                return false;
            }
            section = Lower(Trim(line.substr(1, end - 1)));
            if (section.empty()) {
                error = "empty section name";
                return false;
            }
            continue;
        }

        const auto equals = line.find('=');
        if (equals == std::string::npos) {
            error = "expected key=value: " + line;
            return false;
        }
        const std::string key = Lower(Trim(line.substr(0, equals)));
        std::string value = Trim(line.substr(equals + 1));
        if (value.size() >= 2 &&
            ((value.front() == '"' && value.back() == '"') ||
             (value.front() == '\'' && value.back() == '\''))) {
            value = value.substr(1, value.size() - 2);
        }
        if (key.empty() || section.empty()) {
            error = "key or section missing before '=': " + line;
            return false;
        }
        values[section + "." + key] = value;
    }

    const auto get = [&](const char* key, const std::string& fallback) {
        const auto it = values.find(key);
        return it == values.end() ? fallback : it->second;
    };

    const std::string role = Lower(get("bridge.role", "host"));
    if (role == "host") {
        out.role = Role::Host;
    } else if (role == "join") {
        out.role = Role::Join;
    } else {
        error = "bridge.role must be host or join";
        return false;
    }

    if (!ParseBool(get("detect.enabled", "true"), out.detection.enabled)) {
        error = "detect.enabled must be true/false";
        return false;
    }
    if (!ParseUint32(get("detect.interval_ms", "1000"), 100, 60000, out.detection.interval_ms)) {
        error = "detect.interval_ms must be an integer in 100..60000";
        return false;
    }
    if (!ParsePort(get("detect.min_port", "1024"), out.detection.min_port)) {
        error = "detect.min_port must be an integer in 1..65535";
        return false;
    }
    if (!ParsePort(get("detect.max_port", "65535"), out.detection.max_port)) {
        error = "detect.max_port must be an integer in 1..65535";
        return false;
    }
    if (out.detection.min_port > out.detection.max_port) {
        error = "detect.min_port must not be greater than detect.max_port";
        return false;
    }
    bool list_ok = true;
    out.detection.exclude_ports = ParsePortList(get("detect.exclude_ports", ""), list_ok);
    if (!list_ok) {
        error = "detect.exclude_ports must be a comma-separated list of ports";
        return false;
    }

    out.log_level = Lower(get("bridge.log_level", "info"));
    if (out.log_level != "debug" && out.log_level != "info" &&
        out.log_level != "warn" && out.log_level != "error") {
        error = "bridge.log_level must be debug, info, warn or error";
        return false;
    }

    out.log_file = JoinPathUtf8(out.config_dir, get("bridge.log_file", "slb.log"));
    out.status_file = JoinPathUtf8(out.config_dir, get("bridge.status_file", "slb_status.txt"));

    if (!ParseBool(get("diagnostics.enabled", "false"), out.diagnostics)) {
        error = "diagnostics.enabled must be true/false";
        return false;
    }
    if (out.diagnostics) {
        out.steam_enabled = false;
        out.steam_prompt_on_join = false;
        out.detection.enabled = true;
        out.ui_mode = "popup";
        return true;
    }

    bool tcp_enabled = false;
    if (!ParseBool(get("tcp.enabled", "false"), tcp_enabled)) {
        error = "tcp.enabled must be true/false";
        return false;
    }
    const bool join = out.role == Role::Join;
    if (!ParseBool(get("steam.enabled", join || tcp_enabled ? "true" : "false"), out.steam_enabled)) {
        error = "steam.enabled must be true/false";
        return false;
    }
    if (!ParseBool(get("steam.prompt_on_join", "true"), out.steam_prompt_on_join)) {
        error = "steam.prompt_on_join must be true/false";
        return false;
    }
    bool skip = false;
    if (!ParseBool(get("compatibility.skip", "false"), skip)) {
        error = "compatibility.skip must be true/false";
        return false;
    }
    if (!skip && out.steam_enabled && (values.contains("compatibility.host_on") ||
        values.contains("compatibility.join_on") || values.contains("compatibility.reset_on"))) {
        auto& rules = out.role_triggers.emplace();
        if (!ParseEvents(get("compatibility.host_on", ""), {"Steam.CreateLobby", "Steam.CreateListenSocketP2P",
                "Steam.AcceptConnection", "Steam.AcceptP2PSessionWithUser", "EOS.AcceptConnection"}, rules.host) ||
            !ParseEvents(get("compatibility.join_on", ""), {"Steam.ConnectP2P", "Steam.SendP2PPacket",
                "EOS.SendPacket"}, rules.join) || rules.join.empty() ||
            !ParseEvents(get("compatibility.reset_on", ""), {"Steam.CloseListenSocket", "Steam.CreateLobby",
                "Steam.CreateListenSocketP2P"}, rules.reset) ||
            std::any_of(rules.reset.begin(), rules.reset.end(), [&](const auto& key) { return rules.host.contains(key); })) {
            error = "invalid compatibility role triggers";
            return false;
        }
    }
    out.steam_last_join_host = get("steam.last_join_host", "");
    const std::string last_join_port = get("steam.last_join_port", "");
    if (!last_join_port.empty() && !ParsePort(last_join_port, out.steam_last_join_port)) {
        error = "steam.last_join_port must be an integer in 1..65535";
        return false;
    }
    out.ui_mode = Lower(get("ui.mode", "popup"));
    if (out.ui_mode != "overlay" && out.ui_mode != "popup") {
        error = "ui.mode must be overlay or popup";
        return false;
    }
    if (!out.steam_enabled) {
        bool udp_enabled = false;
        if (!ParseBool(get("udp.enabled", "false"), udp_enabled) || tcp_enabled || udp_enabled) {
            error = "standalone forwarding is unsupported; use a Steam/EOS tunnel";
            return false;
        }
        if (!out.detection.enabled) {
            error = "enable the Steam/EOS tunnel or port detection";
            return false;
        }
        out.steam_prompt_on_join = false;
    } else if (!join) {
        out.listen_host = get("tcp.listen_host", "0.0.0.0");
        if (!tcp_enabled || out.listen_host.empty() || !ParsePort(get("tcp.listen_port", ""), out.listen_port)) {
            error = "host requires tcp.enabled=true, a listen_host and a listen_port in 1..65535";
            return false;
        }
    } else if (!out.steam_prompt_on_join &&
               (out.steam_last_join_host.empty() || out.steam_last_join_port == 0)) {
        error = "fixed join requires steam.last_join_host and steam.last_join_port";
        return false;
    }
    return true;
}

bool WriteTextFileAtomically(const std::wstring& path, const std::string& text) {
    if (path.empty() || text.size() > MAXDWORD) return false;
    static std::atomic<uint64_t> sequence{0};
    const auto temporary = path + L"." + std::to_wstring(GetCurrentProcessId()) + L"." +
                           std::to_wstring(sequence.fetch_add(1)) + L".tmp";
    HANDLE file = CreateFileW(temporary.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return false;
    DWORD written = 0;
    const bool complete = WriteFile(file, text.data(), static_cast<DWORD>(text.size()), &written, nullptr) &&
                          written == text.size();
    const BOOL closed = CloseHandle(file);
    if (complete && closed && MoveFileExW(temporary.c_str(), path.c_str(), MOVEFILE_REPLACE_EXISTING)) return true;
    DeleteFileW(temporary.c_str());
    return false;
}

bool SaveConfigFile(const std::string& path, const BridgeConfig& config, std::string& error) {
    error.clear();
    if (config.single_launch) return true;
    std::ostringstream output;
    const auto bool_text = [](bool value) { return value ? "true" : "false"; };
    output << "[bridge]\n";
    output << "role=" << RoleName(config.role) << "\n";
    output << "log_level=" << config.log_level << "\n";
    output << "log_file=\"" << config.log_file << "\"\n";
    output << "status_file=\"" << config.status_file << "\"\n";
    if (config.steam_enabled && config.role == Role::Host) {
        output << "[tcp]\nenabled=true\n";
        output << "listen_host=" << config.listen_host << "\n";
        output << "listen_port=" << config.listen_port << "\n";
    }
    if (config.diagnostics) output << "[diagnostics]\nenabled=true\n";
    if (config.role_triggers) {
        output << "[compatibility]\n";
        auto write = [&](const char* key, const RoleTriggers::Events& names) {
            output << key << '=';
            for (auto it = names.begin(); it != names.end(); ++it) {
                if (it != names.begin()) output << ',';
                output << *it;
            }
            output << '\n';
        };
        write("host_on", config.role_triggers->host);
        write("join_on", config.role_triggers->join);
        write("reset_on", config.role_triggers->reset);
    }
    output << "[steam]\n";
    output << "enabled=" << bool_text(config.steam_enabled) << "\n";
    output << "prompt_on_join=" << bool_text(config.steam_prompt_on_join) << "\n";
    output << "last_join_host=" << config.steam_last_join_host << "\n";
    output << "last_join_port=" << (config.steam_last_join_port != 0 ? std::to_string(config.steam_last_join_port) : "") << "\n";
    output << "[ui]\n";
    output << "mode=" << config.ui_mode << "\n";
    output << "[detect]\n";
    output << "enabled=" << bool_text(config.detection.enabled) << "\n";
    output << "interval_ms=" << config.detection.interval_ms << "\n";
    output << "min_port=" << config.detection.min_port << "\n";
    output << "max_port=" << config.detection.max_port << "\n";
    if (!config.detection.exclude_ports.empty()) {
        output << "exclude_ports=";
        for (size_t i = 0; i < config.detection.exclude_ports.size(); ++i) {
            if (i != 0) output << ",";
            output << config.detection.exclude_ports[i];
        }
        output << "\n";
    }
    if (!output || !WriteTextFileAtomically(Utf8ToWide(path), output.str())) {
        error = "could not finish writing config file: " + path;
        return false;
    }
    return true;
}

}  // namespace slb
