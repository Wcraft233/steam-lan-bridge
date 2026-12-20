#include "notify.h"

#include "config.h"

#include <windows.h>

#include <array>
#include <string>
#include <thread>
#include <utility>

namespace slb {
namespace {

struct ToastState {
    std::wstring text;
    std::array<bool, 256> initial_keys{};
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
            HFONT font = CreateFontW(-18, 0, 0, 0, FW_SEMIBOLD, FALSE, FALSE, FALSE, DEFAULT_CHARSET,
                                     OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                                     DEFAULT_PITCH, L"Segoe UI");
            HGDIOBJ previous = SelectObject(dc, font);
            const wchar_t* text = state != nullptr ? state->text.c_str() : L"SteamLanBridge";
            RECT text_bounds{18, 0, bounds.right - 92, bounds.bottom};
            DrawTextW(dc, text, -1, &text_bounds, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            RECT close_bounds{bounds.right - 78, 12, bounds.right - 12, bounds.bottom - 12};
            HBRUSH close_background = CreateSolidBrush(RGB(68, 79, 92));
            FillRect(dc, &close_bounds, close_background);
            DeleteObject(close_background);
            DrawTextW(dc, L"关闭", -1, &close_bounds, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            SelectObject(dc, previous);
            DeleteObject(font);
            EndPaint(window, &paint);
            return 0;
        }
        case WM_TIMER:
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

void ShowToastThread(std::wstring text) {
    HINSTANCE instance = GetModuleHandleW(nullptr);
    WNDCLASSW window_class{};
    window_class.lpfnWndProc = ToastWindowProc;
    window_class.hInstance = instance;
    window_class.lpszClassName = L"SteamLanBridgeLoadedToast";
    RegisterClassW(&window_class);

    ToastState state{std::move(text)};
    for (int key = 0x08; key < 0xFE; ++key) {
        state.initial_keys[key] = (GetAsyncKeyState(key) & 0x8000) != 0;
    }
    const int width = 460;
    const int height = 60;
    const int x = GetSystemMetrics(SM_CXSCREEN) - width - 24;
    const int y = 24;
    HWND window = CreateWindowExW(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                                  window_class.lpszClassName, L"SteamLanBridge", WS_POPUP,
                                  x, y, width, height, nullptr, nullptr, instance, &state);
    if (window == nullptr) return;
    SetWindowPos(window, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    ShowWindow(window, SW_SHOWNOACTIVATE);
    SetTimer(window, 1, 20, nullptr);
    MSG message{};
    while (GetMessageW(&message, nullptr, 0, 0) > 0) {
        TranslateMessage(&message);
        DispatchMessageW(&message);
    }
}

}  // namespace

void ShowModuleLoadedToast(const std::string& version) {
    std::wstring text = L"SteamLanBridge " + Utf8ToWide(version) + L" 已加载";
    std::thread([text = std::move(text)] { ShowToastThread(text); }).detach();
}

}  // namespace slb
