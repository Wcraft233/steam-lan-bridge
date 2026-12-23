#include "overlay_ui.h"

#include "config.h"
#include "log.h"

#include <windows.h>
#include <d3d11.h>
#include <d3d12.h>
#include <dxgi.h>
#include <dxgi1_2.h>
#include <dxgi1_3.h>
#include <dxgi1_4.h>
#include <MinHook.h>
#include <imgui.h>
#include <imgui_impl_dx11.h>
#include <imgui_impl_dx12.h>
#include <imgui_impl_opengl3.h>
#include <imgui_impl_win32.h>

#include <algorithm>
#include <chrono>
#include <condition_variable>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <mutex>
#include <string>

extern IMGUI_IMPL_API LRESULT ImGui_ImplWin32_WndProcHandler(HWND hWnd, UINT msg, WPARAM wParam, LPARAM lParam);

namespace slb::overlay {
namespace {

std::atomic<bool> g_enabled{false};
std::atomic<bool> g_overlay_ready{false};
std::atomic<bool> g_prompt_active{false};
std::atomic<bool> g_toast_active{false};
std::atomic<bool> g_toast_close_requested{false};

std::mutex g_state_mutex;
std::condition_variable g_state_cv;
PromptRequest g_request;
PromptResult g_result;
uint64_t g_request_generation = 0;
bool g_prompt_pending = false;
bool g_prompt_done = false;
bool g_toast_pending = false;
std::string g_toast_version;

std::mutex g_render_mutex;
ID3D11Device* g_device = nullptr;
ID3D11DeviceContext* g_context = nullptr;
ID3D11RenderTargetView* g_render_target = nullptr;
IDXGISwapChain* g_swapchain = nullptr;
HWND g_window = nullptr;
WNDPROC g_old_window_proc = nullptr;
bool g_imgui_initialized = false;
bool g_use_chinese = false;
bool g_ui_state_initialized = false;
uint64_t g_ui_generation = 0;
bool g_ui_host_role = false;
bool g_ui_focus_first = false;
char g_ui_join_host[512]{};
char g_ui_join_port[16]{};
char g_ui_host_port[16]{};
std::string g_ui_error;
bool g_cursor_activated = false;
std::atomic<bool> g_unsupported_logged{false};

enum class RendererKind {
    None,
    D3D11,
    D3D12,
    OpenGL,
};

RendererKind g_renderer = RendererKind::None;
ID3D12Device* g_d3d12_device = nullptr;
ID3D12CommandQueue* g_d3d12_queue = nullptr;
ID3D12CommandAllocator* g_d3d12_allocator = nullptr;
ID3D12GraphicsCommandList* g_d3d12_command_list = nullptr;
ID3D12DescriptorHeap* g_d3d12_rtv_heap = nullptr;
ID3D12DescriptorHeap* g_d3d12_srv_heap = nullptr;
ID3D12Fence* g_d3d12_fence = nullptr;
HANDLE g_d3d12_fence_event = nullptr;
UINT64 g_d3d12_fence_value = 0;
UINT g_d3d12_rtv_descriptor_size = 0;
UINT g_d3d12_buffer_count = 0;
DXGI_FORMAT g_d3d12_format = DXGI_FORMAT_UNKNOWN;
IDXGISwapChain3* g_d3d12_swapchain3 = nullptr;

using FnPresent = HRESULT(WINAPI*)(IDXGISwapChain*, UINT, UINT);
using FnPresent1 = HRESULT(WINAPI*)(IDXGISwapChain1*, UINT, UINT, const DXGI_PRESENT_PARAMETERS*);
using FnResizeBuffers = HRESULT(WINAPI*)(IDXGISwapChain*, UINT, UINT, UINT, DXGI_FORMAT, UINT);
FnPresent g_present_original = nullptr;
FnPresent1 g_present1_original = nullptr;
FnResizeBuffers g_resize_buffers_original = nullptr;
std::atomic<bool> g_opengl_hook_attempted{false};
using FnWglSwapBuffers = BOOL(WINAPI*)(HDC);
FnWglSwapBuffers g_wgl_swap_original = nullptr;

const char* T(const char* chinese, const char* english) {
    return g_use_chinese ? chinese : english;
}

bool ParsePort(const char* text, uint16_t& port) {
    if (text == nullptr || *text == '\0') return false;
    char* end = nullptr;
    const unsigned long value = std::strtoul(text, &end, 10);
    if (end == text || end == nullptr) return false;
    while (*end != '\0') {
        if (*end != ' ' && *end != '\t' && *end != '\r' && *end != '\n') return false;
        ++end;
    }
    if (value == 0 || value > 65535) return false;
    port = static_cast<uint16_t>(value);
    return true;
}

void CopyText(char* destination, size_t capacity, const std::string& text) {
    if (destination == nullptr || capacity == 0) return;
    const size_t length = std::min(text.size(), capacity - 1);
    std::memcpy(destination, text.data(), length);
    destination[length] = '\0';
}

void ReleaseRenderTarget() {
    if (g_render_target != nullptr) {
        g_render_target->Release();
        g_render_target = nullptr;
    }
}

bool EnsureRenderTarget(IDXGISwapChain* swapchain) {
    if (g_device == nullptr || g_context == nullptr || swapchain == nullptr) return false;
    if (g_render_target != nullptr) return true;

    ID3D11Texture2D* backbuffer = nullptr;
    if (FAILED(swapchain->GetBuffer(0, IID_PPV_ARGS(&backbuffer))) || backbuffer == nullptr) return false;
    const HRESULT result = g_device->CreateRenderTargetView(backbuffer, nullptr, &g_render_target);
    backbuffer->Release();
    return SUCCEEDED(result) && g_render_target != nullptr;
}

LRESULT CALLBACK OverlayWindowProc(HWND window, UINT message, WPARAM w_param, LPARAM l_param) {
    const bool prompt_active = g_prompt_active.load();
    const bool toast_active = g_toast_active.load();
    if (prompt_active || toast_active) {
        if (ImGui::GetCurrentContext() != nullptr) {
            ImGui_ImplWin32_WndProcHandler(window, message, w_param, l_param);
        }
        if (toast_active && (message == WM_KEYDOWN || message == WM_SYSKEYDOWN || message == WM_CHAR ||
                             message == WM_LBUTTONDOWN || message == WM_RBUTTONDOWN ||
                             message == WM_MBUTTONDOWN || message == WM_XBUTTONDOWN)) {
            g_toast_close_requested.store(true);
        }
        switch (message) {
            case WM_KEYDOWN:
            case WM_KEYUP:
            case WM_CHAR:
            case WM_SYSKEYDOWN:
            case WM_SYSKEYUP:
            case WM_SYSCHAR:
            case WM_MOUSEMOVE:
            case WM_LBUTTONDOWN:
            case WM_LBUTTONUP:
            case WM_LBUTTONDBLCLK:
            case WM_RBUTTONDOWN:
            case WM_RBUTTONUP:
            case WM_RBUTTONDBLCLK:
            case WM_MBUTTONDOWN:
            case WM_MBUTTONUP:
            case WM_MBUTTONDBLCLK:
            case WM_XBUTTONDOWN:
            case WM_XBUTTONUP:
            case WM_XBUTTONDBLCLK:
            case WM_MOUSEWHEEL:
            case WM_MOUSEHWHEEL:
            case WM_INPUT:
                return 0;
            default:
                break;
        }
    }
    return g_old_window_proc != nullptr
        ? CallWindowProcW(g_old_window_proc, window, message, w_param, l_param)
        : DefWindowProcW(window, message, w_param, l_param);
}

void InitializeUiState(const PromptRequest& request) {
    g_ui_generation = g_request_generation;
    g_ui_state_initialized = true;
    g_ui_host_role = request.kind == PromptKind::Host;
    g_ui_error.clear();
    CopyText(g_ui_join_host, sizeof(g_ui_join_host), request.join_host);
    const std::string join_port = request.join_port != 0 ? std::to_string(request.join_port) : std::string();
    CopyText(g_ui_join_port, sizeof(g_ui_join_port), join_port);
    const std::string host_port = request.host_port != 0 ? std::to_string(request.host_port) : "30001";
    CopyText(g_ui_host_port, sizeof(g_ui_host_port), host_port);
}

void DrawPrompt(PromptResult& result, bool& submitted) {
    ImGuiViewport* viewport = ImGui::GetMainViewport();
    const ImVec2 center(viewport->WorkPos.x + viewport->WorkSize.x * 0.5f,
                        viewport->WorkPos.y + viewport->WorkSize.y * 0.5f);
    ImGui::SetNextWindowPos(center, ImGuiCond_Always, ImVec2(0.5f, 0.5f));
    ImGui::SetNextWindowFocus();
    ImGui::SetNextWindowBgAlpha(0.97f);
    const ImGuiWindowFlags flags = ImGuiWindowFlags_NoCollapse | ImGuiWindowFlags_AlwaysAutoResize |
                                   ImGuiWindowFlags_NoSavedSettings | ImGuiWindowFlags_NoMove;
    bool open = true;
    if (!ImGui::Begin(T("SteamLanBridge 联机设置", "SteamLanBridge Connection Settings"), &open, flags)) {
        ImGui::End();
        if (!open) {
            result = PromptResult{};
            submitted = true;
        }
        return;
    }

    ImGui::TextUnformatted(T("此设置直接作用于本次联机；保存后在下次启动继续使用。",
                             "These settings apply to this session and are remembered for the next launch."));
    ImGui::Spacing();

    const char* roles[] = {T("主机端", "Host"), T("加入端", "Join")};
    int role_index = g_ui_host_role ? 0 : 1;
    ImGui::SetNextItemWidth(260.0f);
    if (ImGui::Combo(T("角色", "Role"), &role_index, roles, 2)) {
        g_ui_host_role = role_index == 0;
        g_ui_error.clear();
    }

    if (g_ui_focus_first) {
        ImGui::SetKeyboardFocusHere();
        g_ui_focus_first = false;
    }
    if (g_ui_host_role) {
        ImGui::TextUnformatted(T("主机监听端口（TCP）", "Host listen port (TCP)"));
        ImGui::SetNextItemWidth(180.0f);
        ImGui::InputText("##slb_host_port", g_ui_host_port, sizeof(g_ui_host_port),
                         ImGuiInputTextFlags_CharsDecimal | ImGuiInputTextFlags_AutoSelectAll);
        ImGui::TextWrapped(T("填主机对外监听端口，范围 1–65535；朋友或 FRP 连接到这个端口。",
                             "The host's public TCP port (1-65535). Friends or FRP connect to this port."));
    } else {
        ImGui::TextUnformatted(T("对方直连地址（IP 或域名）", "Peer address (IP or domain)"));
        ImGui::SetNextItemWidth(420.0f);
        ImGui::InputText("##slb_join_host", g_ui_join_host, sizeof(g_ui_join_host),
                         ImGuiInputTextFlags_AutoSelectAll);
        ImGui::TextUnformatted(T("端口", "Port"));
        ImGui::SetNextItemWidth(180.0f);
        ImGui::InputText("##slb_join_port", g_ui_join_port, sizeof(g_ui_join_port),
                         ImGuiInputTextFlags_CharsDecimal | ImGuiInputTextFlags_AutoSelectAll);
        ImGui::TextWrapped(T("跨公网时填 FRP 等端口映射后的主机域名或 IP 和端口。",
                             "For internet play, enter the host IP/domain and the mapped FRP port."));
    }

    if (!g_ui_error.empty()) {
        ImGui::PushStyleColor(ImGuiCol_Text, ImVec4(1.0f, 0.45f, 0.40f, 1.0f));
        ImGui::TextWrapped("%s", g_ui_error.c_str());
        ImGui::PopStyleColor();
    }
    ImGui::Spacing();

    bool submit = ImGui::Button(T("确定", "OK"), ImVec2(110.0f, 0.0f));
    ImGui::SameLine();
    bool cancel = ImGui::Button(T("取消", "Cancel"), ImVec2(110.0f, 0.0f));
    if (ImGui::IsKeyPressed(ImGuiKey_Enter, false) || ImGui::IsKeyPressed(ImGuiKey_KeypadEnter, false)) submit = true;
    if (ImGui::IsKeyPressed(ImGuiKey_Escape, false)) cancel = true;

    if (submit) {
        uint16_t port = 0;
        if (g_ui_host_role) {
            if (!ParsePort(g_ui_host_port, port)) {
                g_ui_error = T("请填主机监听端口，范围 1–65535。", "Enter a host listen port in 1-65535.");
            } else {
                result.accepted = true;
                result.host_role = true;
                result.port = port;
                submitted = true;
            }
        } else {
            std::string host(g_ui_join_host);
            host.erase(0, host.find_first_not_of(" \t\r\n"));
            if (host.empty()) {
                g_ui_error = T("请填对方直连 IP 或域名。", "Enter the peer IP or domain.");
            } else if (!ParsePort(g_ui_join_port, port)) {
                g_ui_error = T("请填端口，范围 1–65535。", "Enter a port in 1-65535.");
            } else {
                result.accepted = true;
                result.host_role = false;
                result.host = host;
                result.port = port;
                submitted = true;
            }
        }
    } else if (cancel || !open) {
        result = PromptResult{};
        submitted = true;
    }
    ImGui::End();
}

void DrawToast(bool& closed) {
    ImGuiViewport* viewport = ImGui::GetMainViewport();
    ImGui::SetNextWindowPos(ImVec2(viewport->WorkPos.x + viewport->WorkSize.x - 24.0f, viewport->WorkPos.y + 24.0f),
                            ImGuiCond_Always, ImVec2(1.0f, 0.0f));
    ImGui::SetNextWindowBgAlpha(0.94f);
    const ImGuiWindowFlags flags = ImGuiWindowFlags_NoDecoration | ImGuiWindowFlags_AlwaysAutoResize |
                                   ImGuiWindowFlags_NoSavedSettings | ImGuiWindowFlags_NoNav;
    if (ImGui::Begin("##slb_loaded_toast", nullptr, flags)) {
        ImGui::Text(T("SteamLanBridge %s 已加载（按任意键或点击关闭）", "SteamLanBridge %s loaded (press any key or close)"),
                    g_toast_version.c_str());
        ImGui::SameLine();
        if (ImGui::Button(T("关闭", "Close"))) closed = true;
    }
    ImGui::End();
}

bool InitializeImGuiCommon() {
    IMGUI_CHECKVERSION();
    ImGui::CreateContext();
    ImGuiIO& io = ImGui::GetIO();
    io.IniFilename = nullptr;
    io.LogFilename = nullptr;
    io.ConfigFlags |= ImGuiConfigFlags_NavEnableKeyboard;
    ImGui::StyleColorsDark();
    ImGui::GetStyle().WindowRounding = 8.0f;
    ImGui::GetStyle().FrameRounding = 4.0f;

    wchar_t windows_directory[MAX_PATH]{};
    if (GetWindowsDirectoryW(windows_directory, MAX_PATH) != 0) {
        std::wstring font_path = std::wstring(windows_directory) + L"\\Fonts\\msyh.ttc";
        ImFontConfig font_config{};
        font_config.FontNo = 0;
        font_config.OversampleH = 2;
        font_config.OversampleV = 2;
        ImFont* font = io.Fonts->AddFontFromFileTTF(WideToUtf8(font_path).c_str(), 18.0f, &font_config,
                                                    io.Fonts->GetGlyphRangesChineseSimplifiedCommon());
        if (font != nullptr) {
            io.FontDefault = font;
            g_use_chinese = true;
        }
    }
    if (io.Fonts->Fonts.empty()) io.Fonts->AddFontDefault();
    ImGui_ImplWin32_Init(g_window);
    g_old_window_proc = reinterpret_cast<WNDPROC>(GetWindowLongPtrW(g_window, GWLP_WNDPROC));
    SetWindowLongPtrW(g_window, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(&OverlayWindowProc));
    return true;
}

void ReleaseD3D12Targets() {
    if (g_d3d12_rtv_heap != nullptr) {
        g_d3d12_rtv_heap->Release();
        g_d3d12_rtv_heap = nullptr;
    }
}

void ResetD3D12Resources() {
    ReleaseD3D12Targets();
    if (g_d3d12_swapchain3 != nullptr) {
        g_d3d12_swapchain3->Release();
        g_d3d12_swapchain3 = nullptr;
    }
    if (g_d3d12_command_list != nullptr) {
        g_d3d12_command_list->Release();
        g_d3d12_command_list = nullptr;
    }
    if (g_d3d12_allocator != nullptr) {
        g_d3d12_allocator->Release();
        g_d3d12_allocator = nullptr;
    }
    if (g_d3d12_queue != nullptr) {
        g_d3d12_queue->Release();
        g_d3d12_queue = nullptr;
    }
    if (g_d3d12_srv_heap != nullptr) {
        g_d3d12_srv_heap->Release();
        g_d3d12_srv_heap = nullptr;
    }
    if (g_d3d12_fence != nullptr) {
        g_d3d12_fence->Release();
        g_d3d12_fence = nullptr;
    }
    if (g_d3d12_fence_event != nullptr) {
        CloseHandle(g_d3d12_fence_event);
        g_d3d12_fence_event = nullptr;
    }
    if (g_d3d12_device != nullptr) {
        g_d3d12_device->Release();
        g_d3d12_device = nullptr;
    }
    g_d3d12_buffer_count = 0;
    g_d3d12_rtv_descriptor_size = 0;
    g_d3d12_format = DXGI_FORMAT_UNKNOWN;
}

bool EnsureD3D12Targets(IDXGISwapChain* swapchain) {
    if (g_d3d12_rtv_heap != nullptr) return true;
    if (g_d3d12_device == nullptr || swapchain == nullptr) return false;
    DXGI_SWAP_CHAIN_DESC description{};
    if (FAILED(swapchain->GetDesc(&description)) || description.BufferCount == 0) return false;

    D3D12_DESCRIPTOR_HEAP_DESC heap_description{};
    heap_description.Type = D3D12_DESCRIPTOR_HEAP_TYPE_RTV;
    heap_description.NumDescriptors = description.BufferCount;
    heap_description.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_NONE;
    if (FAILED(g_d3d12_device->CreateDescriptorHeap(&heap_description, IID_PPV_ARGS(&g_d3d12_rtv_heap)))) {
        return false;
    }
    g_d3d12_rtv_descriptor_size = g_d3d12_device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_RTV);
    g_d3d12_buffer_count = description.BufferCount;
    g_d3d12_format = description.BufferDesc.Format;
    D3D12_CPU_DESCRIPTOR_HANDLE handle = g_d3d12_rtv_heap->GetCPUDescriptorHandleForHeapStart();
    for (UINT i = 0; i < description.BufferCount; ++i) {
        ID3D12Resource* backbuffer = nullptr;
        if (FAILED(swapchain->GetBuffer(i, IID_PPV_ARGS(&backbuffer))) || backbuffer == nullptr) {
            ReleaseD3D12Targets();
            return false;
        }
        g_d3d12_device->CreateRenderTargetView(backbuffer, nullptr, handle);
        backbuffer->Release();
        handle.ptr += g_d3d12_rtv_descriptor_size;
    }
    return true;
}

bool InitializeD3D12(IDXGISwapChain* swapchain) {
    ID3D12Device* device = nullptr;
    const HRESULT result = swapchain->GetDevice(IID_PPV_ARGS(&device));
    if (FAILED(result) || device == nullptr) return false;

    IDXGISwapChain3* swapchain3 = nullptr;
    if (FAILED(swapchain->QueryInterface(IID_PPV_ARGS(&swapchain3))) || swapchain3 == nullptr) {
        device->Release();
        return false;
    }
    DXGI_SWAP_CHAIN_DESC description{};
    if (FAILED(swapchain->GetDesc(&description)) || description.OutputWindow == nullptr) {
        swapchain3->Release();
        device->Release();
        return false;
    }

    D3D12_COMMAND_QUEUE_DESC queue_description{};
    queue_description.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
    ID3D12CommandQueue* queue = nullptr;
    ID3D12CommandAllocator* allocator = nullptr;
    ID3D12GraphicsCommandList* command_list = nullptr;
    ID3D12DescriptorHeap* srv_heap = nullptr;
    ID3D12Fence* fence = nullptr;
    HANDLE fence_event = nullptr;
    bool ok = SUCCEEDED(device->CreateCommandQueue(&queue_description, IID_PPV_ARGS(&queue))) &&
              SUCCEEDED(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&allocator))) &&
              SUCCEEDED(device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, allocator, nullptr,
                                                  IID_PPV_ARGS(&command_list)));
    if (ok) {
        command_list->Close();
        D3D12_DESCRIPTOR_HEAP_DESC srv_description{};
        srv_description.Type = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV;
        srv_description.NumDescriptors = 1;
        srv_description.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE;
        ok = SUCCEEDED(device->CreateDescriptorHeap(&srv_description, IID_PPV_ARGS(&srv_heap)));
    }
    if (ok) {
        ok = SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&fence)));
        if (ok) {
            fence_event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
            ok = fence_event != nullptr;
        }
    }
    if (!ok) {
        if (fence_event != nullptr) CloseHandle(fence_event);
        if (fence != nullptr) fence->Release();
        if (srv_heap != nullptr) srv_heap->Release();
        if (command_list != nullptr) command_list->Release();
        if (allocator != nullptr) allocator->Release();
        if (queue != nullptr) queue->Release();
        swapchain3->Release();
        device->Release();
        return false;
    }

    g_d3d12_device = device;
    g_d3d12_queue = queue;
    g_d3d12_allocator = allocator;
    g_d3d12_command_list = command_list;
    g_d3d12_srv_heap = srv_heap;
    g_d3d12_fence = fence;
    g_d3d12_fence_event = fence_event;
    g_d3d12_fence_value = 0;
    g_d3d12_swapchain3 = swapchain3;
    g_window = description.OutputWindow;
    g_swapchain = swapchain;

    if (!EnsureD3D12Targets(swapchain)) {
        ResetD3D12Resources();
        return false;
    }
    InitializeImGuiCommon();
    ImGui_ImplDX12_Init(g_d3d12_device, 1, description.BufferDesc.Format, g_d3d12_srv_heap,
                        g_d3d12_srv_heap->GetCPUDescriptorHandleForHeapStart(),
                        g_d3d12_srv_heap->GetGPUDescriptorHandleForHeapStart());
    g_imgui_initialized = true;
    g_renderer = RendererKind::D3D12;
    SLB_LOG_INFO("overlay: D3D12 ImGui initialized");
    return true;
}

