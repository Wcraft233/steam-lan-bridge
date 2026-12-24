#include "dpi.h"

namespace slb::dpi {

UINT ForWindow(HWND window) {
    UINT value = window != nullptr ? GetDpiForWindow(window) : 0;
    if (value == 0) value = GetDpiForSystem();
    return value != 0 ? value : 96;
}

int Scale(int value, UINT dpi) {
    return MulDiv(value, dpi != 0 ? dpi : 96, 96);
}

ThreadAwarenessScope::ThreadAwarenessScope()
    : previous_(SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)) {
}

ThreadAwarenessScope::~ThreadAwarenessScope() {
    if (previous_ != nullptr) SetThreadDpiAwarenessContext(previous_);
}

}  // namespace slb::dpi
