#include "overlay_ui.h"

#include "config.h"
#include "dpi.h"
#include "log.h"
#include "ui_text.h"
#include "prompt_cursor.h"
#include "network_quality.h"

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
#include <imgui_impl_vulkan.h>
#include <imgui_impl_win32.h>
#include <vulkan/vulkan.h>

#include <algorithm>
#include <chrono>
#include <cmath>
#include <condition_variable>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <mutex>
#include <string>
#include <thread>
#include <unordered_map>
#include <vector>

extern IMGUI_IMPL_API LRESULT ImGui_ImplWin32_WndProcHandler(HWND hWnd, UINT msg, WPARAM wParam, LPARAM lParam);

namespace slb::overlay {
namespace {

std::atomic<bool> g_enabled{false};
std::atomic<bool> g_overlay_ready{false};
std::atomic<unsigned> g_warnings{0};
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
ui::Language g_overlay_language = ui::Language::English;
float g_dpi_scale = 1.0f;
bool g_ui_state_initialized = false;
uint64_t g_ui_generation = 0;
bool g_ui_host_role = false;
bool g_ui_focus_first = false;
char g_ui_join_host[512]{};
char g_ui_join_port[16]{};
char g_ui_host_port[16]{};
std::string g_ui_error;
ui::PromptCursor g_cursor;
std::string g_ui_info;
std::string g_port_notice;
std::chrono::steady_clock::time_point g_port_deadline;
std::atomic<bool> g_unsupported_logged{false};

enum class RendererKind {
    None,
    D3D11,
    D3D12,
    OpenGL,
    Vulkan,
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

std::atomic<bool> g_vulkan_hook_attempted{false};
HMODULE g_vulkan_module = nullptr;
bool g_vulkan_backend_initialized = false;
VkInstance g_vulkan_instance = VK_NULL_HANDLE;
VkPhysicalDevice g_vulkan_physical_device = VK_NULL_HANDLE;
VkDevice g_vulkan_device = VK_NULL_HANDLE;
uint32_t g_vulkan_queue_family = UINT32_MAX;
uint32_t g_vulkan_fallback_queue_family = UINT32_MAX;
std::mutex g_vulkan_queue_mutex;
std::unordered_map<uintptr_t, uint32_t> g_vulkan_queue_families;
VkFormat g_vulkan_format = VK_FORMAT_UNDEFINED;
VkExtent2D g_vulkan_extent{};
VkSwapchainKHR g_vulkan_captured_swapchain = VK_NULL_HANDLE;
VkSwapchainKHR g_vulkan_ready_swapchain = VK_NULL_HANDLE;
VkRenderPass g_vulkan_render_pass = VK_NULL_HANDLE;
std::vector<VkImage> g_vulkan_images;
std::vector<VkImageView> g_vulkan_image_views;
std::vector<VkFramebuffer> g_vulkan_framebuffers;
VkCommandPool g_vulkan_command_pool = VK_NULL_HANDLE;
VkCommandBuffer g_vulkan_command_buffer = VK_NULL_HANDLE;
VkFence g_vulkan_fence = VK_NULL_HANDLE;

PFN_vkCreateInstance g_vk_create_instance_original = nullptr;
PFN_vkCreateDevice g_vk_create_device_original = nullptr;
PFN_vkGetInstanceProcAddr g_vk_get_instance_proc_addr_original = nullptr;
PFN_vkGetDeviceProcAddr g_vk_get_device_proc_addr_original = nullptr;
PFN_vkCreateSwapchainKHR g_vk_create_swapchain_original = nullptr;
PFN_vkQueuePresentKHR g_vk_queue_present_original = nullptr;
PFN_vkGetDeviceQueue g_vk_get_device_queue_original = nullptr;
PFN_vkGetDeviceQueue2 g_vk_get_device_queue2_original = nullptr;

struct VulkanApi {
    PFN_vkGetPhysicalDeviceQueueFamilyProperties get_queue_family_properties = nullptr;
    PFN_vkGetSwapchainImagesKHR get_swapchain_images = nullptr;
    PFN_vkCreateImageView create_image_view = nullptr;
    PFN_vkDestroyImageView destroy_image_view = nullptr;
    PFN_vkCreateRenderPass create_render_pass = nullptr;
    PFN_vkDestroyRenderPass destroy_render_pass = nullptr;
    PFN_vkCreateFramebuffer create_framebuffer = nullptr;
    PFN_vkDestroyFramebuffer destroy_framebuffer = nullptr;
    PFN_vkCreateCommandPool create_command_pool = nullptr;
    PFN_vkDestroyCommandPool destroy_command_pool = nullptr;
    PFN_vkAllocateCommandBuffers allocate_command_buffers = nullptr;
    PFN_vkResetCommandBuffer reset_command_buffer = nullptr;
    PFN_vkBeginCommandBuffer begin_command_buffer = nullptr;
    PFN_vkEndCommandBuffer end_command_buffer = nullptr;
    PFN_vkCmdBeginRenderPass cmd_begin_render_pass = nullptr;
    PFN_vkCmdEndRenderPass cmd_end_render_pass = nullptr;
    PFN_vkCmdSetViewport cmd_set_viewport = nullptr;
    PFN_vkCmdSetScissor cmd_set_scissor = nullptr;
    PFN_vkQueueSubmit queue_submit = nullptr;
    PFN_vkCreateFence create_fence = nullptr;
    PFN_vkDestroyFence destroy_fence = nullptr;
    PFN_vkWaitForFences wait_for_fences = nullptr;
    PFN_vkResetFences reset_fences = nullptr;
    PFN_vkDeviceWaitIdle device_wait_idle = nullptr;
};
VulkanApi g_vulkan_api;

VKAPI_ATTR VkResult VKAPI_CALL HookVkCreateInstance(const VkInstanceCreateInfo*, const VkAllocationCallbacks*,
                                                    VkInstance*);
VKAPI_ATTR VkResult VKAPI_CALL HookVkCreateDevice(VkPhysicalDevice, const VkDeviceCreateInfo*,
                                                   const VkAllocationCallbacks*, VkDevice*);
VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL HookVkGetInstanceProcAddr(VkInstance, const char*);
VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL HookVkGetDeviceProcAddr(VkDevice, const char*);
VKAPI_ATTR VkResult VKAPI_CALL HookVkCreateSwapchainKHR(VkDevice, const VkSwapchainCreateInfoKHR*,
                                                         const VkAllocationCallbacks*, VkSwapchainKHR*);
VKAPI_ATTR VkResult VKAPI_CALL HookVkQueuePresentKHR(VkQueue, const VkPresentInfoKHR*);
VKAPI_ATTR void VKAPI_CALL HookVkGetDeviceQueue(VkDevice, uint32_t, uint32_t, VkQueue*);
VKAPI_ATTR void VKAPI_CALL HookVkGetDeviceQueue2(VkDevice, const VkDeviceQueueInfo2*, VkQueue*);

const char* T(const ui::Translation& text) {
    return text.Get(g_overlay_language);
}

float Dip(float value) {
    return value * g_dpi_scale;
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
        if (prompt_active && (message == WM_MOUSEMOVE || message == WM_INPUT)) {
            g_cursor.Input(message, l_param);
            if (message == WM_INPUT) return DefWindowProcW(window, message, w_param, l_param);
            const POINT pos = g_cursor.Position();
            l_param = MAKELPARAM(pos.x, pos.y);
        }
        if (prompt_active && message == WM_SETCURSOR && LOWORD(l_param) == HTCLIENT) {
            SetCursor(nullptr);
            return TRUE;
        }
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
    g_ui_info = request.info;
    g_ui_state_initialized = true;
    g_ui_host_role = request.kind == PromptKind::Host;
    g_ui_error.clear();
    CopyText(g_ui_join_host, sizeof(g_ui_join_host), request.join_host);
    const std::string join_port = request.join_port != 0 ? std::to_string(request.join_port) : std::string();
    CopyText(g_ui_join_port, sizeof(g_ui_join_port), join_port);
    const std::string host_port = request.host_port != 0 ? std::to_string(request.host_port) : "30001";
    CopyText(g_ui_host_port, sizeof(g_ui_host_port), host_port);
}

int EditEndpoint(ImGuiInputTextCallbackData* data) {
    const bool pasted = ImGui::GetIO().KeyCtrl || ImGui::GetIO().KeyShift ||
        data->BufTextLen > static_cast<int>(std::strlen(g_ui_join_host)) + 1;
    if (!pasted) return 0;
    std::string name;
    uint16_t port = 0;
    if (ui::SplitEndpoint(data->Buf, name, port)) {
        data->DeleteChars(0, data->BufTextLen);
        data->InsertChars(0, name.c_str());
        CopyText(g_ui_join_port, sizeof(g_ui_join_port), std::to_string(port));
        g_ui_error.clear();
    }
    return 0;
}

void DrawPrompt(PromptResult& result, bool& submitted) {
    ImGuiViewport* viewport = ImGui::GetMainViewport();
    const ImVec2 center(viewport->WorkPos.x + viewport->WorkSize.x * 0.5f,
                        viewport->WorkPos.y + viewport->WorkSize.y * 0.5f);
    const float width = std::clamp(viewport->WorkSize.x - Dip(24.0f), 1.0f, Dip(464.0f));
    const float max_height = std::max(1.0f, viewport->WorkSize.y - Dip(24.0f));
    ImGui::SetNextWindowSizeConstraints(ImVec2(width, 0.0f), ImVec2(width, max_height));
    ImGui::SetNextWindowPos(center, ImGuiCond_Always, ImVec2(0.5f, 0.5f));
    if (g_ui_focus_first) ImGui::SetNextWindowFocus();
    ImGui::SetNextWindowBgAlpha(0.97f);
    const ImGuiWindowFlags flags = ImGuiWindowFlags_NoCollapse | ImGuiWindowFlags_AlwaysAutoResize |
                                   ImGuiWindowFlags_NoSavedSettings | ImGuiWindowFlags_NoMove;
    bool open = true;
    const std::string title = std::string(T(ui::Settings)) + "###slb_prompt";
    if (!ImGui::Begin(title.c_str(), &open, flags)) {
        ImGui::End();
        if (!open) {
            result = PromptResult{};
            submitted = true;
        }
        return;
    }

    if (!g_ui_info.empty()) ImGui::TextWrapped("%s", g_ui_info.c_str());
    ImGui::TextWrapped("%s", T(ui::Persistence));
    ImGui::Spacing();

    const char* roles[] = {T(ui::Host), T(ui::Join)};
    int role_index = g_ui_host_role ? 0 : 1;
    ImGui::TextUnformatted(T(ui::RoleLabel));
    ImGui::SetNextItemWidth(-1.0f);
    if (ImGui::Combo("##slb_role", &role_index, roles, 2)) {
        g_ui_host_role = role_index == 0;
        g_ui_error.clear();
    }

    ImGui::TextWrapped("%s", T(g_ui_host_role ? ui::HostPort : ui::Address));
    if (g_ui_focus_first) ImGui::SetKeyboardFocusHere();
    g_ui_focus_first = false;
    ImGui::SetNextItemWidth(-1.0f);
    if (g_ui_host_role) {
        ImGui::InputText("##slb_host_port", g_ui_host_port, sizeof(g_ui_host_port),
                         ImGuiInputTextFlags_CharsDecimal | ImGuiInputTextFlags_AutoSelectAll);
        ImGui::TextWrapped("%s", T(ui::HostHint));
    } else {
        ImGui::InputText("##slb_join_host", g_ui_join_host, sizeof(g_ui_join_host),
                         ImGuiInputTextFlags_AutoSelectAll | ImGuiInputTextFlags_CallbackEdit, EditEndpoint);
        ImGui::TextWrapped("%s", T(ui::Paste));
        ImGui::TextUnformatted(T(ui::Port));
        ImGui::SetNextItemWidth(-1.0f);
        ImGui::InputText("##slb_join_port", g_ui_join_port, sizeof(g_ui_join_port),
                         ImGuiInputTextFlags_CharsDecimal | ImGuiInputTextFlags_AutoSelectAll);
        ImGui::TextWrapped("%s", T(ui::JoinHint));
    }

    if (!g_ui_error.empty()) {
        ImGui::PushStyleColor(ImGuiCol_Text, ImVec4(1.0f, 0.45f, 0.40f, 1.0f));
        ImGui::TextWrapped("%s", g_ui_error.c_str());
        ImGui::PopStyleColor();
    }
    ImGui::Spacing();

    const float available = ImGui::GetContentRegionAvail().x;
    const bool stack = available < Dip(190.0f);
    const float button_width = stack ? available : (available - ImGui::GetStyle().ItemSpacing.x) * 0.5f;
    const ImVec2 button_size(button_width, std::max(ImGui::GetFrameHeight(), Dip(34.0f)));
    bool submit = ImGui::Button(T(ui::Ok), button_size);
    if (!stack) ImGui::SameLine();
    bool cancel = ImGui::Button(T(ui::Cancel), button_size);
    if (ImGui::IsKeyPressed(ImGuiKey_Enter, false) || ImGui::IsKeyPressed(ImGuiKey_KeypadEnter, false)) submit = true;
    if (ImGui::IsKeyPressed(ImGuiKey_Escape, false)) cancel = true;

    if (submit) {
        uint16_t port = 0;
        if (g_ui_host_role) {
            if (!ParsePort(g_ui_host_port, port)) {
                g_ui_error = T(ui::InvalidHostPort);
            } else {
                result.accepted = true;
                result.host_role = true;
                result.port = port;
                submitted = true;
            }
        } else {
            std::string host(ui::TrimEndpoint(g_ui_join_host));
            std::string split_host;
            if (ui::SplitEndpoint(host, split_host, port)) {
                host = split_host;
                CopyText(g_ui_join_port, sizeof(g_ui_join_port), std::to_string(port));
            }
            if (host.find(':') != std::string::npos) {
                g_ui_error = T(ui::InvalidPort);
            } else if (host.empty()) {
                g_ui_error = T(ui::InvalidAddress);
            } else if (!ParsePort(g_ui_join_port, port)) {
                g_ui_error = T(ui::InvalidPort);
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

void DrawToast(bool& closed, const std::string& notice) {
    ImGuiViewport* viewport = ImGui::GetMainViewport();
    const float margin = Dip(12.0f);
    const float width = std::clamp(viewport->WorkSize.x - margin * 2, 1.0f, Dip(396.0f));
    ImGui::SetNextWindowSizeConstraints(ImVec2(width, 0.0f), ImVec2(width, std::max(1.0f, viewport->WorkSize.y - margin * 2)));
    ImGui::SetNextWindowPos(ImVec2(viewport->WorkPos.x + viewport->WorkSize.x - margin,
                                   viewport->WorkPos.y + margin),
                            ImGuiCond_Always, ImVec2(1.0f, 0.0f));
    ImGui::SetNextWindowBgAlpha(0.94f);
    const ImGuiWindowFlags flags = ImGuiWindowFlags_NoDecoration | ImGuiWindowFlags_AlwaysAutoResize |
                                   ImGuiWindowFlags_NoSavedSettings | ImGuiWindowFlags_NoNav;
    if (!notice.empty()) {
        if (ImGui::Begin("##slb_port_notice", nullptr, flags | ImGuiWindowFlags_NoInputs | ImGuiWindowFlags_NoFocusOnAppearing))
            ImGui::TextWrapped("%s", notice.c_str());
        ImGui::End();
        return;
    }
    if (ImGui::Begin("##slb_loaded_toast", nullptr, flags)) {
        ImGui::TextWrapped("SteamLanBridge %s %s", g_toast_version.c_str(), T(ui::Loaded));
        if (ImGui::Button(T(ui::Close))) closed = true;
        ImGui::SameLine();
        ImGui::TextWrapped("%s", T(ui::Dismiss));
    }
    ImGui::End();
}

void LoadOverlayFonts(float scale) {
    ImGuiIO& io = ImGui::GetIO();
    io.FontDefault = nullptr;
    io.Fonts->Clear();
    g_overlay_language = ui::language.load();

    wchar_t windows_directory[MAX_PATH]{};
    if (g_overlay_language != ui::Language::English && GetWindowsDirectoryW(windows_directory, MAX_PATH) != 0) {
        const std::wstring fonts = std::wstring(windows_directory) + L"\\Fonts\\";
        const bool traditional = g_overlay_language == ui::Language::Traditional;
        std::wstring font_path = fonts + (traditional ? L"msjh.ttc" : L"msyh.ttc");
        if (GetFileAttributesW(font_path.c_str()) == INVALID_FILE_ATTRIBUTES)
            font_path = fonts + (traditional ? L"msyh.ttc" : L"msjh.ttc");
        if (GetFileAttributesW(font_path.c_str()) != INVALID_FILE_ATTRIBUTES) {
            // ImGui retains the range pointer until the atlas is built. Include every
            // localized label instead of relying on the simplified Chinese preset.
            static ImVector<ImWchar> ranges;
            ImFontGlyphRangesBuilder builder;
            builder.AddRanges(io.Fonts->GetGlyphRangesDefault());
            for (const auto& label : {ui::Settings, ui::Persistence, ui::RoleLabel, ui::Host, ui::Join,
                                      ui::HostPort, ui::Address, ui::Port, ui::HostHint, ui::JoinHint,
                                      ui::Ok, ui::Cancel, ui::InvalidHostPort, ui::InvalidAddress,
                                      ui::InvalidPort, ui::Loaded, ui::Close, ui::Dismiss, ui::Paste,
                                      ui::Listening, ui::Reopen, ui::PortFailed})
                builder.AddText(T(label));
            ranges.clear();
            builder.BuildRanges(&ranges);
            ImFontConfig font_config{};
            font_config.OversampleH = 2;
            font_config.OversampleV = 2;
            io.FontDefault = io.Fonts->AddFontFromFileTTF(WideToUtf8(font_path).c_str(), 18.0f * scale,
                                                         &font_config, ranges.Data);
        }
    }
    if (io.Fonts->Fonts.empty()) {
        g_overlay_language = ui::Language::English;
        ImFontConfig font_config{};
        font_config.SizePixels = 13.0f * scale;
        io.Fonts->AddFontDefault(&font_config);
    }
}

void UpdateDpiScaling() {
    float scale = ImGui_ImplWin32_GetDpiScaleForHwnd(g_window);
    if (!std::isfinite(scale) || scale <= 0.0f || std::fabs(scale - g_dpi_scale) < 0.01f) return;

    ImGui::GetStyle().ScaleAllSizes(scale / g_dpi_scale);
    switch (g_renderer) {
        case RendererKind::D3D11:
            ImGui_ImplDX11_InvalidateDeviceObjects();
            break;
        case RendererKind::D3D12:
            ImGui_ImplDX12_InvalidateDeviceObjects();
            break;
        case RendererKind::OpenGL:
            ImGui_ImplOpenGL3_DestroyFontsTexture();
            break;
        case RendererKind::Vulkan:
            ImGui_ImplVulkan_DestroyFontsTexture();
            break;
        default:
            break;
    }

    LoadOverlayFonts(scale);
    ImGui::GetIO().Fonts->Build();
    bool recreated = true;
    switch (g_renderer) {
        case RendererKind::D3D11:
            recreated = ImGui_ImplDX11_CreateDeviceObjects();
            break;
        case RendererKind::D3D12:
            recreated = ImGui_ImplDX12_CreateDeviceObjects();
            break;
        case RendererKind::OpenGL:
            recreated = ImGui_ImplOpenGL3_CreateFontsTexture();
            break;
        case RendererKind::Vulkan:
            recreated = ImGui_ImplVulkan_CreateFontsTexture();
            break;
        default:
            break;
    }
    if (!recreated) SLB_LOG_WARN("overlay: DPI font texture recreation failed");
    g_dpi_scale = scale;
    SLB_LOG_INFO("overlay: DPI scale changed to %.2f", scale);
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

    g_dpi_scale = ImGui_ImplWin32_GetDpiScaleForHwnd(g_window);
    if (!std::isfinite(g_dpi_scale) || g_dpi_scale <= 0.0f) g_dpi_scale = 1.0f;
    ImGui::GetStyle().ScaleAllSizes(g_dpi_scale);
    LoadOverlayFonts(g_dpi_scale);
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

PFN_vkVoidFunction LoadVulkanFunction(const char* name, void*) {
    if (g_vulkan_module == nullptr || name == nullptr) return nullptr;
    return reinterpret_cast<PFN_vkVoidFunction>(GetProcAddress(g_vulkan_module, name));
}

bool LoadVulkanApi() {
    if (g_vulkan_module == nullptr) return false;
    const auto load = [&](const char* name) -> PFN_vkVoidFunction {
        return reinterpret_cast<PFN_vkVoidFunction>(GetProcAddress(g_vulkan_module, name));
    };
    g_vulkan_api.get_queue_family_properties = reinterpret_cast<PFN_vkGetPhysicalDeviceQueueFamilyProperties>(
        load("vkGetPhysicalDeviceQueueFamilyProperties"));
    g_vulkan_api.get_swapchain_images = reinterpret_cast<PFN_vkGetSwapchainImagesKHR>(
        load("vkGetSwapchainImagesKHR"));
    g_vulkan_api.create_image_view = reinterpret_cast<PFN_vkCreateImageView>(load("vkCreateImageView"));
    g_vulkan_api.destroy_image_view = reinterpret_cast<PFN_vkDestroyImageView>(load("vkDestroyImageView"));
    g_vulkan_api.create_render_pass = reinterpret_cast<PFN_vkCreateRenderPass>(load("vkCreateRenderPass"));
    g_vulkan_api.destroy_render_pass = reinterpret_cast<PFN_vkDestroyRenderPass>(load("vkDestroyRenderPass"));
    g_vulkan_api.create_framebuffer = reinterpret_cast<PFN_vkCreateFramebuffer>(load("vkCreateFramebuffer"));
    g_vulkan_api.destroy_framebuffer = reinterpret_cast<PFN_vkDestroyFramebuffer>(load("vkDestroyFramebuffer"));
    g_vulkan_api.create_command_pool = reinterpret_cast<PFN_vkCreateCommandPool>(load("vkCreateCommandPool"));
    g_vulkan_api.destroy_command_pool = reinterpret_cast<PFN_vkDestroyCommandPool>(load("vkDestroyCommandPool"));
    g_vulkan_api.allocate_command_buffers = reinterpret_cast<PFN_vkAllocateCommandBuffers>(
        load("vkAllocateCommandBuffers"));
    g_vulkan_api.reset_command_buffer = reinterpret_cast<PFN_vkResetCommandBuffer>(load("vkResetCommandBuffer"));
    g_vulkan_api.begin_command_buffer = reinterpret_cast<PFN_vkBeginCommandBuffer>(load("vkBeginCommandBuffer"));
    g_vulkan_api.end_command_buffer = reinterpret_cast<PFN_vkEndCommandBuffer>(load("vkEndCommandBuffer"));
    g_vulkan_api.cmd_begin_render_pass = reinterpret_cast<PFN_vkCmdBeginRenderPass>(load("vkCmdBeginRenderPass"));
    g_vulkan_api.cmd_end_render_pass = reinterpret_cast<PFN_vkCmdEndRenderPass>(load("vkCmdEndRenderPass"));
    g_vulkan_api.cmd_set_viewport = reinterpret_cast<PFN_vkCmdSetViewport>(load("vkCmdSetViewport"));
    g_vulkan_api.cmd_set_scissor = reinterpret_cast<PFN_vkCmdSetScissor>(load("vkCmdSetScissor"));
    g_vulkan_api.queue_submit = reinterpret_cast<PFN_vkQueueSubmit>(load("vkQueueSubmit"));
    g_vulkan_api.create_fence = reinterpret_cast<PFN_vkCreateFence>(load("vkCreateFence"));
    g_vulkan_api.destroy_fence = reinterpret_cast<PFN_vkDestroyFence>(load("vkDestroyFence"));
    g_vulkan_api.wait_for_fences = reinterpret_cast<PFN_vkWaitForFences>(load("vkWaitForFences"));
    g_vulkan_api.reset_fences = reinterpret_cast<PFN_vkResetFences>(load("vkResetFences"));
    g_vulkan_api.device_wait_idle = reinterpret_cast<PFN_vkDeviceWaitIdle>(load("vkDeviceWaitIdle"));
    return g_vulkan_api.get_queue_family_properties != nullptr &&
           g_vulkan_api.get_swapchain_images != nullptr &&
           g_vulkan_api.create_image_view != nullptr && g_vulkan_api.destroy_image_view != nullptr &&
           g_vulkan_api.create_render_pass != nullptr && g_vulkan_api.destroy_render_pass != nullptr &&
           g_vulkan_api.create_framebuffer != nullptr && g_vulkan_api.destroy_framebuffer != nullptr &&
           g_vulkan_api.create_command_pool != nullptr && g_vulkan_api.destroy_command_pool != nullptr &&
           g_vulkan_api.allocate_command_buffers != nullptr && g_vulkan_api.reset_command_buffer != nullptr &&
           g_vulkan_api.begin_command_buffer != nullptr && g_vulkan_api.end_command_buffer != nullptr &&
           g_vulkan_api.cmd_begin_render_pass != nullptr && g_vulkan_api.cmd_end_render_pass != nullptr &&
           g_vulkan_api.cmd_set_viewport != nullptr && g_vulkan_api.cmd_set_scissor != nullptr &&
           g_vulkan_api.queue_submit != nullptr && g_vulkan_api.create_fence != nullptr &&
           g_vulkan_api.destroy_fence != nullptr && g_vulkan_api.wait_for_fences != nullptr &&
           g_vulkan_api.reset_fences != nullptr && g_vulkan_api.device_wait_idle != nullptr;
}

BOOL CALLBACK FindGameWindowProc(HWND window, LPARAM parameter) {
    DWORD process_id = 0;
    GetWindowThreadProcessId(window, &process_id);
    if (process_id == GetCurrentProcessId() && IsWindowVisible(window)) {
        *reinterpret_cast<HWND*>(parameter) = window;
        return FALSE;
    }
    return TRUE;
}

HWND FindGameWindow() {
    HWND window = nullptr;
    EnumWindows(&FindGameWindowProc, reinterpret_cast<LPARAM>(&window));
    return window != nullptr ? window : GetForegroundWindow();
}

void DestroyVulkanSwapchainResources() {
    if (g_vulkan_device == VK_NULL_HANDLE) return;
    if (g_vulkan_backend_initialized) {
        ImGui_ImplVulkan_Shutdown();
        g_vulkan_backend_initialized = false;
    }
    for (VkFramebuffer framebuffer : g_vulkan_framebuffers) {
        if (framebuffer != VK_NULL_HANDLE && g_vulkan_api.destroy_framebuffer != nullptr) {
            g_vulkan_api.destroy_framebuffer(g_vulkan_device, framebuffer, nullptr);
        }
    }
    g_vulkan_framebuffers.clear();
    for (VkImageView view : g_vulkan_image_views) {
        if (view != VK_NULL_HANDLE && g_vulkan_api.destroy_image_view != nullptr) {
            g_vulkan_api.destroy_image_view(g_vulkan_device, view, nullptr);
        }
    }
    g_vulkan_image_views.clear();
    g_vulkan_images.clear();
    if (g_vulkan_render_pass != VK_NULL_HANDLE && g_vulkan_api.destroy_render_pass != nullptr) {
        g_vulkan_api.destroy_render_pass(g_vulkan_device, g_vulkan_render_pass, nullptr);
    }
    g_vulkan_render_pass = VK_NULL_HANDLE;
    g_vulkan_ready_swapchain = VK_NULL_HANDLE;
}

bool EnsureVulkanSwapchain() {
    if (!LoadVulkanApi()) return false;
    if (g_vulkan_device == VK_NULL_HANDLE || g_vulkan_captured_swapchain == VK_NULL_HANDLE ||
        g_vulkan_format == VK_FORMAT_UNDEFINED || g_vulkan_extent.width == 0 || g_vulkan_extent.height == 0) {
        return false;
    }
    if (g_vulkan_ready_swapchain == g_vulkan_captured_swapchain && g_vulkan_render_pass != VK_NULL_HANDLE) {
        return true;
    }
    DestroyVulkanSwapchainResources();

    uint32_t image_count = 0;
    if (g_vulkan_api.get_swapchain_images(g_vulkan_device, g_vulkan_captured_swapchain, &image_count, nullptr) !=
            VK_SUCCESS ||
        image_count == 0) {
        return false;
    }
    g_vulkan_images.resize(image_count);
    if (g_vulkan_api.get_swapchain_images(g_vulkan_device, g_vulkan_captured_swapchain, &image_count,
                                          g_vulkan_images.data()) != VK_SUCCESS) {
        DestroyVulkanSwapchainResources();
        return false;
    }
    image_count = static_cast<uint32_t>(g_vulkan_images.size());

    VkAttachmentDescription attachment{};
    attachment.format = g_vulkan_format;
    attachment.samples = VK_SAMPLE_COUNT_1_BIT;
    attachment.loadOp = VK_ATTACHMENT_LOAD_OP_LOAD;
    attachment.storeOp = VK_ATTACHMENT_STORE_OP_STORE;
    attachment.stencilLoadOp = VK_ATTACHMENT_LOAD_OP_DONT_CARE;
    attachment.stencilStoreOp = VK_ATTACHMENT_STORE_OP_DONT_CARE;
    attachment.initialLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR;
    attachment.finalLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR;
    VkAttachmentReference color_reference{};
    color_reference.attachment = 0;
    color_reference.layout = VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL;
    VkSubpassDescription subpass{};
    subpass.pipelineBindPoint = VK_PIPELINE_BIND_POINT_GRAPHICS;
    subpass.colorAttachmentCount = 1;
    subpass.pColorAttachments = &color_reference;
    VkSubpassDependency dependency{};
    dependency.srcSubpass = VK_SUBPASS_EXTERNAL;
    dependency.dstSubpass = 0;
    dependency.srcStageMask = VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT;
    dependency.dstStageMask = VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT;
    dependency.srcAccessMask = VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT;
    dependency.dstAccessMask = VK_ACCESS_COLOR_ATTACHMENT_READ_BIT | VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT;
    VkRenderPassCreateInfo render_pass_info{};
    render_pass_info.sType = VK_STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO;
    render_pass_info.attachmentCount = 1;
    render_pass_info.pAttachments = &attachment;
    render_pass_info.subpassCount = 1;
    render_pass_info.pSubpasses = &subpass;
    render_pass_info.dependencyCount = 1;
    render_pass_info.pDependencies = &dependency;
    if (g_vulkan_api.create_render_pass(g_vulkan_device, &render_pass_info, nullptr, &g_vulkan_render_pass) !=
        VK_SUCCESS) {
        DestroyVulkanSwapchainResources();
        return false;
    }

    g_vulkan_image_views.resize(image_count, VK_NULL_HANDLE);
    for (uint32_t i = 0; i < image_count; ++i) {
        VkImageViewCreateInfo view_info{};
        view_info.sType = VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO;
        view_info.image = g_vulkan_images[i];
        view_info.viewType = VK_IMAGE_VIEW_TYPE_2D;
        view_info.format = g_vulkan_format;
        view_info.components.r = VK_COMPONENT_SWIZZLE_IDENTITY;
        view_info.components.g = VK_COMPONENT_SWIZZLE_IDENTITY;
        view_info.components.b = VK_COMPONENT_SWIZZLE_IDENTITY;
        view_info.components.a = VK_COMPONENT_SWIZZLE_IDENTITY;
        view_info.subresourceRange.aspectMask = VK_IMAGE_ASPECT_COLOR_BIT;
        view_info.subresourceRange.levelCount = 1;
        view_info.subresourceRange.layerCount = 1;
        if (g_vulkan_api.create_image_view(g_vulkan_device, &view_info, nullptr, &g_vulkan_image_views[i]) !=
            VK_SUCCESS) {
            DestroyVulkanSwapchainResources();
            return false;
        }
    }
    g_vulkan_framebuffers.resize(image_count, VK_NULL_HANDLE);
    for (uint32_t i = 0; i < image_count; ++i) {
        VkFramebufferCreateInfo framebuffer_info{};
        framebuffer_info.sType = VK_STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO;
        framebuffer_info.renderPass = g_vulkan_render_pass;
        framebuffer_info.attachmentCount = 1;
        framebuffer_info.pAttachments = &g_vulkan_image_views[i];
        framebuffer_info.width = g_vulkan_extent.width;
        framebuffer_info.height = g_vulkan_extent.height;
        framebuffer_info.layers = 1;
        if (g_vulkan_api.create_framebuffer(g_vulkan_device, &framebuffer_info, nullptr,
                                            &g_vulkan_framebuffers[i]) != VK_SUCCESS) {
            DestroyVulkanSwapchainResources();
            return false;
        }
    }

    if (g_vulkan_command_pool == VK_NULL_HANDLE) {
        VkCommandPoolCreateInfo pool_info{};
        pool_info.sType = VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO;
        pool_info.queueFamilyIndex = g_vulkan_queue_family;
        pool_info.flags = VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT;
        if (g_vulkan_api.create_command_pool(g_vulkan_device, &pool_info, nullptr, &g_vulkan_command_pool) !=
            VK_SUCCESS) {
            return false;
        }
        VkCommandBufferAllocateInfo buffer_info{};
        buffer_info.sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO;
        buffer_info.commandPool = g_vulkan_command_pool;
        buffer_info.level = VK_COMMAND_BUFFER_LEVEL_PRIMARY;
        buffer_info.commandBufferCount = 1;
        if (g_vulkan_api.allocate_command_buffers(g_vulkan_device, &buffer_info, &g_vulkan_command_buffer) !=
            VK_SUCCESS) {
            return false;
        }
    }
    if (g_vulkan_fence == VK_NULL_HANDLE) {
        VkFenceCreateInfo fence_info{};
        fence_info.sType = VK_STRUCTURE_TYPE_FENCE_CREATE_INFO;
        fence_info.flags = VK_FENCE_CREATE_SIGNALED_BIT;
        if (g_vulkan_api.create_fence(g_vulkan_device, &fence_info, nullptr, &g_vulkan_fence) != VK_SUCCESS) {
            return false;
        }
    }
    g_vulkan_ready_swapchain = g_vulkan_captured_swapchain;
    return true;
}

bool EnsureVulkanBackend(VkQueue queue, VkSwapchainKHR swapchain) {
    if (g_vulkan_device == VK_NULL_HANDLE || queue == VK_NULL_HANDLE ||
        g_vulkan_captured_swapchain == VK_NULL_HANDLE || swapchain != g_vulkan_captured_swapchain) {
        return false;
    }
    {
        std::lock_guard<std::mutex> queue_lock(g_vulkan_queue_mutex);
        const auto found = g_vulkan_queue_families.find(reinterpret_cast<uintptr_t>(queue));
        if (found != g_vulkan_queue_families.end()) g_vulkan_queue_family = found->second;
        else if (g_vulkan_fallback_queue_family != UINT32_MAX) {
            g_vulkan_queue_family = g_vulkan_fallback_queue_family;
        }
    }
    std::lock_guard<std::mutex> lock(g_render_mutex);
    if (g_imgui_initialized && g_renderer != RendererKind::Vulkan) return false;
    if (g_vulkan_queue_family == UINT32_MAX) return false;
    if (!EnsureVulkanSwapchain()) return false;
    if (g_vulkan_images.size() < 2) return false;
    const bool first_initialization = !g_imgui_initialized;
    if (first_initialization) {
        g_window = FindGameWindow();
        if (g_window == nullptr) return false;
        InitializeImGuiCommon();
    }
    if (!g_vulkan_backend_initialized) {
        if (!ImGui_ImplVulkan_LoadFunctions(&LoadVulkanFunction, nullptr)) {
            SLB_LOG_WARN("overlay: ImGui Vulkan function loading failed");
            return false;
        }
        ImGui_ImplVulkan_InitInfo info{};
        info.Instance = g_vulkan_instance;
        info.PhysicalDevice = g_vulkan_physical_device;
        info.Device = g_vulkan_device;
        info.QueueFamily = g_vulkan_queue_family;
        info.Queue = queue;
        info.DescriptorPoolSize = 8;
        info.RenderPass = g_vulkan_render_pass;
        info.MinImageCount = static_cast<uint32_t>(g_vulkan_images.size());
        info.ImageCount = static_cast<uint32_t>(g_vulkan_images.size());
        info.MSAASamples = VK_SAMPLE_COUNT_1_BIT;
        if (!ImGui_ImplVulkan_Init(&info)) {
            SLB_LOG_WARN("overlay: ImGui Vulkan initialization failed");
            return false;
        }
        g_vulkan_backend_initialized = true;
    }
    g_renderer = RendererKind::Vulkan;
    g_imgui_initialized = true;
    if (first_initialization) SLB_LOG_INFO("overlay: Vulkan ImGui initialized");
    return true;
}

bool RenderVulkan(VkQueue queue, const VkPresentInfoKHR* present) {
    if (present == nullptr || present->swapchainCount == 0 || present->pSwapchains == nullptr ||
        present->pImageIndices == nullptr || g_vulkan_backend_initialized == false ||
        g_vulkan_command_buffer == VK_NULL_HANDLE || g_vulkan_fence == VK_NULL_HANDLE ||
        g_vulkan_render_pass == VK_NULL_HANDLE) {
        return false;
    }
    const VkSwapchainKHR swapchain = present->pSwapchains[0];
    if (swapchain != g_vulkan_captured_swapchain) return false;
    const uint32_t image_index = present->pImageIndices[0];
    if (image_index >= g_vulkan_framebuffers.size()) return false;
    if (g_vulkan_api.reset_command_buffer(g_vulkan_command_buffer, 0) != VK_SUCCESS) return false;
    VkCommandBufferBeginInfo begin_info{};
    begin_info.sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO;
    begin_info.flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT;
    if (g_vulkan_api.begin_command_buffer(g_vulkan_command_buffer, &begin_info) != VK_SUCCESS) return false;
    VkRenderPassBeginInfo render_pass_info{};
    render_pass_info.sType = VK_STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO;
    render_pass_info.renderPass = g_vulkan_render_pass;
    render_pass_info.framebuffer = g_vulkan_framebuffers[image_index];
    render_pass_info.renderArea.extent = g_vulkan_extent;
    render_pass_info.clearValueCount = 0;
    g_vulkan_api.cmd_begin_render_pass(g_vulkan_command_buffer, &render_pass_info, VK_SUBPASS_CONTENTS_INLINE);
    VkViewport viewport{};
    viewport.width = static_cast<float>(g_vulkan_extent.width);
    viewport.height = static_cast<float>(g_vulkan_extent.height);
    viewport.maxDepth = 1.0f;
    g_vulkan_api.cmd_set_viewport(g_vulkan_command_buffer, 0, 1, &viewport);
    VkRect2D scissor{};
    scissor.extent = g_vulkan_extent;
    g_vulkan_api.cmd_set_scissor(g_vulkan_command_buffer, 0, 1, &scissor);
    ImGui_ImplVulkan_RenderDrawData(ImGui::GetDrawData(), g_vulkan_command_buffer);
    g_vulkan_api.cmd_end_render_pass(g_vulkan_command_buffer);
    if (g_vulkan_api.end_command_buffer(g_vulkan_command_buffer) != VK_SUCCESS) return false;
    VkSubmitInfo submit_info{};
    submit_info.sType = VK_STRUCTURE_TYPE_SUBMIT_INFO;
    submit_info.commandBufferCount = 1;
    submit_info.pCommandBuffers = &g_vulkan_command_buffer;
    g_vulkan_api.reset_fences(g_vulkan_device, 1, &g_vulkan_fence);
    if (g_vulkan_api.queue_submit(queue, 1, &submit_info, g_vulkan_fence) != VK_SUCCESS) return false;
    return g_vulkan_api.wait_for_fences(g_vulkan_device, 1, &g_vulkan_fence, VK_TRUE, UINT64_MAX) == VK_SUCCESS;
}

struct OverlaySurface {
    IDXGISwapChain* swapchain = nullptr;
    HDC hdc = nullptr;
    VkQueue vk_queue = VK_NULL_HANDLE;
    const VkPresentInfoKHR* vk_present = nullptr;
};

bool EnsureImGui(IDXGISwapChain* swapchain);
bool EnsureVulkanBackend(VkQueue queue, VkSwapchainKHR swapchain);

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
    if (surface.vk_present != nullptr) {
        if (surface.vk_present->swapchainCount == 0 || surface.vk_present->pSwapchains == nullptr) return false;
        return EnsureVulkanBackend(surface.vk_queue, surface.vk_present->pSwapchains[0]);
    }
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
    std::string notice;
    {
        std::lock_guard<std::mutex> lock(g_state_mutex);
        prompt_active = g_prompt_pending && !g_prompt_done;
        toast_active = g_toast_pending;
        if (!prompt_active && std::chrono::steady_clock::now() < g_port_deadline) notice = g_port_notice;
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

    const unsigned warnings = g_warnings.load();
    if (!prompt_active && !toast_active && notice.empty() && !warnings) {
        g_cursor.Update(g_window, false);
        return;
    }
    g_prompt_active.store(prompt_active);
    g_toast_active.store(toast_active);
    bool submitted = false;
    PromptResult submitted_result{};
    bool toast_closed = false;
    if (EnsureImGuiForSurface(surface)) {
        {
            std::lock_guard<std::mutex> lock(g_state_mutex);
            if (prompt_active && !g_prompt_pending) return;
            if (prompt_active && (!g_ui_state_initialized || g_ui_generation != g_request_generation)) {
                InitializeUiState(g_request);
                g_state_cv.notify_all();
                g_ui_focus_first = true;
            }
        }
        UpdateDpiScaling();
        auto& io = ImGui::GetIO();
        io.ConfigFlags |= ImGuiConfigFlags_NoMouseCursorChange;
        io.MouseDrawCursor = g_cursor.Update(g_window, prompt_active);
        ImGui_ImplWin32_NewFrame();
        if (io.MouseDrawCursor) {
            const auto pos = g_cursor.Position();
            io.AddMousePosEvent(static_cast<float>(pos.x), static_cast<float>(pos.y));
        }
        if (g_renderer == RendererKind::D3D12) {
            ImGui_ImplDX12_NewFrame();
        } else if (g_renderer == RendererKind::OpenGL) {
            ImGui_ImplOpenGL3_NewFrame();
        } else if (g_renderer == RendererKind::Vulkan) {
            ImGui_ImplVulkan_NewFrame();
        } else {
            ImGui_ImplDX11_NewFrame();
        }
        ImGui::NewFrame();
        if (prompt_active) DrawPrompt(submitted_result, submitted);
        if (toast_active || !notice.empty()) DrawToast(toast_closed, notice);
        else if (warnings && !prompt_active) {
            const auto* viewport = ImGui::GetMainViewport();
            auto* list = ImGui::GetForegroundDrawList();
            const float left = viewport->WorkPos.x + viewport->WorkSize.x - Dip(16.f + quality::Width(warnings));
            const float top = viewport->WorkPos.y + Dip(16.f);
            quality::DrawWarnings(warnings, [&](int x, int y, int w, uint32_t rgb, int a) {
                list->AddRectFilled({left + Dip(float(x)), top + Dip(float(y))},
                    {left + Dip(float(x+w)), top + Dip(float(y+1))},
                    IM_COL32(rgb >> 16, (rgb >> 8) & 255, rgb & 255, a));
            });
        }
        ImGui::Render();
        if (g_renderer == RendererKind::D3D12) {
            RenderD3D12(surface.swapchain);
        } else if (g_renderer == RendererKind::OpenGL) {
            ImGui_ImplOpenGL3_RenderDrawData(ImGui::GetDrawData());
        } else if (g_renderer == RendererKind::Vulkan) {
            RenderVulkan(surface.vk_queue, surface.vk_present);
        } else {
            g_context->OMSetRenderTargets(1, &g_render_target, nullptr);
            ImGui_ImplDX11_RenderDrawData(ImGui::GetDrawData());
        }
        g_overlay_ready.store(true);
    }

    if (submitted) {
        g_cursor.Update(g_window, false);
        ImGui::GetIO().MouseDrawCursor = false;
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

VKAPI_ATTR VkResult VKAPI_CALL HookVkCreateInstance(const VkInstanceCreateInfo* create_info,
                                                     const VkAllocationCallbacks* allocator, VkInstance* instance) {
    if (g_vk_create_instance_original == nullptr) return VK_ERROR_INITIALIZATION_FAILED;
    const VkResult result = g_vk_create_instance_original(create_info, allocator, instance);
    if (result == VK_SUCCESS && instance != nullptr) g_vulkan_instance = *instance;
    return result;
}

VKAPI_ATTR VkResult VKAPI_CALL HookVkCreateDevice(VkPhysicalDevice physical_device,
                                                   const VkDeviceCreateInfo* create_info,
                                                   const VkAllocationCallbacks* allocator, VkDevice* device) {
    if (g_vk_create_device_original == nullptr) return VK_ERROR_INITIALIZATION_FAILED;
    const VkResult result = g_vk_create_device_original(physical_device, create_info, allocator, device);
    if (result != VK_SUCCESS || device == nullptr) return result;
    g_vulkan_physical_device = physical_device;
    g_vulkan_device = *device;
    g_vulkan_fallback_queue_family = UINT32_MAX;
    if (create_info != nullptr && create_info->pQueueCreateInfos != nullptr &&
        create_info->queueCreateInfoCount > 0) {
        g_vulkan_fallback_queue_family = create_info->pQueueCreateInfos[0].queueFamilyIndex;
        if (g_vulkan_api.get_queue_family_properties != nullptr) {
            uint32_t family_count = 0;
            g_vulkan_api.get_queue_family_properties(physical_device, &family_count, nullptr);
            if (family_count > 0) {
                std::vector<VkQueueFamilyProperties> families(family_count);
                g_vulkan_api.get_queue_family_properties(physical_device, &family_count, families.data());
                for (uint32_t i = 0; i < create_info->queueCreateInfoCount; ++i) {
                    const uint32_t family = create_info->pQueueCreateInfos[i].queueFamilyIndex;
                    if (family < families.size() && (families[family].queueFlags & VK_QUEUE_GRAPHICS_BIT) != 0) {
                        g_vulkan_fallback_queue_family = family;
                        break;
                    }
                }
            }
        }
    }
    g_vulkan_queue_family = g_vulkan_fallback_queue_family;
    return result;
}

VKAPI_ATTR void VKAPI_CALL HookVkGetDeviceQueue(VkDevice device, uint32_t queue_family_index, uint32_t queue_index,
                                                VkQueue* queue) {
    if (g_vk_get_device_queue_original == nullptr) return;
    g_vk_get_device_queue_original(device, queue_family_index, queue_index, queue);
    if (queue != nullptr && *queue != VK_NULL_HANDLE) {
        std::lock_guard<std::mutex> lock(g_vulkan_queue_mutex);
        g_vulkan_queue_families[reinterpret_cast<uintptr_t>(*queue)] = queue_family_index;
    }
}

VKAPI_ATTR void VKAPI_CALL HookVkGetDeviceQueue2(VkDevice device, const VkDeviceQueueInfo2* queue_info,
                                                 VkQueue* queue) {
    if (g_vk_get_device_queue2_original == nullptr) return;
    g_vk_get_device_queue2_original(device, queue_info, queue);
    if (queue_info != nullptr && queue != nullptr && *queue != VK_NULL_HANDLE) {
        std::lock_guard<std::mutex> lock(g_vulkan_queue_mutex);
        g_vulkan_queue_families[reinterpret_cast<uintptr_t>(*queue)] = queue_info->queueFamilyIndex;
    }
}

VKAPI_ATTR VkResult VKAPI_CALL HookVkCreateSwapchainKHR(VkDevice device, const VkSwapchainCreateInfoKHR* create_info,
                                                        const VkAllocationCallbacks* allocator,
                                                        VkSwapchainKHR* swapchain) {
    if (g_vk_create_swapchain_original == nullptr) return VK_ERROR_INITIALIZATION_FAILED;
    const VkResult result = g_vk_create_swapchain_original(device, create_info, allocator, swapchain);
    if (result == VK_SUCCESS && create_info != nullptr && swapchain != nullptr) {
        g_vulkan_format = create_info->imageFormat;
        g_vulkan_extent = create_info->imageExtent;
        g_vulkan_captured_swapchain = *swapchain;
        g_vulkan_ready_swapchain = VK_NULL_HANDLE;
    }
    return result;
}

VKAPI_ATTR VkResult VKAPI_CALL HookVkQueuePresentKHR(VkQueue queue, const VkPresentInfoKHR* present_info) {
    if (g_enabled.load() && present_info != nullptr && present_info->swapchainCount > 0) {
        OverlaySurface surface;
        surface.vk_queue = queue;
        surface.vk_present = present_info;
        RenderOverlayFrame(surface);
    }
    return g_vk_queue_present_original != nullptr
        ? g_vk_queue_present_original(queue, present_info)
        : VK_ERROR_DEVICE_LOST;
}

VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL HookVkGetInstanceProcAddr(VkInstance instance, const char* name) {
    if (name != nullptr) {
        if (std::strcmp(name, "vkCreateInstance") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkCreateInstance);
        if (std::strcmp(name, "vkCreateDevice") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkCreateDevice);
        if (std::strcmp(name, "vkCreateSwapchainKHR") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkCreateSwapchainKHR);
        if (std::strcmp(name, "vkQueuePresentKHR") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkQueuePresentKHR);
        if (std::strcmp(name, "vkGetDeviceQueue") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkGetDeviceQueue);
        if (std::strcmp(name, "vkGetDeviceQueue2") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkGetDeviceQueue2);
        if (std::strcmp(name, "vkGetInstanceProcAddr") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkGetInstanceProcAddr);
        if (std::strcmp(name, "vkGetDeviceProcAddr") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkGetDeviceProcAddr);
    }
    return g_vk_get_instance_proc_addr_original != nullptr
        ? g_vk_get_instance_proc_addr_original(instance, name)
        : nullptr;
}

VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL HookVkGetDeviceProcAddr(VkDevice device, const char* name) {
    if (name != nullptr) {
        if (std::strcmp(name, "vkCreateInstance") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkCreateInstance);
        if (std::strcmp(name, "vkCreateDevice") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkCreateDevice);
        if (std::strcmp(name, "vkCreateSwapchainKHR") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkCreateSwapchainKHR);
        if (std::strcmp(name, "vkQueuePresentKHR") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkQueuePresentKHR);
        if (std::strcmp(name, "vkGetDeviceQueue") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkGetDeviceQueue);
        if (std::strcmp(name, "vkGetDeviceQueue2") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkGetDeviceQueue2);
        if (std::strcmp(name, "vkGetInstanceProcAddr") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkGetInstanceProcAddr);
        if (std::strcmp(name, "vkGetDeviceProcAddr") == 0) return reinterpret_cast<PFN_vkVoidFunction>(&HookVkGetDeviceProcAddr);
    }
    return g_vk_get_device_proc_addr_original != nullptr
        ? g_vk_get_device_proc_addr_original(device, name)
        : nullptr;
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
    PollBackends();
    std::thread([] {
        for (;;) {
            PollBackends();
            std::this_thread::sleep_for(std::chrono::milliseconds(50));
        }
    }).detach();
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
        g_toast_pending = false;
        g_toast_active.store(false);
        g_port_deadline = {};
        g_prompt_pending = true;
        g_prompt_done = false;
        g_ui_state_initialized = false;
        ++g_request_generation;
        g_prompt_active.store(true);
        g_state_cv.notify_all();
    }

    const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(4);
    std::unique_lock<std::mutex> lock(g_state_mutex);
    while (!g_prompt_done && !g_ui_state_initialized) {
        if (stop.load() || !g_enabled.load()) {
            g_prompt_pending = false;
            g_prompt_active.store(false);
            return PromptStatus::Unavailable;
        }
        if (g_state_cv.wait_until(lock, deadline) == std::cv_status::timeout && !g_ui_state_initialized) {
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

bool SetNetworkWarnings(unsigned flags) {
    const bool ready = g_enabled.load() && g_overlay_ready.load();
    g_warnings.store(ready ? flags : 0);
    return ready;
}

bool ShowPortToast(const std::string& text) {
    if (!g_enabled.load() || !g_overlay_ready.load()) return false;
    std::lock_guard lock(g_state_mutex);
    g_toast_pending = false;
    g_toast_active.store(false);
    g_port_notice = text;
    g_port_deadline = std::chrono::steady_clock::now() + std::chrono::milliseconds(4500);
    return true;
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

bool TryInstallVulkanHooks(HMODULE module) {
    g_vulkan_module = module;
    if (!LoadVulkanApi()) {
        SLB_LOG_WARN("overlay: Vulkan API symbols missing");
        return false;
    }
    const MH_STATUS init_status = MH_Initialize();
    if (init_status != MH_OK && init_status != MH_ERROR_ALREADY_INITIALIZED) {
        SLB_LOG_WARN("overlay: MinHook initialize failed for Vulkan: %s", MH_StatusToString(init_status));
        return false;
    }
    int installed = 0;
    const auto hook = [&](const char* name, LPVOID detour, void** original) -> bool {
        FARPROC proc = GetProcAddress(module, name);
        if (proc == nullptr) return false;
        LPVOID resolved = nullptr;
        const MH_STATUS status = MH_CreateHook(reinterpret_cast<LPVOID>(proc), detour, &resolved);
        if (status != MH_OK) {
            SLB_LOG_WARN("overlay: could not hook Vulkan %s: %s", name, MH_StatusToString(status));
            return false;
        }
        *original = resolved;
        if (MH_EnableHook(reinterpret_cast<LPVOID>(proc)) != MH_OK) return false;
        ++installed;
        return true;
    };
    LPVOID original = nullptr;
    if (hook("vkCreateInstance", reinterpret_cast<LPVOID>(&HookVkCreateInstance), &original)) {
        g_vk_create_instance_original = reinterpret_cast<PFN_vkCreateInstance>(original);
    }
    if (hook("vkCreateDevice", reinterpret_cast<LPVOID>(&HookVkCreateDevice), &original)) {
        g_vk_create_device_original = reinterpret_cast<PFN_vkCreateDevice>(original);
    }
    if (hook("vkGetInstanceProcAddr", reinterpret_cast<LPVOID>(&HookVkGetInstanceProcAddr), &original)) {
        g_vk_get_instance_proc_addr_original = reinterpret_cast<PFN_vkGetInstanceProcAddr>(original);
    }
    if (hook("vkGetDeviceProcAddr", reinterpret_cast<LPVOID>(&HookVkGetDeviceProcAddr), &original)) {
        g_vk_get_device_proc_addr_original = reinterpret_cast<PFN_vkGetDeviceProcAddr>(original);
    }
    if (hook("vkCreateSwapchainKHR", reinterpret_cast<LPVOID>(&HookVkCreateSwapchainKHR), &original)) {
        g_vk_create_swapchain_original = reinterpret_cast<PFN_vkCreateSwapchainKHR>(original);
    }
    if (hook("vkQueuePresentKHR", reinterpret_cast<LPVOID>(&HookVkQueuePresentKHR), &original)) {
        g_vk_queue_present_original = reinterpret_cast<PFN_vkQueuePresentKHR>(original);
    }
    if (hook("vkGetDeviceQueue", reinterpret_cast<LPVOID>(&HookVkGetDeviceQueue), &original)) {
        g_vk_get_device_queue_original = reinterpret_cast<PFN_vkGetDeviceQueue>(original);
    }
    if (hook("vkGetDeviceQueue2", reinterpret_cast<LPVOID>(&HookVkGetDeviceQueue2), &original)) {
        g_vk_get_device_queue2_original = reinterpret_cast<PFN_vkGetDeviceQueue2>(original);
    }
    SLB_LOG_INFO("overlay: Vulkan hooks installed (%d)", installed);
    return installed > 0;
}

void PollBackends() {
    if (!g_enabled.load()) return;
    if (!g_opengl_hook_attempted.load()) {
        HMODULE opengl_module = GetModuleHandleW(L"opengl32.dll");
        if (opengl_module != nullptr && !g_opengl_hook_attempted.exchange(true)) {
            FARPROC proc = GetProcAddress(opengl_module, "wglSwapBuffers");
            if (proc == nullptr) {
                SLB_LOG_WARN("overlay: opengl32.dll has no wglSwapBuffers export");
            } else {
                const MH_STATUS init_status = MH_Initialize();
                if (init_status != MH_OK && init_status != MH_ERROR_ALREADY_INITIALIZED) {
                    SLB_LOG_WARN("overlay: MinHook initialize failed for OpenGL: %s", MH_StatusToString(init_status));
                } else {
                    LPVOID original = nullptr;
                    const MH_STATUS status = MH_CreateHook(reinterpret_cast<LPVOID>(proc),
                                                           reinterpret_cast<LPVOID>(&HookWglSwapBuffers), &original);
                    if (status == MH_OK) {
                        g_wgl_swap_original = reinterpret_cast<FnWglSwapBuffers>(original);
                        const MH_STATUS enable_status = MH_EnableHook(reinterpret_cast<LPVOID>(proc));
                        SLB_LOG_INFO("overlay: OpenGL wglSwapBuffers hook installed (%s)",
                                     MH_StatusToString(enable_status));
                    } else {
                        SLB_LOG_WARN("overlay: could not hook wglSwapBuffers: %s", MH_StatusToString(status));
                    }
                }
            }
        }
    }
    if (!g_vulkan_hook_attempted.load()) {
        HMODULE vulkan_module = GetModuleHandleW(L"vulkan-1.dll");
        if (vulkan_module != nullptr && !g_vulkan_hook_attempted.exchange(true)) {
            TryInstallVulkanHooks(vulkan_module);
        }
    }
}

}  // namespace slb::overlay