bool RenderD3D12(IDXGISwapChain* swapchain) {
    if (!EnsureD3D12Targets(swapchain) || g_d3d12_swapchain3 == nullptr || g_d3d12_command_list == nullptr) {
        return false;
    }
    const UINT index = g_d3d12_swapchain3->GetCurrentBackBufferIndex();
    if (index >= g_d3d12_buffer_count) return false;
    ID3D12Resource* backbuffer = nullptr;
    if (FAILED(swapchain->GetBuffer(index, IID_PPV_ARGS(&backbuffer))) || backbuffer == nullptr) return false;

    if (FAILED(g_d3d12_command_list->Reset(g_d3d12_allocator, nullptr))) {
        backbuffer->Release();
        return false;
    }
    D3D12_RESOURCE_BARRIER barrier{};
    barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Transition.pResource = backbuffer;
    barrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    barrier.Transition.StateBefore = D3D12_RESOURCE_STATE_PRESENT;
    barrier.Transition.StateAfter = D3D12_RESOURCE_STATE_RENDER_TARGET;
    g_d3d12_command_list->ResourceBarrier(1, &barrier);
    D3D12_CPU_DESCRIPTOR_HANDLE rtv = g_d3d12_rtv_heap->GetCPUDescriptorHandleForHeapStart();
    rtv.ptr += static_cast<SIZE_T>(index) * g_d3d12_rtv_descriptor_size;
    g_d3d12_command_list->OMSetRenderTargets(1, &rtv, FALSE, nullptr);
    ID3D12DescriptorHeap* heaps[] = {g_d3d12_srv_heap};
    g_d3d12_command_list->SetDescriptorHeaps(1, heaps);
    ImGui_ImplDX12_RenderDrawData(ImGui::GetDrawData(), g_d3d12_command_list);
    barrier.Transition.StateBefore = D3D12_RESOURCE_STATE_RENDER_TARGET;
    barrier.Transition.StateAfter = D3D12_RESOURCE_STATE_PRESENT;
    g_d3d12_command_list->ResourceBarrier(1, &barrier);
    if (FAILED(g_d3d12_command_list->Close())) {
        backbuffer->Release();
        return false;
    }
    ID3D12CommandList* lists[] = {reinterpret_cast<ID3D12CommandList*>(g_d3d12_command_list)};
    g_d3d12_queue->ExecuteCommandLists(1, lists);
    const UINT64 fence_value = ++g_d3d12_fence_value;
    g_d3d12_queue->Signal(g_d3d12_fence, fence_value);
    if (g_d3d12_fence->GetCompletedValue() < fence_value) {
        g_d3d12_fence->SetEventOnCompletion(fence_value, g_d3d12_fence_event);
        WaitForSingleObject(g_d3d12_fence_event, INFINITE);
    }
    backbuffer->Release();
    return true;
}

