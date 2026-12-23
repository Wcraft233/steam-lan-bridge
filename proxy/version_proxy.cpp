#include <windows.h>
#include <winver.h>

#include <cstring>
#include <cwctype>
#include <filesystem>
#include <iterator>
#include <string>
#include <string_view>

namespace {

HMODULE g_proxy_module = nullptr;
INIT_ONCE g_real_version_once = INIT_ONCE_STATIC_INIT;
HMODULE g_real_version_module = nullptr;

std::wstring GetProxyDirectory() {
    std::wstring path(32768, L'\0');
    const DWORD length = GetModuleFileNameW(g_proxy_module, path.data(), static_cast<DWORD>(path.size()));
    if (length == 0 || length >= path.size()) return {};
    path.resize(length);
    return std::filesystem::path(path).parent_path().wstring();
}

std::string ReadAllBytes(const std::wstring& path, size_t limit = 1024 * 1024) {
    HANDLE file = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr,
                              OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return {};
    LARGE_INTEGER size{};
    if (!GetFileSizeEx(file, &size) || size.QuadPart < 0 || static_cast<unsigned long long>(size.QuadPart) > limit) {
        CloseHandle(file);
        return {};
    }
    std::string data(static_cast<size_t>(size.QuadPart), '\0');
    DWORD read = 0;
    const BOOL ok = data.empty() || ReadFile(file, data.data(), static_cast<DWORD>(data.size()), &read, nullptr);
    CloseHandle(file);
    if (!ok) return {};
    data.resize(read);
    return data;
}

std::wstring Utf8ToWide(std::string_view text) {
    if (text.empty()) return {};
    const int length = MultiByteToWideChar(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), nullptr, 0);
    if (length <= 0) return {};
    std::wstring result(static_cast<size_t>(length), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), result.data(), length);
    return result;
}

std::string WideToUtf8(std::wstring_view text) {
    if (text.empty()) return {};
    const int length = WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), nullptr, 0,
                                           nullptr, nullptr);
    if (length <= 0) return {};
    std::string result(static_cast<size_t>(length), '\0');
    WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), result.data(), length, nullptr,
                        nullptr);
    return result;
}

