// Exercise the SDK-facing function signatures and the real socket workers in
// two isolated processes. Only this test TU needs the private adapter types.
#include "steam_sns_adapter.cpp"

#include <iostream>
#include <stdexcept>

namespace slb {

namespace {
void Check(bool ok, const char* step) {
    if (!ok) throw std::runtime_error(step);
}

template<typename F>
void Await(F ready, const char* step) {
    const auto end = std::chrono::steady_clock::now() + std::chrono::seconds(6);
    while (!ready()) {
        Check(std::chrono::steady_clock::now() < end, step);
        std::this_thread::sleep_for(std::chrono::milliseconds(5));
    }
}

char host_id[] = "test-host";
char join_id[] = "test-join";

int32_t __stdcall ToString(void* id, char* text, int32_t* size) {
    const int32_t bytes = static_cast<int32_t>(std::strlen(static_cast<char*>(id)) + 1);
    if (*size < bytes) return eos::kInvalidParameters;
    std::memcpy(text, id, bytes);
    *size = bytes;
    return eos::kSuccess;
}

void* __stdcall FromString(const char* text) {
    if (std::strcmp(text, host_id) == 0) return host_id;
    return std::strcmp(text, join_id) == 0 ? join_id : nullptr;
}
}  // namespace

struct TunnelPeerTest {
    using Impl = SteamSnsAdapter::Impl;
    SteamSnsAdapter adapter;
    Impl& api = *adapter.impl_;
    static constexpr uint64_t host_steam = 0x100000003ULL;
    static constexpr uint64_t join_steam = 0x200000003ULL;
    static constexpr uint8_t channel = 37;
    static constexpr int virtual_port = 19;
    static constexpr uint32_t request = 0x12005678;
    static constexpr uint32_t reply = 0x804200AB;

    // Call the Steam entry points as a Windows SDK consumer would.
    template<typename Signature, typename Callback>
    static Signature Steam(Callback fn) { return reinterpret_cast<Signature>(fn); }

    void Mesh(const std::string& role, uint16_t port) {
        constexpr uint64_t other = 0x300000003ULL;
        constexpr int control = 12;
        const bool host = role == "mesh-host";
        const uint64_t self = host ? host_steam : role == "mesh-a" ? join_steam : other;
        Impl::current = &api;
        api.running.store(true);
        api.options.host = host;
        api.options.listen_host = api.options.suggested_host = "127.0.0.1";
        api.options.suggested_port = port;
        api.local_steam_id.store(self);
        auto send = [&](uint64_t to, int lane, uint32_t value) {
            auto write = Steam<Impl::FnLegacySendP2PPacket>(&Impl::HookLegacySendP2PPacket);
            Check(write(&api, to, &value, sizeof(value), 2, lane), "mesh send");
        };
        auto receive = [&](uint64_t from, int lane, uint32_t expected) {
            uint32_t value = 0, size = 0;
            uint64_t sender = 0;
            Await([&] { return api.LegacyRead(&value, sizeof(value), &size, &sender, lane); }, "mesh receive");
            Check(sender == from && size == sizeof(value) && value == expected, "mesh sender and payload");
        };
        auto accept = [&](uint64_t from) {
            auto allow = Steam<Impl::FnLegacyAcceptP2PSessionWithUser>(&Impl::HookLegacyAcceptP2PSessionWithUser);
            Await([&] { return allow(&api, from); }, "mesh accept");
        };
        if (host) {
            std::string error;
            Check(api.StartServer(port, error), "mesh listen");
            std::cout << "READY" << std::endl;
            accept(join_steam);
            receive(join_steam, control, 1);
            send(join_steam, control, 3);
            // A sends its first packet while B still awaits host acceptance.
            receive(join_steam, control, 8);
            accept(other);
            receive(other, control + 1, 2);
            send(other, control, 3);
            receive(join_steam, control, 4);
            send(join_steam, control, 7);
            receive(other, control + 1, 5);
            Check(!api.LegacyIsAvailable(nullptr, channel) && !api.LegacyIsAvailable(nullptr, channel + 1),
                  "host must not consume guest traffic");
            send(other, control, 6);
            Await([&] { return adapter.ConnectionCount() == 0; }, "all guests left");
        } else {
            const bool first = self == join_steam;
            send(host_steam, first ? control : control + 1, first ? 1 : 2);
            receive(host_steam, control, 3);
            if (first) {
                send(other, channel, request);
                send(host_steam, control, 8);
                send(other, channel + 1, reply);
                receive(other, channel, reply);
                Check(adapter.ConnectionCount() == 2, "host and peer active");
                auto close = Steam<Impl::FnLegacyCloseP2PSessionWithUser>(&Impl::HookLegacyCloseP2PSessionWithUser);
                Check(close(&api, other), "close virtual session");
                send(host_steam, control, 4);
                // Wait until the host reads the sentinel before leaving.
                receive(host_steam, control, 7);
            } else {
                Await([&] {
                    std::lock_guard lock(api.events_mutex);
                    return std::find(api.pending_legacy_requests.begin(), api.pending_legacy_requests.end(), join_steam)
                        != api.pending_legacy_requests.end();
                }, "guest session request");
                Check(!api.LegacyIsAvailable(nullptr, channel), "guest traffic awaits game acceptance");
                accept(join_steam);
                Check(adapter.ConnectionCount() == 2, "accepted guest visible");
                receive(join_steam, channel + 1, reply);
                receive(join_steam, channel, request);
                send(join_steam, channel, reply);
                Await([&] { return !api.FindLegacyConnection(join_steam); }, "guest departure");
                Check(adapter.ConnectionCount() == 1, "host remains after guest departure");
                send(host_steam, control + 1, 5);
                receive(host_steam, control, 6);
            }
        }
        std::cout << role << " OK (" << sizeof(void*) * 8 << " bit)" << std::endl;
    }

