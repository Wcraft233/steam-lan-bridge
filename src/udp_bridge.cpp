#include "udp_bridge.h"

#include "config.h"
#include "log.h"
#include "net.h"

#include <winsock2.h>

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstring>
#include <thread>
#include <unordered_map>
#include <utility>
#include <vector>

namespace slb {
namespace {

constexpr int kMaxUdpPayload = 65535;
constexpr size_t kMaxSelectSessions = FD_SETSIZE - 2;
using Clock = std::chrono::steady_clock;

}  // namespace

struct UdpBridge::Impl {
    struct Session {
        sockaddr_in peer{};
        Clock::time_point last_active{};
    };

    explicit Impl(UdpBridgeOptions value) : options(std::move(value)) {}

    UdpBridgeOptions options;
    std::atomic<bool> stop{false};
    std::atomic<bool> started{false};
    std::atomic<uint16_t> bound_port{0};
    std::atomic<uint64_t> bytes_forwarded{0};
    std::atomic<uint64_t> datagrams_forwarded{0};
    std::atomic<uint64_t> active_sessions{0};
    SOCKET listen_socket = INVALID_SOCKET;
    sockaddr_in target{};
    std::string listen_text;
    std::string target_text;
    std::thread loop_thread;
    std::unordered_map<SOCKET, Session> sessions;
    std::vector<char> receive_buffer;

    bool Start(std::string& error) {
        if (started.load()) {
            error = "UDP bridge already started";
            return false;
        }
        sockaddr_in listen_address{};
        if (!ResolveIPv4(options.listen_host, options.listen_port, listen_address, error)) return false;
        if (!ResolveIPv4(options.target_host, options.target_port, target, error)) return false;
        target_text = SockaddrToText(target);

        listen_socket = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
        if (listen_socket == INVALID_SOCKET) {
            error = "socket(UDP) failed: " + WsaErrorText(WSAGetLastError());
            return false;
        }
        if (bind(listen_socket, reinterpret_cast<const sockaddr*>(&listen_address), sizeof(listen_address)) == SOCKET_ERROR) {
            error = "UDP bind " + options.listen_host + ":" + std::to_string(options.listen_port) +
                    " failed: " + WsaErrorText(WSAGetLastError());
            closesocket(listen_socket);
            listen_socket = INVALID_SOCKET;
            return false;
        }

        sockaddr_in actual{};
        int actual_length = sizeof(actual);
        if (getsockname(listen_socket, reinterpret_cast<sockaddr*>(&actual), &actual_length) == 0) {
            bound_port.store(ntohs(actual.sin_port));
            listen_text = SockaddrToText(actual);
        } else {
            bound_port.store(options.listen_port);
            listen_text = options.listen_host + ":" + std::to_string(options.listen_port);
        }

        int receive_buffer_size = 1024 * 1024;
        setsockopt(listen_socket, SOL_SOCKET, SO_RCVBUF,
                   reinterpret_cast<const char*>(&receive_buffer_size), sizeof(receive_buffer_size));
        receive_buffer.assign(kMaxUdpPayload + 1, 0);
        stop.store(false);
        started.store(true);
        loop_thread = std::thread([this] { Loop(); });
        return true;
    }

    void Stop() {
        if (!started.exchange(false)) return;
        stop.store(true);
        if (loop_thread.joinable()) loop_thread.join();
        for (auto& entry : sessions) closesocket(entry.first);
        sessions.clear();
        if (listen_socket != INVALID_SOCKET) {
            closesocket(listen_socket);
            listen_socket = INVALID_SOCKET;
        }
        active_sessions.store(0);
    }

    void CloseSession(SOCKET socket_handle) {
        const auto it = sessions.find(socket_handle);
        if (it == sessions.end()) return;
        closesocket(socket_handle);
        sessions.erase(it);
        active_sessions.store(static_cast<uint64_t>(sessions.size()), std::memory_order_relaxed);
    }

    bool PeerEquals(const sockaddr_in& a, const sockaddr_in& b) const {
        return a.sin_addr.s_addr == b.sin_addr.s_addr && a.sin_port == b.sin_port;
    }

    SOCKET FindSession(const sockaddr_in& peer) const {
        for (const auto& entry : sessions) {
            if (PeerEquals(entry.second.peer, peer)) return entry.first;
        }
        return INVALID_SOCKET;
    }

