#pragma once

#include <winsock2.h>
#include <ws2tcpip.h>

#include <atomic>
#include <cstdint>
#include <string>

namespace slb {

bool ResolveIPv4(const std::string& host, uint16_t port, sockaddr_in& out, std::string& error);
std::string SockaddrToText(const sockaddr_in& address);
std::string WsaErrorText(int code);
bool SetNonBlocking(SOCKET socket_handle, bool non_blocking, std::string& error);
bool SetSendTimeout(SOCKET socket_handle, DWORD timeout_ms);
bool ConnectWithTimeout(SOCKET socket_handle,
                        const sockaddr_in& target,
                        uint32_t timeout_ms,
                        const std::atomic<bool>& stop,
                        std::string& error);
bool SendAll(SOCKET socket_handle,
             const char* data,
             int length,
             const std::atomic<bool>& stop,
             std::string& error,
             std::atomic<uint64_t>* bytes_sent = nullptr);

}  // namespace slb