struct OverlaySurface {
    IDXGISwapChain* swapchain = nullptr;
    HDC hdc = nullptr;
};

bool EnsureImGui(IDXGISwapChain* swapchain);

bool EnsureOpenGL(HDC hdc) {
    std::lock_guard<std::mutex> lock(g_render_mutex);
    if (g_imgui_initialized) return g_renderer == RendererKind::OpenGL;
    if (hdc == nullptr || wglGetCurrentContext() == nullptr) return false;
    HWND window = WindowFromDC(hdc);
    if (window == nullptr) window = GetForegroundWindow();
    if (window == nullptr) return false;
    g_window = window;
    g_swapchain = nullptr;
    InitializeImGuiCommon();
    if (!ImGui_ImplOpenGL3_Init(nullptr)) {
        SLB_LOG_WARN("overlay: ImGui OpenGL3 initialization failed");
        return false;
    }
    g_imgui_initialized = true;
    g_renderer = RendererKind::OpenGL;
    SLB_LOG_INFO("overlay: OpenGL ImGui initialized");
    return true;
}

bool EnsureImGuiForSurface(const OverlaySurface& surface) {
    if (surface.swapchain != nullptr) return EnsureImGui(surface.swapchain);
    return EnsureOpenGL(surface.hdc);
}

bool EnsureImGui(IDXGISwapChain* swapchain) {
    std::lock_guard<std::mutex> lock(g_render_mutex);
    if (g_imgui_initialized) {
        if (g_renderer == RendererKind::D3D12) {
            return EnsureD3D12Targets(swapchain);
        }
        if (g_device == nullptr || g_context == nullptr) return false;
        return EnsureRenderTarget(swapchain);
    }
    if (swapchain == nullptr) return false;

    ID3D11Device* device = nullptr;
    if (FAILED(swapchain->GetDevice(IID_PPV_ARGS(&device))) || device == nullptr) {
        if (InitializeD3D12(swapchain)) return true;
        if (!g_unsupported_logged.exchange(true)) {
            SLB_LOG_INFO("overlay: swap chain is not D3D11 or D3D12; keeping external UI");
        }
        return false;
    }
    ID3D11DeviceContext* context = nullptr;
    device->GetImmediateContext(&context);
    if (context == nullptr) {
        device->Release();
        return false;
    }
    DXGI_SWAP_CHAIN_DESC description{};
    if (FAILED(swapchain->GetDesc(&description)) || description.OutputWindow == nullptr) {
        context->Release();
        device->Release();
        return false;
    }
    g_device = device;
    g_context = context;
    g_swapchain = swapchain;
    g_window = description.OutputWindow;
    if (!EnsureRenderTarget(swapchain)) {
        context->Release();
        device->Release();
        g_device = nullptr;
        g_context = nullptr;
        g_swapchain = nullptr;
        return false;
    }

    InitializeImGuiCommon();
    ImGui_ImplDX11_Init(g_device, g_context);
    g_imgui_initialized = true;
    g_renderer = RendererKind::D3D11;
    SLB_LOG_INFO("overlay: D3D11 ImGui initialized");
    return true;
}