    void HandleIncomingDatagram() {
        sockaddr_in peer{};
        int peer_length = sizeof(peer);
        const int received = recvfrom(listen_socket, receive_buffer.data(), static_cast<int>(receive_buffer.size()), 0,
                                      reinterpret_cast<sockaddr*>(&peer), &peer_length);
        if (received < 0) {
            const int code = WSAGetLastError();
            if (code != WSAEINTR && code != WSAEWOULDBLOCK && !stop.load()) {
                SLB_LOG_DEBUG("UDP listener recvfrom failed: %s", WsaErrorText(code).c_str());
            }
            return;
        }

        SOCKET upstream = FindSession(peer);
        if (upstream == INVALID_SOCKET) {
            const size_t limit = std::min<size_t>(options.max_sessions, kMaxSelectSessions);
            if (sessions.size() >= limit) {
                SLB_LOG_DEBUG("UDP session limit %zu reached; dropping datagram from %s",
                              limit, SockaddrToText(peer).c_str());
                return;
            }

            upstream = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
            if (upstream == INVALID_SOCKET) {
                SLB_LOG_DEBUG("UDP upstream socket failed: %s", WsaErrorText(WSAGetLastError()).c_str());
                return;
            }
            if (connect(upstream, reinterpret_cast<const sockaddr*>(&target), sizeof(target)) == SOCKET_ERROR) {
                SLB_LOG_DEBUG("UDP connect %s failed: %s", target_text.c_str(), WsaErrorText(WSAGetLastError()).c_str());
                closesocket(upstream);
                return;
            }

            Session session;
            session.peer = peer;
            session.last_active = Clock::now();
            sessions.emplace(upstream, session);
            active_sessions.store(static_cast<uint64_t>(sessions.size()), std::memory_order_relaxed);
            SLB_LOG_DEBUG("UDP new session %s -> %s", SockaddrToText(peer).c_str(), target_text.c_str());
        } else {
            sessions[upstream].last_active = Clock::now();
        }

        const int sent = send(upstream, receive_buffer.data(), received, 0);
        if (sent == SOCKET_ERROR) {
            const int code = WSAGetLastError();
            SLB_LOG_DEBUG("UDP forward to %s failed: %s", target_text.c_str(), WsaErrorText(code).c_str());
            CloseSession(upstream);
            return;
        }
        bytes_forwarded.fetch_add(static_cast<uint64_t>(received), std::memory_order_relaxed);
        datagrams_forwarded.fetch_add(1, std::memory_order_relaxed);
    }

    void HandleUpstreamDatagram(SOCKET upstream) {
        const auto it = sessions.find(upstream);
        if (it == sessions.end()) return;

        const int received = recv(upstream, receive_buffer.data(), static_cast<int>(receive_buffer.size()), 0);
        if (received < 0) {
            const int code = WSAGetLastError();
            if (code != WSAEWOULDBLOCK && code != WSAEINTR) {
                SLB_LOG_DEBUG("UDP upstream recv failed: %s", WsaErrorText(code).c_str());
                CloseSession(upstream);
            }
            return;
        }
        // A zero-length UDP reply is a complete datagram.
        const sockaddr_in peer = it->second.peer;
        const int sent = sendto(listen_socket, receive_buffer.data(), received, 0,
                                reinterpret_cast<const sockaddr*>(&peer), sizeof(peer));
        if (sent == SOCKET_ERROR) {
            SLB_LOG_DEBUG("UDP reply to %s failed: %s", SockaddrToText(peer).c_str(), WsaErrorText(WSAGetLastError()).c_str());
            return;
        }
        it->second.last_active = Clock::now();
        bytes_forwarded.fetch_add(static_cast<uint64_t>(received), std::memory_order_relaxed);
        datagrams_forwarded.fetch_add(1, std::memory_order_relaxed);
    }

    void ReapIdleSessions() {
        const auto now = Clock::now();
        for (auto it = sessions.begin(); it != sessions.end();) {
            if (now - it->second.last_active >= std::chrono::seconds(options.idle_timeout_sec)) {
                closesocket(it->first);
                it = sessions.erase(it);
            } else {
                ++it;
            }
        }
        active_sessions.store(static_cast<uint64_t>(sessions.size()), std::memory_order_relaxed);
    }

    void Loop() {
        auto next_reap = Clock::now();
        while (!stop.load()) {
            fd_set read_set;
            FD_ZERO(&read_set);
            FD_SET(listen_socket, &read_set);
            for (const auto& entry : sessions) FD_SET(entry.first, &read_set);
            timeval timeout{0, 200 * 1000};
            const int selected = select(0, &read_set, nullptr, nullptr, &timeout);
            if (selected == SOCKET_ERROR) {
                const int code = WSAGetLastError();
                if (code != WSAEINTR && !stop.load()) {
                    SLB_LOG_WARN("UDP select failed: %s", WsaErrorText(code).c_str());
                    std::this_thread::sleep_for(std::chrono::milliseconds(50));
                }
                continue;
            }
            if (selected > 0) {
                // Winsock returns a compact array of ready sockets independent of the session map.
                for (u_int i = 0; i < read_set.fd_count; ++i) {
                    const SOCKET ready = read_set.fd_array[i];
                    if (ready == listen_socket) HandleIncomingDatagram();
                    else HandleUpstreamDatagram(ready);
                }
            }
            const auto now = Clock::now();
            if (now >= next_reap) {
                ReapIdleSessions();
                next_reap = now + std::chrono::milliseconds(200);
            }
        }
    }
};

UdpBridge::UdpBridge(UdpBridgeOptions options) : impl_(std::make_unique<Impl>(std::move(options))) {}
UdpBridge::~UdpBridge() { impl_->Stop(); }

bool UdpBridge::Start(std::string& error) { return impl_->Start(error); }
void UdpBridge::Stop() { impl_->Stop(); }
uint16_t UdpBridge::BoundPort() const { return impl_->bound_port.load(); }
uint64_t UdpBridge::BytesForwarded() const { return impl_->bytes_forwarded.load(); }
uint64_t UdpBridge::DatagramsForwarded() const { return impl_->datagrams_forwarded.load(); }
uint64_t UdpBridge::ActiveSessions() const { return impl_->active_sessions.load(); }
std::string UdpBridge::ListenText() const { return impl_->listen_text; }
std::string UdpBridge::TargetText() const { return impl_->target_text; }

}  // namespace slb
