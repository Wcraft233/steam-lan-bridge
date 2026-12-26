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
    int function_key = 8;
    bool control = false;
    std::string Label() const {
        if (!function_key) return {};
        return std::string(control ? "Ctrl+F" : "F") + std::to_string(function_key);
    }
    static Shortcut Parse(std::string_view text) {
        text = TrimEndpoint(text);
        if (text == "off") return {0, false};
        const bool ctrl = text.starts_with("Ctrl+");
        if (ctrl) text.remove_prefix(5);
        for (int i = 1; i <= 12; ++i)
            if (text == "F" + std::to_string(i)) return {i, ctrl};
        return {};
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
    void Finish(bool accepted) { state_.store(accepted ? State::Confirmed : State::Idle); }
private:
    enum class State { Idle, Editing, Applying, Confirmed };
    std::atomic<State> state_{State::Idle};
};

}  // namespace slb::ui
