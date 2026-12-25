#include "tcp_bridge.h"

#include "config.h"
#include "log.h"
#include "net.h"

#include <atomic>
#include <chrono>
#include <list>
#include <thread>
#include <utility>

namespace slb {
namespace {

constexpr int kRelayBufferSize = 16 * 1024;

class ActiveCounter {
public:
    explicit ActiveCounter(std::atomic<uint64_t>& counter) : counter_(counter) {
        counter_.fetch_add(1, std::memory_order_relaxed);
    }
    ~ActiveCounter() { counter_.fetch_sub(1, std::memory_order_relaxed); }

private:
    std::atomic<uint64_t>& counter_;
};

}  // namespace

struct TcpBridge::Impl {
    explicit Impl(TcpBridgeOptions value) : options(std::move(value)) {}

    TcpBridgeOptions options;
    std::atomic<bool> stop{false};
    std::atomic<bool> started{false};
    std::atomic<uint16_t> bound_port{0};
    std::atomic<uint64_t> bytes_forwarded{0};
    std::atomic<uint64_t> active_connections{0};
    std::atomic<uint64_t> accepted_connections{0};
    SOCKET listen_socket = INVALID_SOCKET;
    std::string listen_text;
    std::string target_text;
    std::thread accept_thread;
    // Only the accept thread mutates this list until Stop joins it. Nodes stay
    // at a stable address while their thread publishes completion.
    struct Worker {
        std::atomic<bool> done{false};
        std::thread thread;

        Worker(Impl& bridge, SOCKET client, sockaddr_in peer)
            : thread([this, &bridge, client, peer] {
                  bridge.HandleClient(client, peer);
                  done.store(true);
              }) {}
        ~Worker() { thread.join(); }
    };
    std::list<Worker> workers;

