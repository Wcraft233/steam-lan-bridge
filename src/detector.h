#pragma once

#include <cstdint>
#include <vector>

namespace slb {

struct DetectionSnapshot {
    std::vector<uint16_t> tcp_listeners;
    std::vector<uint16_t> udp_ports;
    uint32_t tcp_other_connections = 0;

    bool TcpSeen() const { return !tcp_listeners.empty() || tcp_other_connections > 0; }
    bool UdpSeen() const { return !udp_ports.empty(); }
};

class SocketDetector {
public:
    SocketDetector(std::vector<uint16_t> exclude_ports, uint16_t min_port, uint16_t max_port);

    DetectionSnapshot Poll() const;

private:
    bool IsInteresting(uint16_t port) const;

    std::vector<uint16_t> exclude_ports_;
    uint16_t min_port_;
    uint16_t max_port_;
};

}  // namespace slb

