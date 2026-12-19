#include "detector.h"

#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <iphlpapi.h>
#include <tcpmib.h>
#include <udpmib.h>

#include <algorithm>
#include <utility>
#include <vector>

namespace slb {
namespace {

template <typename T>
void SortUnique(std::vector<T>& values) {
    std::sort(values.begin(), values.end());
    values.erase(std::unique(values.begin(), values.end()), values.end());
}

}  // namespace

SocketDetector::SocketDetector(std::vector<uint16_t> exclude_ports, uint16_t min_port, uint16_t max_port)
    : exclude_ports_(std::move(exclude_ports)), min_port_(min_port), max_port_(max_port) {
    SortUnique(exclude_ports_);
}

bool SocketDetector::IsInteresting(uint16_t port) const {
    if (port < min_port_ || port > max_port_) return false;
    return !std::binary_search(exclude_ports_.begin(), exclude_ports_.end(), port);
}

DetectionSnapshot SocketDetector::Poll() const {
    DetectionSnapshot result;
    const DWORD pid = GetCurrentProcessId();

    DWORD tcp_size = 0;
    DWORD rc = GetExtendedTcpTable(nullptr, &tcp_size, FALSE, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
    if (rc == ERROR_INSUFFICIENT_BUFFER && tcp_size > 0) {
        std::vector<BYTE> buffer(tcp_size);
        rc = GetExtendedTcpTable(buffer.data(), &tcp_size, FALSE, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
        if (rc == NO_ERROR) {
            const auto* table = reinterpret_cast<const MIB_TCPTABLE_OWNER_PID*>(buffer.data());
            for (DWORD i = 0; i < table->dwNumEntries; ++i) {
                const MIB_TCPROW_OWNER_PID& row = table->table[i];
                if (row.dwOwningPid != pid) continue;
                const uint16_t local_port = ntohs(static_cast<u_short>(row.dwLocalPort));
                if (!IsInteresting(local_port)) continue;
                if (row.dwState == MIB_TCP_STATE_LISTEN) {
                    result.tcp_listeners.push_back(local_port);
                } else {
                    ++result.tcp_other_connections;
                }
            }
        }
    }

    DWORD udp_size = 0;
    rc = GetExtendedUdpTable(nullptr, &udp_size, FALSE, AF_INET, UDP_TABLE_OWNER_PID, 0);
    if (rc == ERROR_INSUFFICIENT_BUFFER && udp_size > 0) {
        std::vector<BYTE> buffer(udp_size);
        rc = GetExtendedUdpTable(buffer.data(), &udp_size, FALSE, AF_INET, UDP_TABLE_OWNER_PID, 0);
        if (rc == NO_ERROR) {
            const auto* table = reinterpret_cast<const MIB_UDPTABLE_OWNER_PID*>(buffer.data());
            for (DWORD i = 0; i < table->dwNumEntries; ++i) {
                const MIB_UDPROW_OWNER_PID& row = table->table[i];
                if (row.dwOwningPid != pid) continue;
                const uint16_t local_port = ntohs(static_cast<u_short>(row.dwLocalPort));
                if (IsInteresting(local_port)) result.udp_ports.push_back(local_port);
            }
        }
    }

    SortUnique(result.tcp_listeners);
    SortUnique(result.udp_ports);
    return result;
}

}  // namespace slb