    bool Start(std::string& error) {
        if (started.load()) {
            error = "TCP bridge already started";
            return false;
        }

        sockaddr_in listen_address{};
        if (!ResolveIPv4(options.listen_host, options.listen_port, listen_address, error)) return false;
        sockaddr_in target_address{};
        if (!ResolveIPv4(options.target_host, options.target_port, target_address, error)) return false;
        target_text = SockaddrToText(target_address);

        listen_socket = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        if (listen_socket == INVALID_SOCKET) {
            error = "socket(TCP) failed: " + WsaErrorText(WSAGetLastError());
            return false;
        }

        if (bind(listen_socket, reinterpret_cast<const sockaddr*>(&listen_address), sizeof(listen_address)) == SOCKET_ERROR) {
            error = "TCP bind " + options.listen_host + ":" + std::to_string(options.listen_port) +
                    " failed: " + WsaErrorText(WSAGetLastError());
            closesocket(listen_socket);
            listen_socket = INVALID_SOCKET;
            return false;
        }
        if (listen(listen_socket, SOMAXCONN) == SOCKET_ERROR) {
            error = "TCP listen failed: " + WsaErrorText(WSAGetLastError());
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

        stop.store(false);
        started.store(true);
        accept_thread = std::thread([this] { AcceptLoop(); });
        return true;
    }

    void Stop() {
        if (!started.exchange(false)) return;
        stop.store(true);
        if (accept_thread.joinable()) accept_thread.join();
        workers.clear();
        if (listen_socket != INVALID_SOCKET) {
            closesocket(listen_socket);
            listen_socket = INVALID_SOCKET;
        }
    }

    void AcceptLoop() {
        while (!stop.load()) {
            workers.remove_if([](const Worker& worker) { return worker.done.load(); });
            fd_set read_set;
            FD_ZERO(&read_set);
            FD_SET(listen_socket, &read_set);
            timeval timeout{0, 200 * 1000};
            const int selected = select(0, &read_set, nullptr, nullptr, &timeout);
            if (selected == SOCKET_ERROR) {
                const int code = WSAGetLastError();
                if (code != WSAEINTR && !stop.load()) {
                    SLB_LOG_WARN("TCP accept select failed: %s", WsaErrorText(code).c_str());
                    std::this_thread::sleep_for(std::chrono::milliseconds(50));
                }
                continue;
            }
            if (selected == 0 || !FD_ISSET(listen_socket, &read_set)) continue;

            sockaddr_in peer{};
            int peer_length = sizeof(peer);
            SOCKET client = accept(listen_socket, reinterpret_cast<sockaddr*>(&peer), &peer_length);
            if (client == INVALID_SOCKET) {
                if (!stop.load()) SLB_LOG_WARN("TCP accept failed: %s", WsaErrorText(WSAGetLastError()).c_str());
                continue;
            }
            if (stop.load()) {
                closesocket(client);
                break;
            }

            DWORD no_delay = 1;
            setsockopt(client, IPPROTO_TCP, TCP_NODELAY, reinterpret_cast<const char*>(&no_delay), sizeof(no_delay));
            accepted_connections.fetch_add(1, std::memory_order_relaxed);
            try {
                workers.emplace_back(*this, client, peer);
            } catch (...) {
                SLB_LOG_ERROR("TCP could not create worker thread; closing connection");
                closesocket(client);
            }
        }
    }

    void HandleClient(SOCKET client, const sockaddr_in& peer) {
        ActiveCounter active(active_connections);
        const std::string peer_text = SockaddrToText(peer);
        std::string error;

        sockaddr_in target{};
        if (!ResolveIPv4(options.target_host, options.target_port, target, error)) {
            SLB_LOG_WARN("TCP %s: %s", peer_text.c_str(), error.c_str());
            closesocket(client);
            return;
        }

        SOCKET upstream = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        if (upstream == INVALID_SOCKET) {
            SLB_LOG_WARN("TCP %s: socket failed: %s", peer_text.c_str(), WsaErrorText(WSAGetLastError()).c_str());
            closesocket(client);
            return;
        }

        if (!ConnectWithTimeout(upstream, target, options.connect_timeout_ms, stop, error)) {
            if (!stop.load()) SLB_LOG_WARN("TCP %s -> %s: %s", peer_text.c_str(), target_text.c_str(), error.c_str());
            closesocket(upstream);
            closesocket(client);
            return;
        }

        DWORD no_delay = 1;
        setsockopt(upstream, IPPROTO_TCP, TCP_NODELAY, reinterpret_cast<const char*>(&no_delay), sizeof(no_delay));
        SetSendTimeout(client, 3000);
        SetSendTimeout(upstream, 3000);
        SLB_LOG_DEBUG("TCP connected %s -> %s", peer_text.c_str(), target_text.c_str());

        char buffer[kRelayBufferSize];
        const auto relay = [&](SOCKET source, SOCKET destination, bool& reading) {
            const int received = recv(source, buffer, sizeof(buffer), 0);
            if (received == SOCKET_ERROR) return WSAGetLastError() == WSAEINTR;
            if (received == 0) {
                // Propagate EOF but keep reading replies from the opposite direction.
                reading = false;
                return shutdown(destination, SD_SEND) == 0;
            }
            if (SendAll(destination, buffer, received, stop, error, &bytes_forwarded)) return true;
            SLB_LOG_DEBUG("TCP relay send for %s failed: %s", peer_text.c_str(), error.c_str());
            return false;
        };
        bool read_client = true;
        bool read_upstream = true;
        while (!stop.load() && (read_client || read_upstream)) {
            fd_set read_set;
            FD_ZERO(&read_set);
            if (read_client) FD_SET(client, &read_set);
            if (read_upstream) FD_SET(upstream, &read_set);
            timeval timeout{0, 200 * 1000};
            const int selected = select(0, &read_set, nullptr, nullptr, &timeout);
            if (selected == SOCKET_ERROR) {
                const int code = WSAGetLastError();
                if (code == WSAEINTR) continue;
                SLB_LOG_DEBUG("TCP relay select failed for %s: %s", peer_text.c_str(), WsaErrorText(code).c_str());
                break;
            }
            if (selected == 0) continue;

            if (FD_ISSET(client, &read_set) && !relay(client, upstream, read_client)) break;
            if (FD_ISSET(upstream, &read_set) && !relay(upstream, client, read_upstream)) break;
        }

        SLB_LOG_DEBUG("TCP connection closed: %s", peer_text.c_str());
        closesocket(upstream);
        closesocket(client);
    }
};

TcpBridge::TcpBridge(TcpBridgeOptions options) : impl_(std::make_unique<Impl>(std::move(options))) {}
TcpBridge::~TcpBridge() { impl_->Stop(); }

bool TcpBridge::Start(std::string& error) { return impl_->Start(error); }
void TcpBridge::Stop() { impl_->Stop(); }
uint16_t TcpBridge::BoundPort() const { return impl_->bound_port.load(); }
uint64_t TcpBridge::BytesForwarded() const { return impl_->bytes_forwarded.load(); }
uint64_t TcpBridge::ActiveConnections() const { return impl_->active_connections.load(); }
uint64_t TcpBridge::AcceptedConnections() const { return impl_->accepted_connections.load(); }
std::string TcpBridge::ListenText() const { return impl_->listen_text; }
std::string TcpBridge::TargetText() const { return impl_->target_text; }

}  // namespace slb
