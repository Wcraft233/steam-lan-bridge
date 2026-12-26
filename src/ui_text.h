#pragma once

#include "config.h"
#include "prompt_support.h"

#include <windows.h>

#include <atomic>
#include <filesystem>
#include <fstream>
#include <string_view>

namespace slb::ui {

enum class Language { Simplified, Traditional, English };

inline Language Resolve(std::string_view preference, LANGID system) {
    if (preference == "zh-Hans") return Language::Simplified;
    if (preference == "zh-Hant") return Language::Traditional;
    if (preference == "en") return Language::English;
    if (PRIMARYLANGID(system) != LANG_CHINESE) return Language::English;
    switch (SUBLANGID(system)) {
        case SUBLANG_CHINESE_TRADITIONAL:
        case SUBLANG_CHINESE_HONGKONG:
        case SUBLANG_CHINESE_MACAU:
            return Language::Traditional;
        default:
            return Language::Simplified;
    }
}

// The GUI stores one preference alongside the game INIs. A standalone install
// without the file uses the Windows display language.
inline Language ReadLanguage(const std::string& config_dir) {
    const LANGID system = GetUserDefaultUILanguage();
    if (config_dir.empty()) return Resolve({}, system);
    std::ifstream file(std::filesystem::path(Utf8ToWide(config_dir)) / L"ui-language.txt", std::ios::binary);
    char buffer[32];
    if (!file || file.read(buffer, sizeof(buffer))) return Resolve({}, system);
    std::string_view value(buffer, static_cast<size_t>(file.gcount()));
    if (value.starts_with("\xef\xbb\xbf")) value.remove_prefix(3);
    constexpr std::string_view whitespace = " \t\r\n";
    const size_t first = value.find_first_not_of(whitespace);
    if (first == value.npos) return Resolve({}, system);
    return Resolve(value.substr(first, value.find_last_not_of(whitespace) - first + 1), system);
}

inline Shortcut ReadShortcut(const std::string& config_dir) {
    if (config_dir.empty()) return {};
    std::ifstream file(std::filesystem::path(Utf8ToWide(config_dir)) / L"ui-hotkey.txt", std::ios::binary);
    char buffer[32];
    if (!file || file.read(buffer, sizeof(buffer))) return {};
    return Shortcut::Parse({buffer, static_cast<size_t>(file.gcount())});
}

inline std::atomic<Language> language{Language::English};

struct Translation {
    const char* simplified;
    const char* traditional;
    const char* english;

    const char* Get(Language lang) const {
        if (lang == Language::Traditional) return traditional;
        if (lang == Language::Simplified) return simplified;
        return english;
    }

    std::wstring Wide() const { return Utf8ToWide(Get(language.load())); }
};

inline constexpr Translation HostTitle{"SteamLanBridge 主机设置", "SteamLanBridge 主機設定", "SteamLanBridge - Host"};
inline constexpr Translation JoinTitle{"SteamLanBridge 加入联机", "SteamLanBridge 加入連線", "SteamLanBridge - Join"};
inline constexpr Translation Settings{"联机设置", "連線設定", "Connection settings"};
inline constexpr Translation Persistence{"设置立即生效，下次启动时保留。", "設定立即生效，下次啟動時保留。",
                                         "Settings apply now and are saved for next time."};
inline constexpr Translation RoleLabel{"角色", "角色", "Role"};
inline constexpr Translation Host{"主机端", "主機端", "Host"};
inline constexpr Translation Join{"加入端", "加入端", "Join"};
inline constexpr Translation HostPort{"主机监听端口（TCP）", "主機監聽連接埠（TCP）", "Host listen port (TCP)"};
inline constexpr Translation Address{"房主地址（IP 或域名）", "房主位址（IP 或網域名稱）", "Host address (IP or domain)"};
inline constexpr Translation Port{"端口", "連接埠", "Port"};
inline constexpr Translation HostHint{"端口范围为 1–65535。朋友或 FRP 将连接到这个 TCP 端口。",
                                      "連接埠範圍為 1–65535。朋友或 FRP 會連線到此 TCP 連接埠。",
                                      "Friends or FRP connect to this TCP port (1-65535)."};
inline constexpr Translation JoinHint{"使用 FRP 等端口映射时，请填写映射后的域名或 IP 和端口。",
                                      "使用 FRP 等連接埠對應時，請填入對應後的網域名稱或 IP 和連接埠。",
                                      "For port forwarding, enter the mapped domain or IP and port."};
inline constexpr Translation Listening{"正在监听", "正在監聽", "Listening"};
inline constexpr Translation Reopen{"重新打开设置", "重新開啟設定", "Reopen settings"};
inline constexpr Translation PortFailed{"端口切换失败，仍在监听", "連接埠切換失敗，仍在監聽", "Port change failed. Still listening"};
inline constexpr Translation Paste{"可直接粘贴 IP:端口。", "可直接貼上 IP:連接埠。", "Paste an IP:port to fill both fields."};
inline constexpr Translation Ok{"确定", "確定", "OK"};
inline constexpr Translation Cancel{"取消", "取消", "Cancel"};
inline constexpr Translation InvalidHostPort{"请填写主机监听端口，范围 1–65535。", "請輸入主機監聽連接埠，範圍 1–65535。",
                                             "Enter a host listen port in the range 1-65535."};
inline constexpr Translation InvalidAddress{"请填写房主 IP 或域名。", "請輸入房主的 IP 或網域名稱。",
                                            "Enter the host IP address or domain."};
inline constexpr Translation InvalidPort{"请填写端口，范围 1–65535。", "請輸入連接埠，範圍 1–65535。",
                                         "Enter a port in the range 1-65535."};
inline constexpr Translation Loaded{"已加载", "已載入", "loaded"};
inline constexpr Translation Close{"关闭", "關閉", "Close"};
inline constexpr Translation Dismiss{"或按任意键关闭", "或按任意鍵關閉", "or press any key"};

inline std::string PromptInfo(uint16_t port, const std::string& shortcut, bool failed = false) {
    std::string text;
    if (port) text = std::string((failed ? PortFailed : Listening).Get(language.load())) + " TCP " + std::to_string(port);
    if (!shortcut.empty()) {
        if (!text.empty()) text += "   |   ";
        text += shortcut + " " + Reopen.Get(language.load());
    }
    return text;
}

}  // namespace slb::ui
