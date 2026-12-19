#pragma once

#include <string>

namespace slb {

enum class LogLevel {
    Debug = 0,
    Info = 1,
    Warn = 2,
    Error = 3,
};

void InitLogger(const std::string& path_utf8, const std::string& level);
bool IsLogLevelEnabled(LogLevel level);
void LogMessage(LogLevel level, const char* format, ...);
const char* LogLevelName(LogLevel level);

}  // namespace slb

#define SLB_LOG_DEBUG(...) ::slb::LogMessage(::slb::LogLevel::Debug, __VA_ARGS__)
#define SLB_LOG_INFO(...) ::slb::LogMessage(::slb::LogLevel::Info, __VA_ARGS__)
#define SLB_LOG_WARN(...) ::slb::LogMessage(::slb::LogLevel::Warn, __VA_ARGS__)
#define SLB_LOG_ERROR(...) ::slb::LogMessage(::slb::LogLevel::Error, __VA_ARGS__)

