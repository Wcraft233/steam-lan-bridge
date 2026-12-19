#include "log.h"

#include "config.h"

#include <windows.h>

#include <chrono>
#include <cctype>
#include <cstdarg>
#include <cstdio>
#include <ctime>
#include <filesystem>
#include <fstream>
#include <mutex>

namespace slb {
namespace {

std::mutex g_log_mutex;
std::ofstream g_log_stream;
LogLevel g_min_level = LogLevel::Info;
std::string g_log_path;
bool g_log_ready = false;

LogLevel ParseLevel(const std::string& raw) {
    std::string s = raw;
    for (char& c : s) c = static_cast<char>(tolower(static_cast<unsigned char>(c)));
    if (s == "debug") return LogLevel::Debug;
    if (s == "warn" || s == "warning") return LogLevel::Warn;
    if (s == "error") return LogLevel::Error;
    return LogLevel::Info;
}

std::string TimestampNow() {
    const auto now = std::chrono::system_clock::now();
    const auto milliseconds = std::chrono::duration_cast<std::chrono::milliseconds>(now.time_since_epoch()) % 1000;
    const std::time_t time = std::chrono::system_clock::to_time_t(now);
    std::tm local{};
    localtime_s(&local, &time);
    char buffer[64]{};
    std::snprintf(buffer, sizeof(buffer), "%04d-%02d-%02d %02d:%02d:%02d.%03lld",
                  local.tm_year + 1900, local.tm_mon + 1, local.tm_mday,
                  local.tm_hour, local.tm_min, local.tm_sec,
                  static_cast<long long>(milliseconds.count()));
    return buffer;
}

}  // namespace

const char* LogLevelName(LogLevel level) {
    switch (level) {
        case LogLevel::Debug: return "DEBUG";
        case LogLevel::Info: return "INFO";
        case LogLevel::Warn: return "WARN";
        case LogLevel::Error: return "ERROR";
    }
    return "?";
}

void InitLogger(const std::string& path_utf8, const std::string& level) {
    std::lock_guard<std::mutex> lock(g_log_mutex);
    g_min_level = ParseLevel(level);
    g_log_path = path_utf8;

    const std::filesystem::path path(Utf8ToWide(path_utf8));
    std::error_code ec;
    if (!path.parent_path().empty()) std::filesystem::create_directories(path.parent_path(), ec);

    // Keep logs bounded across repeated sessions. The bridge is intentionally
    // lightweight and does not ship a full rotation subsystem in v0.1.
    if (std::filesystem::exists(path, ec) && std::filesystem::file_size(path, ec) > 4 * 1024 * 1024) {
        std::filesystem::remove(path, ec);
    }
    if (g_log_stream.is_open()) g_log_stream.close();
    g_log_stream.open(path, std::ios::binary | std::ios::out | std::ios::app);
    g_log_ready = g_log_stream.is_open();
    if (g_log_ready) {
        g_log_stream << "[" << TimestampNow() << "] [INFO ] logger started: " << WideToUtf8(path.wstring()) << "\n";
        g_log_stream.flush();
    }
}

bool IsLogLevelEnabled(LogLevel level) {
    return static_cast<int>(level) >= static_cast<int>(g_min_level);
}

void LogMessage(LogLevel level, const char* format, ...) {
    if (!IsLogLevelEnabled(level)) return;

    char message[2048]{};
    va_list args;
    va_start(args, format);
    std::vsnprintf(message, sizeof(message), format, args);
    va_end(args);

    const std::string line = "[" + TimestampNow() + "] [" + LogLevelName(level) + "] " + message;
    const std::wstring wide_line = Utf8ToWide(line + "\n");
    OutputDebugStringW(wide_line.c_str());

    std::lock_guard<std::mutex> lock(g_log_mutex);
    if (g_log_ready) {
        g_log_stream << line << "\n";
        g_log_stream.flush();
    }
}

}  // namespace slb
