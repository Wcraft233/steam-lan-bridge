#pragma once

#include "prompt_support.h"
#include <windows.h>
#include <mutex>

namespace slb::ui {

// Only a foreground dialog owns the cursor. Track a software pointer while
// the game keeps warping the Windows cursor or clipping it each frame.
class PromptCursor {
    std::mutex mutex_;
    PromptPointer pointer_;
    RECT original_clip_{};
    bool clipped_ = false;
    bool active_ = false;
    HCURSOR original_cursor_ = nullptr;

public:
    bool Update(HWND window, bool prompt) {
        if (!prompt && !active_) return false;
        const bool focused = window && GetForegroundWindow() == window;
        if (!prompt || !focused) {
            if (active_) {
                if (focused) {
                    if (clipped_) ClipCursor(&original_clip_);
                    SetCursor(original_cursor_);
                }
                std::lock_guard lock(mutex_);
                active_ = false;
            }
            return false;
        }
        RECT bounds{};
        GetClientRect(window, &bounds);
        if (!active_ || bounds.right != pointer_.width || bounds.bottom != pointer_.height) {
            POINT pos{};
            GetCursorPos(&pos);
            ScreenToClient(window, &pos);
            if (!active_) {
                clipped_ = GetClipCursor(&original_clip_) != FALSE;
                original_cursor_ = GetCursor();
            }
            std::lock_guard lock(mutex_);
            pointer_.Reset(pos.x, pos.y, bounds.right, bounds.bottom);
            active_ = true;
        }
        ClipCursor(nullptr);
        SetCursor(nullptr);
        return true;
    }

    void Input(UINT message, LPARAM param) {
        std::lock_guard lock(mutex_);
        if (!active_) return;
        if (message == WM_MOUSEMOVE) {
            pointer_.Move(static_cast<short>(LOWORD(param)), static_cast<short>(HIWORD(param)));
        } else if (message == WM_INPUT) {
            RAWINPUT raw{};
            UINT size = sizeof(raw);
            if (GetRawInputData(reinterpret_cast<HRAWINPUT>(param), RID_INPUT, &raw, &size, sizeof(RAWINPUTHEADER)) != UINT(-1)
                && raw.header.dwType == RIM_TYPEMOUSE && !(raw.data.mouse.usFlags & MOUSE_MOVE_ABSOLUTE))
                pointer_.Raw(raw.data.mouse.lLastX, raw.data.mouse.lLastY);
        }
    }

    POINT Position() {
        std::lock_guard lock(mutex_);
        return {pointer_.x, pointer_.y};
    }
};

}  // namespace slb::ui