void RenderOverlayFrame(const OverlaySurface& surface) {
    bool prompt_active = false;
    bool toast_active = false;
    bool toast_close = g_toast_close_requested.exchange(false);
    {
        std::lock_guard<std::mutex> lock(g_state_mutex);
        prompt_active = g_prompt_pending && !g_prompt_done;
        toast_active = g_toast_pending;
        if (toast_close && toast_active) {
            g_toast_pending = false;
            toast_active = false;
        }
        if (!prompt_active && !toast_active) {
            g_prompt_active.store(false);
            g_toast_active.store(false);
            toast_active = false;
        }
    }

    if (!prompt_active && !toast_active) {
        if (g_cursor_activated) {
            g_cursor_activated = false;
            ShowCursor(FALSE);
        }
        return;
    }

    g_prompt_active.store(prompt_active);
    g_toast_active.store(toast_active);
    if (!g_cursor_activated) {
        g_cursor_activated = true;
        ShowCursor(TRUE);
        ClipCursor(nullptr);
    }

    bool submitted = false;
    PromptResult submitted_result{};
    bool toast_closed = false;
    if (EnsureImGuiForSurface(surface)) {
        {
            std::lock_guard<std::mutex> lock(g_state_mutex);
            if (prompt_active && (!g_ui_state_initialized || g_ui_generation != g_request_generation)) {
                InitializeUiState(g_request);
                g_ui_focus_first = true;
            }
        }
        ImGui_ImplWin32_NewFrame();
        if (g_renderer == RendererKind::D3D12) {
            ImGui_ImplDX12_NewFrame();
        } else if (g_renderer == RendererKind::OpenGL) {
            ImGui_ImplOpenGL3_NewFrame();
        } else {
            ImGui_ImplDX11_NewFrame();
        }
        ImGui::NewFrame();
        if (prompt_active) DrawPrompt(submitted_result, submitted);
        if (toast_active) DrawToast(toast_closed);
        ImGui::Render();
        if (g_renderer == RendererKind::D3D12) {
            RenderD3D12(surface.swapchain);
        } else if (g_renderer == RendererKind::OpenGL) {
            ImGui_ImplOpenGL3_RenderDrawData(ImGui::GetDrawData());
        } else {
            g_context->OMSetRenderTargets(1, &g_render_target, nullptr);
            ImGui_ImplDX11_RenderDrawData(ImGui::GetDrawData());
        }
        g_overlay_ready.store(true);
    }

    if (submitted) {
        std::lock_guard<std::mutex> lock(g_state_mutex);
        if (g_prompt_pending && g_request_generation == g_ui_generation) {
            g_result = submitted_result;
            g_prompt_done = true;
            g_prompt_pending = false;
        }
        g_prompt_active.store(false);
        g_state_cv.notify_all();
    }
    if (toast_closed || toast_close) {
        std::lock_guard<std::mutex> lock(g_state_mutex);
        g_toast_pending = false;
        g_toast_active.store(false);
    }
    if (!prompt_active) g_prompt_active.store(false);
    if (!toast_active || toast_closed) g_toast_active.store(false);
}

