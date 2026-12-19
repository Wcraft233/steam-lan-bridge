// slb_launch: a tiny generic launcher that injects SteamLanBridge.dll into a
// game process before its main thread starts. This keeps the bridge mod usable
// without an engine-specific mod loader while retaining normal Steam launches
// (do not use it with anti-cheat protected games).

#include <windows.h>
#include <shellapi.h>

#include <filesystem>
#include <string>
#include <vector>

namespace {

std::wstring QuoteArgument(const std::wstring& argument) {
    if (argument.empty()) return L"\"\"";
    bool needs_quotes = false;
    for (wchar_t c : argument) {
        if (c == L' ' || c == L'\t' || c == L'"') {
            needs_quotes = true;
            break;
        }
    }
    if (!needs_quotes) return argument;

    std::wstring result = L"\"";
    size_t backslashes = 0;
    for (wchar_t c : argument) {
        if (c == L'\\') {
            ++backslashes;
        } else if (c == L'"') {
            result.append(backslashes * 2 + 1, L'\\');
            result.push_back(L'"');
            backslashes = 0;
        } else {
            result.append(backslashes, L'\\');
            backslashes = 0;
            result.push_back(c);
        }
    }
    result.append(backslashes * 2, L'\\');
    result.push_back(L'"');
    return result;
}

std::wstring MakeAbsolute(const std::wstring& path) {
    if (path.empty()) return {};
    const DWORD required = GetFullPathNameW(path.c_str(), 0, nullptr, nullptr);
    if (required == 0) return path;
    std::wstring result(static_cast<size_t>(required), L'\0');
    const DWORD written = GetFullPathNameW(path.c_str(), required, result.data(), nullptr);
    if (written == 0 || written >= required) return path;
    result.resize(written);
    return result;
}

std::wstring ModuleDirectory() {
    std::wstring path(32768, L'\0');
    const DWORD length = GetModuleFileNameW(nullptr, path.data(), static_cast<DWORD>(path.size()));
    if (length == 0 || length >= path.size()) return {};
    path.resize(length);
    return std::filesystem::path(path).parent_path().wstring();
}

std::wstring Win32Error(DWORD code) {
    wchar_t* buffer = nullptr;
    const DWORD flags = FORMAT_MESSAGE_ALLOCATE_BUFFER | FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS;
    const DWORD length = FormatMessageW(flags, nullptr, code, MAKELANGID(LANG_NEUTRAL, SUBLANG_DEFAULT),
                                        reinterpret_cast<LPWSTR>(&buffer), 0, nullptr);
    std::wstring message;
    if (length != 0 && buffer != nullptr) {
        message.assign(buffer, length);
    } else {
        message = L"Win32 error " + std::to_wstring(code);
    }
    if (buffer != nullptr) LocalFree(buffer);
    return message;
}

void ShowUsage() {
    MessageBoxW(nullptr,
                L"SteamLanBridge launcher\n\n"
                L"Usage:\n"
                L"  slb_launch.exe --game \"C:\\Games\\MyGame\\Game.exe\" [--config \"C:\\path\\slb_config.ini\"] [-- game arguments]\n\n"
                L"Put slb_launch.exe, SteamLanBridge.dll and slb_config.ini in the same folder.\n"
                L"The bitness of slb_launch.exe and the game must match (x64 or x86).\n"
                L"Steam must already be running. Do not use with anti-cheat protected games.",
                L"SteamLanBridge launcher", MB_OK | MB_ICONINFORMATION);
}

void ShowError(const std::wstring& message) {
    if (GetEnvironmentVariableW(L"SLB_LAUNCHER_SILENT", nullptr, 0) > 0) {
        OutputDebugStringW((message + L"\n").c_str());
        return;
    }
    MessageBoxW(nullptr, message.c_str(), L"SteamLanBridge launcher", MB_OK | MB_ICONERROR);
}

bool FileExists(const std::wstring& path) {
    const DWORD attributes = GetFileAttributesW(path.c_str());
    return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) == 0;
}

