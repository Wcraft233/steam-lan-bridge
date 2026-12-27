#pragma once

#include <atomic>
#include <algorithm>
#include <charconv>
#include <cstdint>
#include <string>
#include <string_view>

namespace slb::ui {

inline std::string_view TrimEndpoint(std::string_view text) {
    constexpr auto spaces = " \t\r\n";
    const auto start = text.find_first_not_of(spaces);
    return start == text.npos ? std::string_view{} :
        text.substr(start, text.find_last_not_of(spaces) - start + 1);
}

inline bool SplitEndpoint(std::string_view text, std::string& host, uint16_t& port) {
    const auto sep = text.find(':');
    if (sep == text.npos) return false;
    const auto name = TrimEndpoint(text.substr(0, sep));
    const auto digits = TrimEndpoint(text.substr(sep + 1));
    if (name.empty() || name.find_first_of(" \t\r\n/\\@[]?#") != name.npos || digits.empty()) return false;
    uint16_t number = 0;
    const auto end = digits.data() + digits.size();
    const auto parsed = std::from_chars(digits.data(), end, number);
    if (parsed.ec != std::errc{} || parsed.ptr != end || number == 0) return false;
    host.assign(name);
    port = number;
    return true;
}

struct PromptPointer {
    int x = 0, y = 0, last_x = 0, last_y = 0;
    int width = 1, height = 1;
    bool relative = false;

    void Reset(int px, int py, int w, int h) {
        width = std::max(w, 1);
        height = std::max(h, 1);
        x = last_x = std::clamp(px, 0, width - 1);
        y = last_y = std::clamp(py, 0, height - 1);
        relative = false;
    }
    void Delta(int dx, int dy) {
        x = std::clamp(x + std::clamp(dx, -width, width), 0, width - 1);
        y = std::clamp(y + std::clamp(dy, -height, height), 0, height - 1);
    }
    // Ignore game-generated warps back to the center. Once relative input
    // arrives, ignore duplicate absolute messages for the rest of this prompt.
    void Move(int px, int py) {
        if (relative) return;
        if (px != width / 2 || py != height / 2) Delta(px - last_x, py - last_y);
        last_x = px;
        last_y = py;
    }
    void Raw(int dx, int dy) {
        if (!dx && !dy) return;
        relative = true;
        Delta(dx, dy);
    }
};

// The launcher stores one ASCII shortcut for all games, next to ui-language.txt.
struct Shortcut {
    int virtual_key = 0x77;  // F8
    bool control = false;
    bool alt = false;
    bool shift = false;
    std::string label = "F8";
    const std::string& Label() const { return label; }

    static Shortcut Parse(std::string_view text) {
        text = TrimEndpoint(text);
        if (text == "off" || text == "None") return {0, false, false, false, ""};
        Shortcut result;
        result.label = text;
        auto consume = [&](std::string_view prefix) {
            if (!text.starts_with(prefix)) return false;
            text.remove_prefix(prefix.size());
            return true;
        };
        result.control = consume("Ctrl+");
        result.alt = consume("Alt+");
        result.shift = consume("Shift+");
        result.virtual_key = KeyCode(text);
        return result.virtual_key ? result : Shortcut{};
    }

    static int KeyCode(std::string_view name) {
        if (name.size() == 1 && ((name[0] >= '0' && name[0] <= '9') ||
                                (name[0] >= 'A' && name[0] <= 'Z'))) return name[0];
        if (name.size() == 7 && name.starts_with("NumPad") && name[6] >= '0' && name[6] <= '9')
            return 0x60 + name[6] - '0';
        if (name.starts_with("F")) {
            for (int i = 1; i <= 24; ++i)
                if (name == "F" + std::to_string(i)) return 0x6f + i;
        }
        static constexpr struct { int code; std::string_view name; } special[] = {
            {0x08, "Backspace"}, {0x09, "Tab"}, {0x0d, "Enter"}, {0x13, "Pause"},
            {0x14, "CapsLock"}, {0x20, "Space"}, {0x21, "PageUp"}, {0x22, "PageDown"},
            {0x23, "End"}, {0x24, "Home"}, {0x25, "Left"}, {0x26, "Up"},
            {0x27, "Right"}, {0x28, "Down"}, {0x2c, "PrintScreen"}, {0x2d, "Insert"},
            {0x2e, "Delete"}, {0x5d, "Menu"}, {0x6a, "NumMultiply"}, {0x6b, "NumAdd"},
            {0x6d, "NumSubtract"}, {0x6e, "NumDecimal"}, {0x6f, "NumDivide"}, {0x90, "NumLock"},
            {0x91, "ScrollLock"}, {0xba, "Semicolon"}, {0xbb, "Plus"}, {0xbc, "Comma"},
            {0xbd, "Minus"}, {0xbe, "Period"}, {0xbf, "Slash"}, {0xc0, "Backtick"},
            {0xdb, "LeftBracket"}, {0xdc, "Backslash"}, {0xdd, "RightBracket"}, {0xde, "Quote"},
            {0xe2, "Oem102"},
        };
        for (const auto& key : special) if (key.name == name) return key.code;
        return 0;
    }
};

// Keep the networking role separate from UI confirmation. Games may raise
// both a lobby and a listen event while the same dialog is open.
class HostPrompt {
public:
    enum class Action { Open, Ignore, Remind };
    Action Begin(bool manual) {
        auto state = state_.load();
        for (;;) {
            if (state == State::Editing || state == State::Applying) return Action::Ignore;
            if (!manual && state == State::Confirmed) return Action::Remind;
            if (state_.compare_exchange_weak(state, State::Editing)) return Action::Open;
        }
    }
    void Applying() { state_.store(State::Applying); }
    void ForgetConfirmation() {
        auto confirmed = State::Confirmed;
        state_.compare_exchange_strong(confirmed, State::Idle);
    }
    void Finish(bool accepted) { state_.store(accepted ? State::Confirmed : State::Idle); }
private:
    enum class State { Idle, Editing, Applying, Confirmed };
    std::atomic<State> state_{State::Idle};
};

}  // namespace slb::ui
