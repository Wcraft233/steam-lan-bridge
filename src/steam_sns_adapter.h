#pragma once

#include <cstdint>
#include <functional>
#include <memory>
#include <string>

namespace slb {

// Optional adapter that keeps the real Steam client for login/lobbies while
// carrying ISteamNetworkingSockets P2P connections through the same direct
// TCP tunnel that SteamLanBridge exposes. The current implementation targets
// x64 Steamworks games using the host-client topology.
class SteamSnsAdapter {
public:
    struct Options {
        bool host = false;
        uint16_t join_listen_port = 0;
        bool prompt_on_join = false;
        std::string suggested_host;
        uint16_t suggested_port = 0;
        std::string fallback_host;
        uint16_t fallback_port = 0;
        uint16_t host_listen_port = 0;
        std::function<bool(uint16_t)> request_host_listen_port;
        std::function<void(const std::string&, uint16_t)> remember_join_target;
        bool use_overlay_ui = false;
    };

    SteamSnsAdapter();
    ~SteamSnsAdapter();

    SteamSnsAdapter(const SteamSnsAdapter&) = delete;
    SteamSnsAdapter& operator=(const SteamSnsAdapter&) = delete;

    // Host mode binds a loopback tunnel server and returns its ephemeral port
    // in host_tunnel_port. Join mode connects to 127.0.0.1:join_listen_port
    // when the game calls ConnectP2P.
    bool Start(const Options& options, uint16_t& host_tunnel_port, std::string& error);
    void Stop();

    bool Running() const;
    uint64_t ConnectionCount() const;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace slb
