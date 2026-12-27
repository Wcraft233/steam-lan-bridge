#pragma once

#include "config.h"
#include "prompt_support.h"

#include <windows.h>

#include <atomic>
#include <filesystem>
#include <fstream>
#include <string_view>
#include <iterator>

namespace slb::ui {

enum class Language { Simplified, Traditional, English };

inline std::atomic<Language> language{Language::English};
#include "game_text.generated.h"

inline Language Resolve(std::string_view preference, LANGID system) {
    for (size_t i = 0; i < std::size(locale_codes); ++i)
        if (preference == locale_codes[i]) return static_cast<Language>(i);
    if (PRIMARYLANGID(system) != LANG_CHINESE) {
        char name[LOCALE_NAME_MAX_LENGTH]{};
        if (GetLocaleInfoA(MAKELCID(system, SORT_DEFAULT), LOCALE_SNAME, name, sizeof(name))) {
            std::string_view tag(name);
            for (auto code : {tag, tag.substr(0, tag.find('-'))})
                for (size_t i = 0; i < std::size(locale_codes); ++i)
                    if (code == locale_codes[i]) return static_cast<Language>(i);
        }
        return Language::English;
    }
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
