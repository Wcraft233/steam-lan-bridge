#pragma once

#include <cstdint>
#include <memory>
#include <string>

namespace slb {

struct UdpBridgeOptions {
    std::string listen_host = "0.0.0.0";
    uint16_t listen_port = 0;  // 0 chooses an ephemeral port (used by tests)
    std::string target_host;
    uint16_t target_port = 0;
    uint32_t idle_timeout_sec = 120;
    uint32_t max_sessions = 60;  // capped by the Windows FD_SETSIZE limit
};

class UdpBridge {
public:
    explicit UdpBridge(UdpBridgeOptions options);
    ~UdpBridge();

    UdpBridge(const UdpBridge&) = delete;
    UdpBridge& operator=(const UdpBridge&) = delete;

    bool Start(std::string& error);
    void Stop();

    uint16_t BoundPort() const;
    uint64_t BytesForwarded() const;
    uint64_t DatagramsForwarded() const;
    uint64_t ActiveSessions() const;
    std::string ListenText() const;
    std::string TargetText() const;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace slb

