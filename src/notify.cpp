#include "notify.h"

#include "config.h"
#include "dpi.h"
#include "network_quality.h"
#include "ui_text.h"

#include <windows.h>

#include <algorithm>
#include <array>
#include <string>
#include <thread>
#include <utility>

namespace slb {
namespace {

struct ToastState {
    std::wstring text;
    std::array<bool, 256> initial_keys{};
    UINT dpi = 96;
    bool passive = false;
};

LRESULT CALLBACK ToastWindowProc(HWND window, UINT message, WPARAM w_param, LPARAM l_param) {
    if (message == WM_NCCREATE) {
        auto* create = reinterpret_cast<CREATESTRUCTW*>(l_param);
        SetWindowLongPtrW(window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(create->lpCreateParams));
        return TRUE;
    }
    auto* state = reinterpret_cast<ToastState*>(GetWindowLongPtrW(window, GWLP_USERDATA));
    switch (message) {
        case WM_ERASEBKGND:
            return 1;
        case WM_PAINT: {
            PAINTSTRUCT paint{};
            HDC dc = BeginPaint(window, &paint);
            RECT bounds{};
            GetClientRect(window, &bounds);
            HBRUSH background = CreateSolidBrush(RGB(32, 37, 43));
            FillRect(dc, &bounds, background);
            DeleteObject(background);
            SetBkMode(dc, TRANSPARENT);
            SetTextColor(dc, RGB(242, 246, 250));
            const UINT window_dpi = state != nullptr ? state->dpi : 96;
            HFONT font = CreateFontW(-dpi::Scale(18, window_dpi), 0, 0, 0, FW_SEMIBOLD, FALSE, FALSE, FALSE,
                                     DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                                     DEFAULT_PITCH, L"Segoe UI");
            HGDIOBJ previous = SelectObject(dc, font);
            const wchar_t* text = state != nullptr ? state->text.c_str() : L"SteamLanBridge";
            RECT text_bounds{dpi::Scale(18, window_dpi), 0, bounds.right - dpi::Scale(state && state->passive ? 18 : 92, window_dpi), bounds.bottom};
            RECT measured = text_bounds;
            constexpr UINT format = DT_LEFT | DT_WORDBREAK | DT_NOPREFIX;
            DrawTextW(dc, text, -1, &measured, format | DT_CALCRECT);
            text_bounds.top = std::max<LONG>(0, (bounds.bottom - measured.bottom) / 2);
            DrawTextW(dc, text, -1, &text_bounds, format | DT_END_ELLIPSIS);
            if (state && state->passive) {
                EndPaint(window, &paint);
                return 0;
            }
            RECT close_bounds{bounds.right - dpi::Scale(78, window_dpi), dpi::Scale(12, window_dpi),
                              bounds.right - dpi::Scale(12, window_dpi), bounds.bottom - dpi::Scale(12, window_dpi)};
            HBRUSH close_background = CreateSolidBrush(RGB(68, 79, 92));
            FillRect(dc, &close_bounds, close_background);
            DeleteObject(close_background);
            DrawTextW(dc, ui::Close.Wide().c_str(), -1, &close_bounds, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            SelectObject(dc, previous);
            DeleteObject(font);
            EndPaint(window, &paint);
            return 0;
        }
        case WM_DPICHANGED: {
            if (state != nullptr) state->dpi = HIWORD(w_param);
            const RECT* suggested = reinterpret_cast<const RECT*>(l_param);
            SetWindowPos(window, nullptr, suggested->left, suggested->top,
                         suggested->right - suggested->left, suggested->bottom - suggested->top,
                         SWP_NOZORDER | SWP_NOACTIVATE);
            InvalidateRect(window, nullptr, TRUE);
            return 0;
        }
        case WM_NCHITTEST:
            if (state && state->passive) return HTTRANSPARENT;
            return DefWindowProcW(window, message, w_param, l_param);
        case WM_TIMER:
            if (state && state->passive) { DestroyWindow(window); return 0; }
            if (state != nullptr) {
                for (int key = 0x08; key < 0xFE; ++key) {
                    if (key >= 0x01 && key <= 0x06) continue;
                    if ((GetAsyncKeyState(key) & 0x8000) != 0 && !state->initial_keys[key]) {
                        DestroyWindow(window);
                        return 0;
                    }
                }
            }
            return 0;
        case WM_LBUTTONDOWN:
            DestroyWindow(window);
            return 0;
        case WM_KEYDOWN:
        case WM_SYSKEYDOWN:
            DestroyWindow(window);
            return 0;
        case WM_DESTROY:
            KillTimer(window, 1);
            PostQuitMessage(0);
            return 0;
        default:
            return DefWindowProcW(window, message, w_param, l_param);
    }
}

void ShowToastThread(std::wstring text, bool passive = false) {
    HINSTANCE instance = GetModuleHandleW(nullptr);
    WNDCLASSW window_class{};
    window_class.lpfnWndProc = ToastWindowProc;
    window_class.hInstance = instance;
    window_class.lpszClassName = L"SteamLanBridgeLoadedToast";
    RegisterClassW(&window_class);

    ToastState state{std::move(text)};
    state.passive = passive;
    for (int key = 0x08; !passive && key < 0xFE; ++key) {
        state.initial_keys[key] = (GetAsyncKeyState(key) & 0x8000) != 0;
    }
    dpi::ThreadAwarenessScope awareness;
    HWND reference_window = GetForegroundWindow();
    RECT work_area{0, 0, GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN)};
    MONITORINFO monitor_info{sizeof(monitor_info)};
    HMONITOR monitor = MonitorFromWindow(reference_window, MONITOR_DEFAULTTOPRIMARY);
    if (GetMonitorInfoW(monitor, &monitor_info)) work_area = monitor_info.rcWork;
    DWORD style = WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
    if (passive) style |= WS_EX_TRANSPARENT | WS_EX_LAYERED;
    HWND window = CreateWindowExW(style,
                                  window_class.lpszClassName, L"SteamLanBridge", WS_POPUP,
                                  work_area.left, work_area.top, 1, 1, nullptr, nullptr, instance, &state);
    if (window == nullptr) return;
    if (passive) SetLayeredWindowAttributes(window, 0, 245, LWA_ALPHA);
    state.dpi = dpi::ForWindow(window);
    const int margin = dpi::Scale(16, state.dpi);
    const int width = std::min<int>(dpi::Scale(460, state.dpi), work_area.right - work_area.left - 2 * margin);
    const int height = dpi::Scale(60, state.dpi);
    const int x = work_area.right - width - margin;
    const int y = work_area.top + margin;
    SetWindowPos(window, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    ShowWindow(window, SW_SHOWNOACTIVATE);
    SetTimer(window, 1, passive ? 4500 : 20, nullptr);
    MSG message{};
    while (GetMessageW(&message, nullptr, 0, 0) > 0) {
        TranslateMessage(&message);
        DispatchMessageW(&message);
    }
}

}  // namespace

// Called exclusively by the status thread. A layered, click-through surface
// keeps the desktop fallback independent of the game's input and render loops.
void UpdateNetworkWindow(unsigned flags) {
    static thread_local HWND window = nullptr;
    static thread_local unsigned shown = 0;
    HWND game = GetForegroundWindow();
    DWORD pid = 0;
    RECT rect{};
    if (!flags || !game || !GetWindowThreadProcessId(game, &pid) || pid != GetCurrentProcessId() ||
        IsIconic(game) || !GetClientRect(game, &rect) || rect.right < 160 || rect.bottom < 100) {
        if (window) DestroyWindow(window);
        window = nullptr;
        shown = 0;
        return;
    }
    if (!window) {
        window = CreateWindowExW(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            L"STATIC", L"", WS_POPUP | WS_DISABLED, 0, 0, 0, 0, nullptr, nullptr, nullptr, nullptr);
        if (!window) return;
    }
    MSG msg;
    while (PeekMessageW(&msg, window, 0, 0, PM_REMOVE)) DispatchMessageW(&msg);
    SIZE size{quality::Width(flags), 32};
    POINT origin{rect.right - size.cx - 16, 16};
    if (!ClientToScreen(game, &origin)) return;
    if (shown != flags) {
        BITMAPINFO info{};
        info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = size.cx;
        info.bmiHeader.biHeight = -size.cy;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        HDC dc = CreateCompatibleDC(nullptr);
        if (!dc) return;
        void* data = nullptr;
        HBITMAP bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &data, nullptr, 0);
        if (bitmap) {
            auto old = SelectObject(dc, bitmap);
            auto pixels = static_cast<uint32_t*>(data);
            std::fill_n(pixels, size.cx * size.cy, 0u);
            quality::DrawWarnings(flags, [&](int x, int y, int w, uint32_t rgb, unsigned a) {
                const auto channel = [&](int shift) { return (((rgb >> shift) & 255) * a / 255) << shift; };
                std::fill_n(pixels + y * size.cx + x, w, (a << 24) | channel(16) | channel(8) | channel(0));
            });
            BLENDFUNCTION blend{AC_SRC_OVER, 0, 255, AC_SRC_ALPHA};
            POINT source{};
            if (UpdateLayeredWindow(window, nullptr, &origin, &size, dc, &source, 0, &blend, ULW_ALPHA))
                shown = flags;
            SelectObject(dc, old);
            DeleteObject(bitmap);
        }
        DeleteDC(dc);
    }
    if (shown) SetWindowPos(window, HWND_TOPMOST, origin.x, origin.y, 0, 0,
        SWP_NOACTIVATE | SWP_NOSIZE | SWP_SHOWWINDOW);
}

void ShowModuleLoadedToast(const std::string& version) {
    std::wstring text = L"SteamLanBridge " + Utf8ToWide(version) + L" " + ui::Loaded.Wide();
    std::thread([text = std::move(text)] { ShowToastThread(text); }).detach();
}

void ShowPortToast(const std::string& text) {
    std::thread([text = Utf8ToWide(text)] { ShowToastThread(text, true); }).detach();
}

}  // namespace slb