void AppendAutoLog(const std::wstring& directory, const std::string& message) {
    if (directory.empty()) return;
    const std::wstring path = directory + L"\\slb_auto.log";
    HANDLE file = CreateFileW(path.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr,
                              OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return;
    const std::string line = message + "\r\n";
    DWORD written = 0;
    WriteFile(file, line.data(), static_cast<DWORD>(line.size()), &written, nullptr);
    CloseHandle(file);
}

std::wstring CurrentProcessFileName() {
    std::wstring path(32768, L'\0');
    const DWORD length = GetModuleFileNameW(nullptr, path.data(), static_cast<DWORD>(path.size()));
    if (length == 0 || length >= path.size()) return {};
    path.resize(length);
    return std::filesystem::path(path).filename().wstring();
}

bool EqualsIgnoreCase(const std::wstring& left, const std::wstring& right) {
    if (left.size() != right.size()) return false;
    for (size_t i = 0; i < left.size(); ++i) {
        if (towlower(left[i]) != towlower(right[i])) return false;
    }
    return true;
}

bool ReadAutoInjectPointer(const std::wstring& path, std::wstring& dll_path, std::wstring& config_path,
                           std::wstring& exe_name) {
    const std::string data = ReadAllBytes(path);
    if (data.empty()) return false;
    bool marker = false;
    size_t start = 0;
    while (start <= data.size()) {
        size_t end = data.find('\n', start);
        if (end == std::string::npos) end = data.size();
        std::string_view line(data.data() + start, end - start);
        if (!line.empty() && line.back() == '\r') line.remove_suffix(1);
        if (line == "SLB_AUTO_V1") {
            marker = true;
        } else if (line.rfind("DLL=", 0) == 0) {
            dll_path = Utf8ToWide(line.substr(4));
        } else if (line.rfind("CONFIG=", 0) == 0) {
            config_path = Utf8ToWide(line.substr(7));
        } else if (line.rfind("EXE=", 0) == 0) {
            exe_name = Utf8ToWide(line.substr(4));
        }
        if (end == data.size()) break;
        start = end + 1;
    }
    return marker && !dll_path.empty() && !config_path.empty();
}

DWORD WINAPI AutoInjectThread(LPVOID) {
    const std::wstring directory = GetProxyDirectory();
    if (directory.empty()) return 1;
    std::wstring dll_path;
    std::wstring config_path;
    std::wstring exe_name;
    if (!ReadAutoInjectPointer(directory + L"\\slb_auto.txt", dll_path, config_path, exe_name)) {
        AppendAutoLog(directory, "slb_auto.txt missing or invalid");
        return 1;
    }
    const std::wstring current_exe = CurrentProcessFileName();
    if (!exe_name.empty()) {
        if (!EqualsIgnoreCase(exe_name, current_exe)) {
            AppendAutoLog(directory, "skipped helper process: " + WideToUtf8(current_exe));
            return 0;
        }
    } else if (current_exe.rfind(L"UnityCrashHandler", 0) == 0) {
        // Older pointer files do not carry EXE=; never let Unity's crash
        // reporter start a second SteamLanBridge runtime.
        AppendAutoLog(directory, "skipped Unity crash handler: " + WideToUtf8(current_exe));
        return 0;
    }
    SetEnvironmentVariableW(L"SLB_CONFIG", config_path.c_str());
    HMODULE module = LoadLibraryW(dll_path.c_str());
    if (module == nullptr) {
        AppendAutoLog(directory, "SteamLanBridge load failed, error=" + std::to_string(GetLastError()) +
                                     ", dll=" + WideToUtf8(dll_path));
        return 1;
    }
    AppendAutoLog(directory, "SteamLanBridge loaded: " + WideToUtf8(dll_path));
    return 0;
}

HMODULE LoadRealVersionModule() {
    wchar_t system_dir[MAX_PATH]{};
    if (GetSystemDirectoryW(system_dir, MAX_PATH) == 0) return nullptr;
    const std::wstring system_path = std::wstring(system_dir) + L"\\version.dll";

    HMODULE module = LoadLibraryExW(system_path.c_str(), nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (module == nullptr) module = LoadLibraryW(system_path.c_str());
    if (module != nullptr && module != g_proxy_module) return module;
    if (module == g_proxy_module) FreeLibrary(module);

    // Windows may return the already-loaded proxy module when loading the
    // system DLL by its original name. Load a copy under a different name.
    wchar_t local_app_data[32768]{};
    DWORD length = GetEnvironmentVariableW(L"LOCALAPPDATA", local_app_data,
                                            static_cast<DWORD>(std::size(local_app_data)));
    std::filesystem::path base_directory;
    if (length > 0 && length < std::size(local_app_data)) {
        base_directory = std::wstring(local_app_data, length);
    } else {
        wchar_t temp_path[32768]{};
        const DWORD temp_length = GetTempPathW(static_cast<DWORD>(std::size(temp_path)), temp_path);
        if (temp_length == 0) return nullptr;
        base_directory = std::wstring(temp_path, temp_length);
    }
    std::error_code error;
    std::filesystem::path directory = base_directory / L"SteamLanBridge" / L"installs" / L"runtime";
    std::filesystem::create_directories(directory, error);
    const std::wstring target = (directory / (sizeof(void*) == 8 ? L"version_system_x64.dll"
                                                               : L"version_system_x86.dll"))
                                    .wstring();
    CopyFileW(system_path.c_str(), target.c_str(), FALSE);
    module = LoadLibraryW(target.c_str());
    if (module == g_proxy_module) {
        FreeLibrary(module);
        return nullptr;
    }
    return module;
}

BOOL CALLBACK InitializeRealVersionModule(PINIT_ONCE, PVOID, PVOID*) {
    g_real_version_module = LoadRealVersionModule();
    return TRUE;
}

HMODULE RealVersionModule() {
    InitOnceExecuteOnce(&g_real_version_once, InitializeRealVersionModule, nullptr, nullptr);
    return g_real_version_module;
}

template <typename Function>
Function Resolve(const char* name) {
    HMODULE module = RealVersionModule();
    if (module == nullptr) return nullptr;
    return reinterpret_cast<Function>(GetProcAddress(module, name));
}

}  // namespace

#define SLB_VERSION_FORWARD(export_name, return_type, parameters, arguments) \
    extern "C" return_type WINAPI Proxy##export_name parameters { \
        using Function = decltype(&::export_name); \
        Function function = Resolve<Function>(#export_name); \
        return function != nullptr ? function arguments : return_type{}; \
    }

SLB_VERSION_FORWARD(GetFileVersionInfoA, BOOL,
                    (LPCSTR filename, DWORD handle, DWORD length, LPVOID data), (filename, handle, length, data))
SLB_VERSION_FORWARD(GetFileVersionInfoW, BOOL,
                    (LPCWSTR filename, DWORD handle, DWORD length, LPVOID data), (filename, handle, length, data))
extern "C" BOOL WINAPI ProxyGetFileVersionInfoByHandle(DWORD flags, HANDLE file, DWORD length, LPVOID data) {
    using Function = BOOL(WINAPI*)(DWORD, HANDLE, DWORD, LPVOID);
    Function function = Resolve<Function>("GetFileVersionInfoByHandle");
    return function != nullptr ? function(flags, file, length, data) : FALSE;
}
SLB_VERSION_FORWARD(GetFileVersionInfoExA, BOOL,
                    (DWORD flags, LPCSTR filename, DWORD handle, DWORD length, LPVOID data),
                    (flags, filename, handle, length, data))
SLB_VERSION_FORWARD(GetFileVersionInfoExW, BOOL,
                    (DWORD flags, LPCWSTR filename, DWORD handle, DWORD length, LPVOID data),
                    (flags, filename, handle, length, data))
SLB_VERSION_FORWARD(GetFileVersionInfoSizeA, DWORD, (LPCSTR filename, LPDWORD handle), (filename, handle))
SLB_VERSION_FORWARD(GetFileVersionInfoSizeW, DWORD, (LPCWSTR filename, LPDWORD handle), (filename, handle))
SLB_VERSION_FORWARD(GetFileVersionInfoSizeExA, DWORD,
                    (DWORD flags, LPCSTR filename, LPDWORD handle), (flags, filename, handle))
SLB_VERSION_FORWARD(GetFileVersionInfoSizeExW, DWORD,
                    (DWORD flags, LPCWSTR filename, LPDWORD handle), (flags, filename, handle))
SLB_VERSION_FORWARD(VerFindFileA, DWORD,
                    (DWORD flags, LPCSTR filename, LPCSTR win_dir, LPCSTR app_dir, LPSTR current_dir,
                     PUINT current_dir_length, LPSTR dest_dir, PUINT dest_dir_length),
                    (flags, filename, win_dir, app_dir, current_dir, current_dir_length, dest_dir, dest_dir_length))
SLB_VERSION_FORWARD(VerFindFileW, DWORD,
                    (DWORD flags, LPCWSTR filename, LPCWSTR win_dir, LPCWSTR app_dir, LPWSTR current_dir,
                     PUINT current_dir_length, LPWSTR dest_dir, PUINT dest_dir_length),
                    (flags, filename, win_dir, app_dir, current_dir, current_dir_length, dest_dir, dest_dir_length))
SLB_VERSION_FORWARD(VerInstallFileA, DWORD,
                    (DWORD flags, LPCSTR src_filename, LPCSTR dest_filename, LPCSTR src_dir, LPCSTR dest_dir,
                     LPCSTR current_dir, LPSTR temp_file, PUINT temp_file_length),
                    (flags, src_filename, dest_filename, src_dir, dest_dir, current_dir, temp_file, temp_file_length))
SLB_VERSION_FORWARD(VerInstallFileW, DWORD,
                    (DWORD flags, LPCWSTR src_filename, LPCWSTR dest_filename, LPCWSTR src_dir, LPCWSTR dest_dir,
                     LPCWSTR current_dir, LPWSTR temp_file, PUINT temp_file_length),
                    (flags, src_filename, dest_filename, src_dir, dest_dir, current_dir, temp_file, temp_file_length))
SLB_VERSION_FORWARD(VerLanguageNameA, DWORD, (DWORD language, LPSTR name, DWORD length),
                    (language, name, length))
SLB_VERSION_FORWARD(VerLanguageNameW, DWORD, (DWORD language, LPWSTR name, DWORD length),
                    (language, name, length))
SLB_VERSION_FORWARD(VerQueryValueA, BOOL,
                    (LPCVOID block, LPCSTR sub_block, LPVOID* buffer, PUINT length),
                    (block, sub_block, buffer, length))
SLB_VERSION_FORWARD(VerQueryValueW, BOOL,
                    (LPCVOID block, LPCWSTR sub_block, LPVOID* buffer, PUINT length),
                    (block, sub_block, buffer, length))

#undef SLB_VERSION_FORWARD

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        g_proxy_module = module;
        DisableThreadLibraryCalls(module);
        HANDLE thread = CreateThread(nullptr, 0, AutoInjectThread, nullptr, 0, nullptr);
        if (thread != nullptr) CloseHandle(thread);
    }
    return TRUE;
}
