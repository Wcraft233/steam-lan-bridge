#pragma once

#include "role_triggers.h"

#include <cstdint>
#include <functional>
#include <memory>
#include <optional>
#include <string>

namespace slb {

// Carries Steam and EOS P2P sessions over the host's TCP tunnel.
class SteamSnsAdapter {
public:
    struct Options {
        bool host = false;
        bool prompt_on_join = false;
        std::optional<RoleTriggers> role_triggers;
        std::string suggested_host;
        uint16_t suggested_port = 0;
        std::string listen_host;
        uint16_t host_listen_port = 0;
        std::function<bool(uint16_t)> request_host_listen_port;
        std::function<void(const std::string&, uint16_t)> remember_join_target;
        bool use_overlay_ui = false;
        std::string shortcut;
    };

    SteamSnsAdapter();
    ~SteamSnsAdapter();

    SteamSnsAdapter(const SteamSnsAdapter&) = delete;
    SteamSnsAdapter& operator=(const SteamSnsAdapter&) = delete;

    bool Start(const Options& options, std::string& error);
    bool ChangeHostPort(uint16_t port, std::string& error);
    void OpenSettings();
    void Stop();

    bool Running() const;
    uint64_t ConnectionCount() const;
    unsigned NetworkWarnings(uint64_t now) const;

private:
    friend struct TunnelPeerTest;
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace slb