bool InjectDll(HANDLE process, const std::wstring& dll_path, std::wstring& error) {
    const SIZE_T bytes = (dll_path.size() + 1) * sizeof(wchar_t);
    void* remote_memory = VirtualAllocEx(process, nullptr, bytes, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
    if (remote_memory == nullptr) {
        error = L"VirtualAllocEx failed: " + Win32Error(GetLastError());
        return false;
    }
    if (!WriteProcessMemory(process, remote_memory, dll_path.c_str(), bytes, nullptr)) {
        error = L"WriteProcessMemory failed: " + Win32Error(GetLastError());
        VirtualFreeEx(process, remote_memory, 0, MEM_RELEASE);
        return false;
    }

    HMODULE kernel32 = GetModuleHandleW(L"kernel32.dll");
    auto load_library = kernel32 != nullptr ? GetProcAddress(kernel32, "LoadLibraryW") : nullptr;
    if (load_library == nullptr) {
        error = L"Could not find LoadLibraryW in kernel32.dll";
        VirtualFreeEx(process, remote_memory, 0, MEM_RELEASE);
        return false;
    }

    HANDLE thread = CreateRemoteThread(process, nullptr, 0,
                                       reinterpret_cast<LPTHREAD_START_ROUTINE>(load_library),
                                       remote_memory, 0, nullptr);
    if (thread == nullptr) {
        error = L"CreateRemoteThread failed: " + Win32Error(GetLastError());
        VirtualFreeEx(process, remote_memory, 0, MEM_RELEASE);
        return false;
    }

    const DWORD waited = WaitForSingleObject(thread, 15000);
    DWORD module_base = 0;
    GetExitCodeThread(thread, &module_base);
    CloseHandle(thread);
    VirtualFreeEx(process, remote_memory, 0, MEM_RELEASE);
    if (waited != WAIT_OBJECT_0) {
        error = L"The game did not finish loading SteamLanBridge.dll within 15 seconds.";
        return false;
    }
    if (module_base == 0) {
        error = L"LoadLibraryW failed inside the game process. Check that the DLL is x64/x86 compatible with the game.";
        return false;
    }
    return true;
}

}  // namespace

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int) {
    int argc = 0;
    LPWSTR* argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    if (argv == nullptr) {
        ShowError(L"CommandLineToArgvW failed.");
        return 1;
    }

    std::wstring game_path;
    std::wstring config_path;
    std::vector<std::wstring> game_arguments;
    bool after_double_dash = false;
    for (int i = 1; i < argc; ++i) {
        const std::wstring arg = argv[i];
        if (after_double_dash) {
            game_arguments.push_back(arg);
        } else if (arg == L"--") {
            after_double_dash = true;
        } else if (arg == L"--game" && i + 1 < argc) {
            game_path = argv[++i];
        } else if (arg == L"--config" && i + 1 < argc) {
            config_path = argv[++i];
        } else if (arg == L"--help" || arg == L"-h" || arg == L"/?") {
            LocalFree(argv);
            ShowUsage();
            return 0;
        } else {
            const std::wstring message = L"Unknown or incomplete argument: " + arg + L"\n\nUse --help for usage.";
            LocalFree(argv);
            ShowError(message);
            return 1;
        }
    }
    LocalFree(argv);

    if (game_path.empty()) {
        ShowUsage();
        return 1;
    }

    game_path = MakeAbsolute(game_path);
    if (!FileExists(game_path)) {
        ShowError(L"Game executable not found:\n" + game_path);
        return 1;
    }
    const std::wstring launcher_dir = ModuleDirectory();
    const std::wstring dll_path = (std::filesystem::path(launcher_dir) / L"SteamLanBridge.dll").wstring();
    if (!FileExists(dll_path)) {
        ShowError(L"SteamLanBridge.dll was not found next to slb_launch.exe:\n" + dll_path);
        return 1;
    }

    if (!config_path.empty()) {
        config_path = MakeAbsolute(config_path);
        if (!FileExists(config_path)) {
            ShowError(L"Configuration file not found:\n" + config_path);
            return 1;
        }
    }

    std::wstring command_line = QuoteArgument(game_path);
    for (const std::wstring& argument : game_arguments) {
        command_line.push_back(L' ');
        command_line += QuoteArgument(argument);
    }
    const std::wstring working_directory = std::filesystem::path(game_path).parent_path().wstring();

    std::wstring previous_config;
    bool restore_config = false;
    if (!config_path.empty()) {
        const DWORD previous_length = GetEnvironmentVariableW(L"SLB_CONFIG", nullptr, 0);
        if (previous_length > 0) {
            previous_config.resize(previous_length, L'\0');
            const DWORD copied = GetEnvironmentVariableW(L"SLB_CONFIG", previous_config.data(), previous_length);
            if (copied == 0 || copied >= previous_length) previous_config.clear();
            else previous_config.resize(copied);
            restore_config = true;
        }
        SetEnvironmentVariableW(L"SLB_CONFIG", config_path.c_str());
    }

    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION process{};
    std::vector<wchar_t> mutable_command_line(command_line.begin(), command_line.end());
    mutable_command_line.push_back(L'\0');
    const BOOL created = CreateProcessW(game_path.c_str(), mutable_command_line.data(), nullptr, nullptr, FALSE,
                                        CREATE_SUSPENDED, nullptr, working_directory.c_str(), &startup, &process);
    if (!created) {
        const std::wstring message = L"Could not start the game:\n" + Win32Error(GetLastError());
        if (restore_config) SetEnvironmentVariableW(L"SLB_CONFIG", previous_config.empty() ? nullptr : previous_config.c_str());
        else if (!config_path.empty()) SetEnvironmentVariableW(L"SLB_CONFIG", nullptr);
        ShowError(message);
        return 1;
    }

    std::wstring injection_error;
    const bool injected = InjectDll(process.hProcess, dll_path, injection_error);
    if (!injected) {
        TerminateProcess(process.hProcess, 1);
        CloseHandle(process.hThread);
        CloseHandle(process.hProcess);
        if (restore_config) SetEnvironmentVariableW(L"SLB_CONFIG", previous_config.empty() ? nullptr : previous_config.c_str());
        else if (!config_path.empty()) SetEnvironmentVariableW(L"SLB_CONFIG", nullptr);
        ShowError(L"Injection failed:\n" + injection_error +
                  L"\n\nMake sure the launcher and game have the same bitness, run as administrator if the game requires it, "
                  L"and check whether anti-cheat blocks DLL injection.");
        return 1;
    }

    ResumeThread(process.hThread);
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    if (restore_config) {
        SetEnvironmentVariableW(L"SLB_CONFIG", previous_config.empty() ? nullptr : previous_config.c_str());
    } else if (!config_path.empty()) {
        SetEnvironmentVariableW(L"SLB_CONFIG", nullptr);
    }
    return 0;
}
