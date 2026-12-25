#pragma once

#include <cstdint>
#include <string>
#include <vector>

namespace slb {

enum class Role {
    Host,
    Join,
};

struct BridgeEndpointConfig {
    bool enabled = false;
    std::string listen_host;
    uint16_t listen_port = 0;
    std::string target_host;
    uint16_t target_port = 0;
    uint32_t connect_timeout_ms = 3000;
    uint32_t idle_timeout_sec = 120;
};

struct DetectionConfig {
    bool enabled = true;
    uint32_t interval_ms = 1000;
    uint16_t min_port = 1024;
    uint16_t max_port = 65535;
    std::vector<uint16_t> exclude_ports;
};

struct BridgeConfig {
    Role role = Role::Host;
    BridgeEndpointConfig tcp;
    BridgeEndpointConfig udp;
    DetectionConfig detection;
    bool steam_enabled = true;
    bool steam_prompt_on_join = true;
    std::string ui_mode = "popup";
    std::string steam_last_join_host;
    uint16_t steam_last_join_port = 0;

    std::string log_level = "info";
    std::string log_file;
    std::string status_file;

    // Absolute, UTF-8. Populated by LoadConfigFile.
    std::string config_path;
    std::string config_dir;
};

// Parse an INI file. Returns false and fills `error` if the configuration is
// malformed. The path is wide because Windows game directories may contain
// non-UTF-8 characters that cannot be represented losslessly in a narrow path.
bool LoadConfigFile(const std::wstring& path, BridgeConfig& out, std::string& error);
bool SaveConfigFile(const std::string& path, const BridgeConfig& config, std::string& error);
bool WriteTextFileAtomically(const std::wstring& path, const std::string& text);

const char* RoleName(Role role);

std::wstring Utf8ToWide(const std::string& value);
std::string WideToUtf8(const std::wstring& value);
std::string DirectoryOfUtf8(const std::string& path_utf8);
std::string JoinPathUtf8(const std::string& base_dir_utf8, const std::string& value);
std::string GetEnvUtf8(const wchar_t* name);
std::wstring GetEnvWide(const wchar_t* name);

}  // namespace slb