    void Run(bool host, uint16_t port) {
        Impl::current = &api;
        api.running.store(true);
        api.options.host = host;
        api.options.listen_host = "127.0.0.1";
        api.options.suggested_host = "127.0.0.1";
        api.options.suggested_port = port;
        api.local_steam_id.store(host ? host_steam : join_steam);
        api.eos_user_id_to_string = ToString;
        api.eos_user_id_from_string = FromString;
        // Both peers start a local server and a lobby before choosing a remote match.
        api.options.role_triggers = RoleTriggers{{"Steam.AcceptConnection"}, {"Steam.ConnectP2P"}, {"Steam.CloseListenSocket"}};
        api.options.host = true;
        api.options.prompt_on_join = true;
        api.options.request_host_listen_port = [](uint16_t) { return false; };
        auto listen = Steam<Impl::FnCreateListenSocketP2P>(&Impl::HookCreateListenSocketP2P);
        auto close = Steam<Impl::FnCloseListenSocket>(&Impl::HookCloseListenSocket);
        const auto listener = listen(&api, virtual_port, 0, nullptr);
        Check(listener != 0, "virtual port");
        Steam<Impl::FnSteamCreateLobby>(&Impl::HookSteamCreateLobby)(&api, 0, 4);
        Check(!api.host_role_active.load() && !api.UseOriginalOutbound("Steam.ConnectP2P"), "premature host role");
        Check(api.host_prompt.Begin(true) == ui::HostPrompt::Action::Open, "initialization opened a prompt");
        api.host_prompt.Finish(false);
        Check(api.UseOriginalOutbound("Steam.SendP2PPacket") && api.UseOriginalOutbound("EOS.SendPacket"), "unselected traffic");
        uint32_t sns = 0;
        if (host) {
            std::string error;
            Check(api.StartServer(port, error), "listen");
            std::cout << "READY" << std::endl;
            Await([&] {
                std::lock_guard<std::mutex> lock(api.registry.mutex);
                if (api.registry.connections.empty()) return false;
                auto connection = api.registry.connections.begin()->second;
                std::lock_guard<std::mutex> state(connection->mutex);
                sns = connection->handle;
                return connection->state == k_ESteamNetworkingConnectionState_Connecting;
            }, "SNS request");
            Check(Steam<Impl::FnAcceptConnection>(&Impl::HookAcceptConnection)(&api, sns) == k_EResultOK, "SNS accept");
            Check(api.host_role_active.load() && api.UseOriginalOutbound("Steam.ConnectP2P"), "accepted host");
        } else {
            SteamNetworkingIdentity remote{};
            remote.m_eType = 1;
            remote.m_steamID64 = host_steam;
            api.joined_peer_key = "steam:" + std::to_string(host_steam);
            api.joined_target_host = "127.0.0.1";
            api.joined_target_port = port;
            sns = Steam<Impl::FnConnectP2P>(&Impl::HookConnectP2P)(&api, &remote, virtual_port, 0, nullptr);
            Check(sns != 0, "SNS connect");
        }
        Await([&] { return adapter.ConnectionCount() == 1; }, "SNS connected");
        SteamNetConnectionInfo_t info{};
        Check(Steam<Impl::FnGetConnectionInfo>(&Impl::HookGetConnectionInfo)(&api, sns, &info) &&
              info.m_eState == k_ESteamNetworkingConnectionState_Connected, "SNS connection info");
        auto send = [&](uint32_t value) {
            auto write = Steam<Impl::FnSendMessageToConnection>(&Impl::HookSendMessageToConnection);
            Check(write(&api, sns, &value, sizeof(value), k_nSteamNetworkingSend_Reliable, nullptr) == k_EResultOK, "SNS send");
        };
        auto read = [&](uint32_t expected) {
            SteamNetworkingMessage_t* packet = nullptr;
            auto receive = Steam<Impl::FnReceiveMessagesOnConnection>(&Impl::HookReceiveMessagesOnConnection);
            Await([&] { return receive(&api, sns, &packet, 1) == 1; }, "SNS receive");
            Check(packet->m_cbSize == sizeof(expected) && std::memcmp(packet->m_pData, &expected, sizeof(expected)) == 0, "SNS payload");
            packet->m_pfnRelease(packet);
        };
        if (!host) send(request);
        read(host ? request : reply);
        if (host) send(reply);
        std::cout << "Steam SNS OK" << std::endl;

        const auto secondary = listen(&api, virtual_port + 1, 0, nullptr);
        Check(close(&api, secondary) && api.host_role_active.load() == host, "secondary listener changed role");
        Check(close(&api, listener) && !api.host_role_active.load() && api.room_generation.load() == 1, "room reset");
        Check(!api.UseOriginalOutbound("Steam.ConnectP2P"), "join after leaving room");
        api.options.role_triggers = RoleTriggers{{"EOS.AcceptConnection"}, {"EOS.SendPacket"}, {}};
        Check(api.UseOriginalOutbound("Steam.ConnectP2P") && !api.UseOriginalOutbound("EOS.SendPacket"), "alternate trigger");
        api.options.role_triggers.reset();
        api.options.request_host_listen_port = {};
        api.options.prompt_on_join = false;
        api.options.host = host;
        api.host_role_active.store(host);

        const uint64_t peer = host ? join_steam : host_steam;
        const uint32_t data = host ? reply : request;
        const uint32_t expected = host ? request : reply;
        auto legacy_send = Steam<Impl::FnLegacySendP2PPacket>(&Impl::HookLegacySendP2PPacket);
        if (!host) {
            Check(legacy_send(&api, peer, &data, sizeof(data), 2, channel), "legacy send");
        } else {
            auto accept = Steam<Impl::FnLegacyAcceptP2PSessionWithUser>(&Impl::HookLegacyAcceptP2PSessionWithUser);
            Await([&] { return accept(&api, peer); }, "legacy accept");
        }
        uint32_t value = 0, size = 0;
        uint64_t sender = 0;
        auto legacy_read = Steam<Impl::FnLegacyReadP2PPacket>(&Impl::HookLegacyReadP2PPacket);
        Await([&] { return legacy_read(&api, &value, sizeof(value), &size, &sender, channel); }, "legacy receive");
        Check(sender == peer && size == sizeof(value) && value == expected, "legacy identity and data");
        if (host) Check(legacy_send(&api, peer, &data, sizeof(data), 2, channel), "legacy reply");
        std::cout << "Steam legacy OK" << std::endl;

        eos::EosSocketId socket{1, "test-socket", {}};
        void* local = host ? host_id : join_id;
        void* remote = host ? join_id : host_id;
        eos::EosSendPacketOptions packet{3, local, remote, &socket, channel, sizeof(data), &data, 1, 2, 0};
        if (host) {
            eos::EosAcceptConnectionOptions accept{1, local, remote, &socket};
            Await([&] { return Impl::HookEosAcceptConnection(nullptr, &accept) == eos::kSuccess; }, "EOS accept");
        } else {
            Check(Impl::HookEosSendPacket(nullptr, &packet) == eos::kSuccess, "EOS send");
        }
        eos::EosReceivePacketOptions opts{2, local, sizeof(value), &channel};
        eos::EosSocketId incoming{};
        uint8_t actual_channel = 0;
        void* actual_id = nullptr;
        value = size = 0;
        Await([&] {
            return Impl::HookEosReceivePacket(nullptr, &opts, &actual_id, &incoming, &actual_channel, &value, &size) == eos::kSuccess;
        }, "EOS receive");
        Check(actual_id == remote && actual_channel == channel && Impl::EosSocketEquals(socket, incoming) &&
              size == sizeof(value) && value == expected && adapter.ConnectionCount() == 3, "EOS identity and data");
        if (host) {
            Check(Impl::HookEosSendPacket(nullptr, &packet) == eos::kSuccess, "EOS reply");
            read(reply);
        } else {
            send(reply);
        }
        std::cout << "EOS OK (" << sizeof(void*) * 8 << " bit)" << std::endl;
    }
};
}  // namespace slb

int main(int argc, char** argv) {
    WSADATA wsa{};
    if (argc != 3 || WSAStartup(MAKEWORD(2, 2), &wsa) != 0) return 2;
    int status = 0;
    try {
        const std::string role = argv[1];
        const auto port = static_cast<uint16_t>(std::stoi(argv[2]));
        if (role.starts_with("mesh-")) slb::TunnelPeerTest{}.Mesh(role, port);
        else slb::TunnelPeerTest{}.Run(role == "host", port);
    } catch (const std::exception& error) {
        std::cerr << "FAIL " << error.what() << std::endl;
        status = 1;
    }
    WSACleanup();
    return status;
}
