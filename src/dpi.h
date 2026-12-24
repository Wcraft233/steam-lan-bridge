#pragma once

#include <windows.h>

namespace slb::dpi {

UINT ForWindow(HWND window);
int Scale(int value, UINT dpi);

class ThreadAwarenessScope {
public:
    ThreadAwarenessScope();
    ~ThreadAwarenessScope();

    ThreadAwarenessScope(const ThreadAwarenessScope&) = delete;
    ThreadAwarenessScope& operator=(const ThreadAwarenessScope&) = delete;

private:
    DPI_AWARENESS_CONTEXT previous_;
};

}  // namespace slb::dpi
