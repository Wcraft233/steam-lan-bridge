#include "config.h"
#include "log.h"
#include "runtime.h"

#include <windows.h>

#include <filesystem>
#include <fstream>
#include <string>

namespace {

HMODULE g_module = nullptr;

std::wstring GetModuleDirectory(HMODULE module) {
    std::wstring buffer(32768, L'\0');
    const DWORD length = GetModuleFileNameW(module, buffer.data(), static_cast<DWORD>(buffer.size()));
    if (length == 0 || length >= buffer.size()) return {};
    buffer.resize(length);
    return std::filesystem::path(buffer).parent_path().wstring();
}

std::wstring MakeAbsolute(const std::wstring& path) {
    if (path.empty()) return {};
    const DWORD required = GetFullPathNameW(path.c_str(), 0, nullptr, nullptr);
    if (required == 0) return path;
    std::wstring full(static_cast<size_t>(required), L'\0');
    const DWORD written = GetFullPathNameW(path.c_str(), required, full.data(), nullptr);
    if (written == 0 || written >= required) return path;
    full.resize(written);
    return full;
}

void WriteBootstrapError(const std::wstring& dll_dir, const std::string& message) {
    const std::string fallback_log = slb::WideToUtf8((std::filesystem::path(dll_dir) / L"slb.log").wstring());
    slb::InitLogger(fallback_log, "info");
    SLB_LOG_ERROR("%s", message.c_str());
    OutputDebugStringA(("SteamLanBridge: " + message + "\n").c_str());
}

DWORD WINAPI Bootstrap(LPVOID) {
    const std::wstring dll_dir = GetModuleDirectory(g_module);
    if (dll_dir.empty()) return 1;

    std::wstring config_path = slb::GetEnvWide(L"SLB_CONFIG");
    if (config_path.empty()) {
        std::ifstream pointer(std::filesystem::path(dll_dir) / L"slb_auto.txt", std::ios::binary);
        if (pointer) {
            bool marker = false;
            std::wstring pointer_config;
            std::string line;
            bool first_line = true;
            while (std::getline(pointer, line)) {
                if (first_line) {
                    first_line = false;
                    if (line.size() >= 3 && static_cast<unsigned char>(line[0]) == 0xEF &&
                        static_cast<unsigned char>(line[1]) == 0xBB &&
                        static_cast<unsigned char>(line[2]) == 0xBF) {
                        line.erase(0, 3);
                    }
                }
                if (!line.empty() && line.back() == '\r') line.pop_back();
                if (line == "SLB_AUTO_V1") {
                    marker = true;
                } else if (line.rfind("CONFIG=", 0) == 0) {
                    pointer_config = slb::Utf8ToWide(line.substr(7));
                }
            }
            if (marker) config_path = pointer_config;
        }
    }
    if (config_path.empty()) config_path = (std::filesystem::path(dll_dir) / L"slb_config.ini").wstring();
    config_path = MakeAbsolute(config_path);

    slb::BridgeConfig config;
    std::string error;
    if (!slb::LoadConfigFile(config_path, config, error)) {
        WriteBootstrapError(dll_dir, "config error: " + error);
        return 2;
    }

    auto* runtime = new slb::BridgeRuntime();
    if (!runtime->Start(config, error)) {
        SLB_LOG_ERROR("bridge start error: %s", error.c_str());
        delete runtime;
        return 3;
    }

    // The runtime owns bridge/status threads for the lifetime of the game
    // process. Intentionally not deleting it keeps thread lifetimes valid even
    // during process shutdown, when the loader may unload this DLL first.
    return 0;
}

}  // namespace

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(module);
        g_module = module;
        HANDLE thread = CreateThread(nullptr, 0, Bootstrap, nullptr, 0, nullptr);
        if (thread != nullptr) CloseHandle(thread);
    }
    return TRUE;
}

// Optional entry point for Lua-based loaders (for example UE4SS): games can
// load the native core with package.loadlib(path, "luaopen_slb"). DllMain has
// already started the bridge by the time this function is called.
extern "C" __declspec(dllexport) int luaopen_slb(void*) {
    return 0;
}
