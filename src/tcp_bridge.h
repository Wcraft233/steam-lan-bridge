#pragma once

#include <cstdint>
#include <memory>
#include <string>

namespace slb {

struct TcpBridgeOptions {
    std::string listen_host = "0.0.0.0";
    uint16_t listen_port = 0;  // 0 is useful for tests and chooses an ephemeral port
    std::string target_host;
    uint16_t target_port = 0;
    uint32_t connect_timeout_ms = 3000;
};

class TcpBridge {
public:
    explicit TcpBridge(TcpBridgeOptions options);
    ~TcpBridge();

    TcpBridge(const TcpBridge&) = delete;
    TcpBridge& operator=(const TcpBridge&) = delete;

    bool Start(std::string& error);
    void Stop();

    uint16_t BoundPort() const;
    uint64_t BytesForwarded() const;
    uint64_t ActiveConnections() const;
    uint64_t AcceptedConnections() const;
    std::string ListenText() const;
    std::string TargetText() const;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace slb