HRESULT WINAPI HookPresent(IDXGISwapChain* swapchain, UINT sync_interval, UINT flags) {
    if (g_enabled.load()) RenderOverlayFrame(OverlaySurface{swapchain, nullptr});
    return g_present_original != nullptr ? g_present_original(swapchain, sync_interval, flags) : E_FAIL;
}

HRESULT WINAPI HookPresent1(IDXGISwapChain1* swapchain, UINT sync_interval, UINT flags,
                            const DXGI_PRESENT_PARAMETERS* parameters) {
    if (g_enabled.load()) {
        RenderOverlayFrame(OverlaySurface{reinterpret_cast<IDXGISwapChain*>(swapchain), nullptr});
    }
    return g_present1_original != nullptr
        ? g_present1_original(swapchain, sync_interval, flags, parameters)
        : E_FAIL;
}

HRESULT WINAPI HookResizeBuffers(IDXGISwapChain* swapchain, UINT buffer_count, UINT width, UINT height,
                                  DXGI_FORMAT format, UINT flags) {
    if (g_renderer == RendererKind::D3D12) {
        ReleaseD3D12Targets();
        if (g_imgui_initialized) ImGui_ImplDX12_InvalidateDeviceObjects();
    } else {
        ReleaseRenderTarget();
        if (g_imgui_initialized) ImGui_ImplDX11_InvalidateDeviceObjects();
    }
    return g_resize_buffers_original != nullptr
        ? g_resize_buffers_original(swapchain, buffer_count, width, height, format, flags)
        : E_FAIL;
}

