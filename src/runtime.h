#pragma once

#include "config.h"
#include "detector.h"

#include <atomic>
#include <chrono>
#include <memory>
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
    void StatusLoop();
    std::string BuildStatus(const DetectionSnapshot& snapshot) const;
    void WriteStatusFile(const DetectionSnapshot& snapshot);

    BridgeConfig config_;
    std::unique_ptr<SocketDetector> detector_;
    std::unique_ptr<TcpBridge> tcp_bridge_;
    std::unique_ptr<UdpBridge> udp_bridge_;
    std::unique_ptr<SteamSnsAdapter> sns_adapter_;
    uint16_t sns_host_port_ = 0;
    std::atomic<bool> running_{false};
    std::atomic<bool> status_stop_{false};
    std::thread status_thread_;
    std::chrono::steady_clock::time_point started_at_;
    std::string local_ipv4_;
    bool wsa_started_ = false;
};

}  // namespace slb
