#pragma once

#include "config.h"
#include "detector.h"

#include <atomic>
#include <chrono>
#include <memory>
#include <mutex>
#include <string>
#include <thread>

namespace slb {

class TcpBridge;
class UdpBridge;
class SteamSnsAdapter;

class BridgeRuntime {
public:
    BridgeRuntime();
    ~BridgeRuntime();

    BridgeRuntime(const BridgeRuntime&) = delete;
    BridgeRuntime& operator=(const BridgeRuntime&) = delete;

    bool Start(const BridgeConfig& config, std::string& error);
    void Stop();

private:
    void RefreshDetector();
    void StatusLoop();
    bool RequestHostListenPort(uint16_t port);
    void RememberJoinTarget(const std::string& host, uint16_t port);
    std::string BuildStatus(const DetectionSnapshot& snapshot) const;
    void WriteStatusFile(const DetectionSnapshot& snapshot);

    BridgeConfig config_;
    std::unique_ptr<SocketDetector> detector_;
    std::unique_ptr<TcpBridge> tcp_bridge_;
    std::unique_ptr<UdpBridge> udp_bridge_;
    std::unique_ptr<SteamSnsAdapter> sns_adapter_;
    uint16_t sns_host_port_ = 0;
    std::mutex pending_host_port_mutex_;
    uint16_t pending_host_listen_port_ = 0;
    std::atomic<bool> pending_host_listen_port_set_{false};
    std::mutex pending_join_mutex_;
    std::string pending_join_host_;
    uint16_t pending_join_port_ = 0;
    std::atomic<bool> pending_join_set_{false};
    std::atomic<bool> running_{false};
    std::atomic<bool> status_stop_{false};
    std::thread status_thread_;
    std::chrono::steady_clock::time_point started_at_;
    std::string local_ipv4_;
    bool wsa_started_ = false;
};

}  // namespace slb
