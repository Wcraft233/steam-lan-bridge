#include "net.h"

#include <algorithm>
#include <chrono>
#include <cstdio>
#include <cstring>

namespace slb {

bool ResolveIPv4(const std::string& host, uint16_t port, sockaddr_in& out, std::string& error) {
    out = {};
    out.sin_family = AF_INET;
    out.sin_port = htons(port);

    addrinfo hints{};
    hints.ai_family = AF_INET;
    hints.ai_socktype = SOCK_STREAM;
    hints.ai_protocol = IPPROTO_TCP;

    addrinfo* result = nullptr;
    const int rc = getaddrinfo(host.c_str(), nullptr, &hints, &result);
    if (rc != 0 || result == nullptr) {
        error = "cannot resolve host '" + host + "': " + WsaErrorText(rc);
        if (result != nullptr) freeaddrinfo(result);
        return false;
    }

    if (result->ai_family != AF_INET || result->ai_addrlen < sizeof(sockaddr_in)) {
        error = "host '" + host + "' did not resolve to an IPv4 address";
        freeaddrinfo(result);
        return false;
    }
    std::memcpy(&out, result->ai_addr, sizeof(sockaddr_in));
    out.sin_port = htons(port);
    freeaddrinfo(result);
    return true;
}

std::string SockaddrToText(const sockaddr_in& address) {
    char ip[INET_ADDRSTRLEN]{};
    inet_ntop(AF_INET, const_cast<in_addr*>(&address.sin_addr), ip, sizeof(ip));
    char buffer[64]{};
    std::snprintf(buffer, sizeof(buffer), "%s:%u", ip, static_cast<unsigned>(ntohs(address.sin_port)));
    return buffer;
}

std::string WsaErrorText(int code) {
    return "WSA error " + std::to_string(code);
}

bool SetNonBlocking(SOCKET socket_handle, bool non_blocking, std::string& error) {
    u_long mode = non_blocking ? 1UL : 0UL;
    if (ioctlsocket(socket_handle, FIONBIO, &mode) == SOCKET_ERROR) {
        error = "ioctlsocket(FIONBIO) failed: " + WsaErrorText(WSAGetLastError());
        return false;
    }
    return true;
}

bool SetSendTimeout(SOCKET socket_handle, DWORD timeout_ms) {
    return setsockopt(socket_handle, SOL_SOCKET, SO_SNDTIMEO,
                      reinterpret_cast<const char*>(&timeout_ms), sizeof(timeout_ms)) == 0;
}

bool ConnectWithTimeout(SOCKET socket_handle,
                        const sockaddr_in& target,
                        uint32_t timeout_ms,
                        const std::atomic<bool>& stop,
                        std::string& error) {
    std::string io_error;
    if (!SetNonBlocking(socket_handle, true, io_error)) {
        error = io_error;
        return false;
    }

    const int rc = connect(socket_handle, reinterpret_cast<const sockaddr*>(&target), sizeof(target));
    if (rc == 0) {
        SetNonBlocking(socket_handle, false, io_error);
        return true;
    }

    const int last_error = WSAGetLastError();
    if (last_error != WSAEWOULDBLOCK && last_error != WSAEINPROGRESS &&
        last_error != WSAEALREADY && last_error != WSAEINVAL) {
        error = "connect to " + SockaddrToText(target) + " failed: " + WsaErrorText(last_error);
        SetNonBlocking(socket_handle, false, io_error);
        return false;
    }

    const auto deadline = std::chrono::steady_clock::now() + std::chrono::milliseconds(timeout_ms);
    bool connected = false;
    while (!stop.load() && std::chrono::steady_clock::now() < deadline) {
        fd_set write_set;
        fd_set except_set;
        FD_ZERO(&write_set);
        FD_ZERO(&except_set);
        FD_SET(socket_handle, &write_set);
        FD_SET(socket_handle, &except_set);
        timeval wait{0, 100 * 1000};
        const int selected = select(0, nullptr, &write_set, &except_set, &wait);
        if (selected == SOCKET_ERROR) {
            const int select_error = WSAGetLastError();
            if (select_error == WSAEINTR) continue;
            error = "select during connect failed: " + WsaErrorText(select_error);
            SetNonBlocking(socket_handle, false, io_error);
            return false;
        }
        if (selected > 0) {
            int socket_error = 0;
            int socket_error_size = sizeof(socket_error);
            if (getsockopt(socket_handle, SOL_SOCKET, SO_ERROR,
                           reinterpret_cast<char*>(&socket_error), &socket_error_size) == SOCKET_ERROR) {
                socket_error = WSAGetLastError();
            }
            if (socket_error == 0 && FD_ISSET(socket_handle, &write_set)) {
                connected = true;
            } else {
                error = "connect to " + SockaddrToText(target) + " failed: " + WsaErrorText(socket_error);
            }
            break;
        }
    }

    SetNonBlocking(socket_handle, false, io_error);
    if (!connected && error.empty()) {
        error = stop.load() ? "connect cancelled" : "connect to " + SockaddrToText(target) + " timed out";
    }
    return connected;
}

bool SendAll(SOCKET socket_handle,
             const char* data,
             int length,
             const std::atomic<bool>& stop,
             std::string& error,
             std::atomic<uint64_t>* bytes_sent) {
    int sent_total = 0;
    while (sent_total < length) {
        if (stop.load()) {
            error = "send cancelled";
            return false;
        }
        const int sent = send(socket_handle, data + sent_total, length - sent_total, 0);
        if (sent > 0) {
            sent_total += sent;
            if (bytes_sent) bytes_sent->fetch_add(static_cast<uint64_t>(sent), std::memory_order_relaxed);
            continue;
        }
        const int code = WSAGetLastError();
        if (code == WSAEWOULDBLOCK) {
            fd_set write_set;
            FD_ZERO(&write_set);
            FD_SET(socket_handle, &write_set);
            timeval wait{0, 100 * 1000};
            const int selected = select(0, nullptr, &write_set, nullptr, &wait);
            if (selected == SOCKET_ERROR && WSAGetLastError() != WSAEINTR) {
                error = "select during send failed: " + WsaErrorText(WSAGetLastError());
                return false;
            }
            continue;
        }
        error = "send failed: " + WsaErrorText(code);
        return false;
    }
    return true;
}

}  // namespace slb