BOOL WINAPI HookWglSwapBuffers(HDC hdc) {
    if (g_enabled.load()) RenderOverlayFrame(OverlaySurface{nullptr, hdc});
    return g_wgl_swap_original != nullptr ? g_wgl_swap_original(hdc) : FALSE;
}

}  // namespace

bool Initialize() {
    if (g_enabled.load()) return true;
    HINSTANCE instance = GetModuleHandleW(nullptr);
    const wchar_t* class_name = L"SteamLanBridgeOverlayDummy";
    WNDCLASSEXW window_class{};
    window_class.cbSize = sizeof(window_class);
    window_class.lpfnWndProc = DefWindowProcW;
    window_class.hInstance = instance;
    window_class.lpszClassName = class_name;
    RegisterClassExW(&window_class);
    HWND dummy_window = CreateWindowExW(0, class_name, L"", WS_OVERLAPPEDWINDOW, 0, 0, 64, 64,
                                        nullptr, nullptr, instance, nullptr);
    if (dummy_window == nullptr) return false;

    DXGI_SWAP_CHAIN_DESC description{};
    description.BufferCount = 1;
    description.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    description.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    description.OutputWindow = dummy_window;
    description.SampleDesc.Count = 1;
    description.Windowed = TRUE;
    description.SwapEffect = DXGI_SWAP_EFFECT_DISCARD;

    IDXGISwapChain* dummy_swapchain = nullptr;
    ID3D11Device* dummy_device = nullptr;
    ID3D11DeviceContext* dummy_context = nullptr;
    D3D_FEATURE_LEVEL feature_level{};
    HRESULT result = D3D11CreateDeviceAndSwapChain(
        nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, nullptr, 0, D3D11_SDK_VERSION, &description,
        &dummy_swapchain, &dummy_device, &feature_level, &dummy_context);
    if (FAILED(result)) {
        result = D3D11CreateDeviceAndSwapChain(
            nullptr, D3D_DRIVER_TYPE_WARP, nullptr, 0, nullptr, 0, D3D11_SDK_VERSION, &description,
            &dummy_swapchain, &dummy_device, &feature_level, &dummy_context);
    }
    if (FAILED(result) || dummy_swapchain == nullptr) {
        DestroyWindow(dummy_window);
        return false;
    }

    void** vtable = *reinterpret_cast<void***>(dummy_swapchain);
    void* present = vtable[8];
    void* resize_buffers = vtable[13];
    IDXGISwapChain1* dummy_swapchain1 = nullptr;
    void* present1 = nullptr;
    if (SUCCEEDED(dummy_swapchain->QueryInterface(IID_PPV_ARGS(&dummy_swapchain1))) && dummy_swapchain1 != nullptr) {
        void** vtable1 = *reinterpret_cast<void***>(dummy_swapchain1);
        present1 = vtable1[22];
    }
    const MH_STATUS init_status = MH_Initialize();
    if (init_status != MH_OK && init_status != MH_ERROR_ALREADY_INITIALIZED) {
        SLB_LOG_WARN("overlay: MinHook initialize failed: %s", MH_StatusToString(init_status));
        dummy_context->Release();
        dummy_device->Release();
        dummy_swapchain->Release();
        DestroyWindow(dummy_window);
        return false;
    }
    LPVOID original_present = nullptr;
    LPVOID original_resize = nullptr;
    LPVOID original_present1 = nullptr;
    const MH_STATUS present_status = MH_CreateHook(present, reinterpret_cast<LPVOID>(&HookPresent), &original_present);
    const MH_STATUS resize_status = MH_CreateHook(resize_buffers, reinterpret_cast<LPVOID>(&HookResizeBuffers), &original_resize);
    if (present_status == MH_OK) {
        g_present_original = reinterpret_cast<FnPresent>(original_present);
        MH_EnableHook(present);
    } else {
        SLB_LOG_WARN("overlay: could not hook Present: %s", MH_StatusToString(present_status));
    }
    if (resize_status == MH_OK) {
        g_resize_buffers_original = reinterpret_cast<FnResizeBuffers>(original_resize);
        MH_EnableHook(resize_buffers);
    }
    if (present1 != nullptr) {
        const MH_STATUS present1_status = MH_CreateHook(present1, reinterpret_cast<LPVOID>(&HookPresent1),
                                                         &original_present1);
        if (present1_status == MH_OK) {
            g_present1_original = reinterpret_cast<FnPresent1>(original_present1);
            MH_EnableHook(present1);
        } else {
            SLB_LOG_WARN("overlay: could not hook Present1: %s", MH_StatusToString(present1_status));
        }
    }
    if (dummy_swapchain1 != nullptr) dummy_swapchain1->Release();
    dummy_context->Release();
    dummy_device->Release();
    dummy_swapchain->Release();
    DestroyWindow(dummy_window);
    if (present_status != MH_OK) return false;
    g_enabled.store(true);
    SLB_LOG_INFO("overlay: D3D11/D3D12 Present hooks installed");
    return true;
}

bool Enabled() {
    return g_enabled.load();
}

PromptStatus ShowPrompt(const PromptRequest& request, PromptResult& result, const std::atomic<bool>& stop) {
    if (!g_enabled.load()) return PromptStatus::Unavailable;
    {
        std::lock_guard<std::mutex> lock(g_state_mutex);
        if (g_prompt_pending) return PromptStatus::Unavailable;
        g_request = request;
        g_prompt_pending = true;
        g_prompt_done = false;
        g_ui_state_initialized = false;
        ++g_request_generation;
        g_prompt_active.store(true);
        g_state_cv.notify_all();
    }

    const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(4);
    std::unique_lock<std::mutex> lock(g_state_mutex);
    while (!g_prompt_done && !g_overlay_ready.load()) {
        if (stop.load() || !g_enabled.load()) {
            g_prompt_pending = false;
            g_prompt_active.store(false);
            return PromptStatus::Unavailable;
        }
        if (g_state_cv.wait_until(lock, deadline) == std::cv_status::timeout && !g_overlay_ready.load()) {
            g_prompt_pending = false;
            g_prompt_active.store(false);
            return PromptStatus::Unavailable;
        }
    }
    while (!g_prompt_done) {
        if (stop.load() || !g_enabled.load()) {
            g_prompt_pending = false;
            g_prompt_active.store(false);
            return PromptStatus::Cancelled;
        }
        g_state_cv.wait_for(lock, std::chrono::milliseconds(100));
    }
    result = g_result;
    g_prompt_done = false;
    g_prompt_pending = false;
    g_prompt_active.store(false);
    return result.accepted ? PromptStatus::Accepted : PromptStatus::Cancelled;
}

void ShowLoadedToast(const std::string& version) {
    if (!g_enabled.load()) return;
    {
        std::lock_guard<std::mutex> lock(g_state_mutex);
        g_toast_version = version;
        g_toast_pending = true;
        g_toast_close_requested.store(false);
        g_toast_active.store(true);
    }
}

void PollBackends() {
    if (!g_enabled.load()) return;
    if (g_opengl_hook_attempted.load()) return;
    HMODULE opengl_module = GetModuleHandleW(L"opengl32.dll");
    if (opengl_module == nullptr) return;
    if (g_opengl_hook_attempted.exchange(true)) return;

    FARPROC proc = GetProcAddress(opengl_module, "wglSwapBuffers");
    if (proc == nullptr) {
        SLB_LOG_WARN("overlay: opengl32.dll has no wglSwapBuffers export");
        return;
    }
    const MH_STATUS init_status = MH_Initialize();
    if (init_status != MH_OK && init_status != MH_ERROR_ALREADY_INITIALIZED) {
        SLB_LOG_WARN("overlay: MinHook initialize failed for OpenGL: %s", MH_StatusToString(init_status));
        return;
    }
    LPVOID original = nullptr;
    const MH_STATUS status = MH_CreateHook(reinterpret_cast<LPVOID>(proc),
                                           reinterpret_cast<LPVOID>(&HookWglSwapBuffers), &original);
    if (status != MH_OK) {
        SLB_LOG_WARN("overlay: could not hook wglSwapBuffers: %s", MH_StatusToString(status));
        return;
    }
    g_wgl_swap_original = reinterpret_cast<FnWglSwapBuffers>(original);
    const MH_STATUS enable_status = MH_EnableHook(reinterpret_cast<LPVOID>(proc));
    SLB_LOG_INFO("overlay: OpenGL wglSwapBuffers hook installed (%s)", MH_StatusToString(enable_status));
}

}  // namespace slb::overlay
