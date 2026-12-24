#include "steam_sns_adapter.h"

#include "config.h"
#include "dpi.h"
#include "eos_p2p_compat.h"
#include "log.h"
#include "net.h"
#include "overlay_ui.h"
#include "steam_sns_compat.h"

#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <tlhelp32.h>
#include <MinHook.h>

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <deque>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <unordered_map>
#include <unordered_set>
#include <utility>
#include <vector>

namespace slb {

#if !defined(_M_X64)

struct SteamSnsAdapter::Impl {};
SteamSnsAdapter::SteamSnsAdapter() = default;
SteamSnsAdapter::~SteamSnsAdapter() = default;
bool SteamSnsAdapter::Start(const Options&, uint16_t&, std::string& error) {
    error = "Steam SNS adapter requires the x64 build";
    return false;
}
void SteamSnsAdapter::Stop() {}
bool SteamSnsAdapter::Running() const { return false; }
uint64_t SteamSnsAdapter::ConnectionCount() const { return 0; }

#else

namespace {

using namespace steam_sns;

constexpr uint32_t kFrameMagic = 0x534C424Eu;  // "SLBN"
constexpr uint32_t kFrameHello = 1;
constexpr uint32_t kFrameAccept = 2;
constexpr uint32_t kFrameData = 3;
constexpr uint32_t kFrameClose = 4;
constexpr uint32_t kFrameLegacyData = 5;
constexpr uint32_t kFrameEosData = 6;
constexpr uint32_t kMaxFramePayload = 8u * 1024u * 1024u;
constexpr int kLegacySlotCount = 8;
constexpr size_t kEosHelloUserIdBytes = 256;

struct FrameHeader {
    uint32_t magic;
    uint32_t type;
    uint32_t length;
};

std::string HexError(unsigned long code) {
    return "WSA " + std::to_string(code);
}

}  // namespace

struct SteamSnsAdapter::Impl {
    struct Message {
        std::vector<uint8_t> data;
        int64_t number = 0;
        int channel = 0;
    };

    struct Connection {
        uint32_t handle = 0;
        uint32_t listen_socket_handle = 0;
        uint32_t virtual_port = 0;
        bool inbound = false;
        ConnectionState state = k_ESteamNetworkingConnectionState_None;
        int64_t user_data = 0;
        std::string name;
        uint32_t poll_group = 0;
        SteamNetworkingIdentity remote_identity{};
        bool legacy = false;
        uint64_t steam_id_remote = 0;
        bool eos = false;
        std::string eos_local_user_id;
        std::string eos_remote_user_id;
        eos::EosSocketId eos_socket{};
        std::mutex mutex;
        std::deque<Message> inbound_messages;
        std::vector<Message> pending_outbound;
        int64_t next_message_number = 1;
        int64_t next_received_number = 1;
        SOCKET socket_handle = INVALID_SOCKET;
        std::mutex send_mutex;
        std::mutex socket_mutex;
        std::atomic<bool> socket_closed{false};
        bool local_closed = false;
    };

    struct ListenSocket {
        uint32_t handle = 0;
        int virtual_port = 0;
    };

    struct PollGroup {
        std::unordered_set<uint32_t> connections;
    };

    struct Registry {
        std::mutex mutex;
        std::unordered_map<uint32_t, std::shared_ptr<Connection>> connections;
        std::unordered_map<uint32_t, ListenSocket> listen_sockets;
        std::unordered_map<uint32_t, PollGroup> poll_groups;
    };

    using FnCreateListenSocketP2P = uint32_t(__fastcall*)(void*, int, int, const void*);
    using FnConnectP2P = uint32_t(__fastcall*)(void*, const SteamNetworkingIdentity*, int, int, const void*);
    using FnAcceptConnection = int(__fastcall*)(void*, uint32_t);
    using FnCloseConnection = bool(__fastcall*)(void*, uint32_t, int, const char*, bool);
    using FnCloseListenSocket = bool(__fastcall*)(void*, uint32_t);
    using FnSetConnectionUserData = bool(__fastcall*)(void*, uint32_t, int64_t);
    using FnGetConnectionUserData = int64_t(__fastcall*)(void*, uint32_t);
    using FnSetConnectionName = void(__fastcall*)(void*, uint32_t, const char*);
    using FnGetConnectionName = bool(__fastcall*)(void*, uint32_t, char*, int);
    using FnSendMessageToConnection = int(__fastcall*)(void*, uint32_t, const void*, uint32_t, int, int64_t*);
    using FnSendMessages = void(__fastcall*)(void*, int, SteamNetworkingMessage_t* const*, int64_t*);
    using FnFlushMessagesOnConnection = int(__fastcall*)(void*, uint32_t);
    using FnReceiveMessagesOnConnection = int(__fastcall*)(void*, uint32_t, SteamNetworkingMessage_t**, int);
    using FnGetConnectionInfo = bool(__fastcall*)(void*, uint32_t, SteamNetConnectionInfo_t*);
    using FnGetConnectionRealTimeStatus = int(__fastcall*)(void*, uint32_t, SteamNetConnectionRealTimeStatus_t*, int,
                                                            SteamNetConnectionRealTimeLaneStatus_t*);
    using FnGetDetailedConnectionStatus = int(__fastcall*)(void*, uint32_t, char*, int);
    using FnGetListenSocketAddress = bool(__fastcall*)(void*, uint32_t, SteamNetworkingIPAddr*);
    using FnCreatePollGroup = uint32_t(__fastcall*)(void*);
    using FnDestroyPollGroup = bool(__fastcall*)(void*, uint32_t);
    using FnSetConnectionPollGroup = bool(__fastcall*)(void*, uint32_t, uint32_t);
    using FnReceiveMessagesOnPollGroup = int(__fastcall*)(void*, uint32_t, SteamNetworkingMessage_t**, int);
    using FnRunCallbacks = void(__fastcall*)(void*);
    using FnGetIdentity = bool(__fastcall*)(void*, SteamNetworkingIdentity*);

    using FnRegisterCallback = void(__fastcall*)(void*, int);
    using FnUnregisterCallback = void(__fastcall*)(void*);
    using FnSteamApiRunCallbacks = void(__fastcall*)();
    using FnSteamManualDispatchGetNextCallback = bool(__fastcall*)(int, void*);
    using FnSteamManualDispatchFreeLastCallback = void(__fastcall*)(int);
    using FnSteamCreateLobby = uint64_t(__fastcall*)(void*, int, int);

    using FnLegacySendP2PPacket = bool(__fastcall*)(void*, uint64_t, const void*, uint32_t, int, int);
    using FnLegacyIsP2PPacketAvailable = bool(__fastcall*)(void*, uint32_t*, int);
    using FnLegacyReadP2PPacket = bool(__fastcall*)(void*, void*, uint32_t, uint32_t*, uint64_t*, int);
    using FnLegacyAcceptP2PSessionWithUser = bool(__fastcall*)(void*, uint64_t);
    using FnLegacyCloseP2PSessionWithUser = bool(__fastcall*)(void*, uint64_t);
    using FnLegacyCloseP2PChannelWithUser = bool(__fastcall*)(void*, uint64_t, int);
    using FnLegacyGetP2PSessionState = bool(__fastcall*)(void*, uint64_t, void*);
    using FnLegacyAllowP2PPacketRelay = bool(__fastcall*)(void*, bool);

    using FnEosSendPacket = int32_t(__fastcall*)(void*, const eos::EosSendPacketOptions*);
    using FnEosGetNextReceivedPacketSize = int32_t(__fastcall*)(void*, const eos::EosGetNextReceivedPacketSizeOptions*, uint32_t*);
    using FnEosReceivePacket = int32_t(__fastcall*)(void*, const eos::EosReceivePacketOptions*, void**, eos::EosSocketId*,
                                                   uint8_t*, void*, uint32_t*);
    using FnEosAcceptConnection = int32_t(__fastcall*)(void*, const eos::EosAcceptConnectionOptions*);
    using FnEosCloseConnection = int32_t(__fastcall*)(void*, const eos::EosCloseConnectionOptions*);
    using FnEosCloseConnections = int32_t(__fastcall*)(void*, const eos::EosCloseConnectionsOptions*);
    using FnEosPlatformTick = void(__fastcall*)(void*);
    using FnEosAddNotifyRequest = uint64_t(__fastcall*)(
        void*, const eos::EosAddNotifyPeerConnectionRequestOptions*, void*, void*);
    using FnEosRemoveNotify = void(__fastcall*)(void*, uint64_t);
    using FnEosAddNotifyEstablished = uint64_t(__fastcall*)(
        void*, const eos::EosAddNotifyPeerConnectionEstablishedOptions*, void*, void*);
    using FnEosProductUserIdToString = int32_t(__fastcall*)(void*, char*, int32_t*);
    using FnEosProductUserIdFromString = void* (__fastcall*)(const char*);

    static Impl* current;

    Options options;
    std::atomic<bool> running{false};
    std::atomic<bool> stop{false};
    SOCKET listen_socket = INVALID_SOCKET;
    uint16_t host_port = 0;
    Registry registry;
    std::atomic<uint32_t> next_connection{0x534C0001u};
    std::atomic<uint32_t> next_listen_socket{0x534D0001u};
    std::atomic<uint32_t> next_poll_group{0x534E0001u};
    std::thread accept_thread;
    std::thread hook_thread;
    std::mutex workers_mutex;
    std::vector<std::thread> workers;

    void* real_interface = nullptr;
    void* original_vtable[kSlotCount]{};
    bool vtable_patched = false;
    void* legacy_interface = nullptr;
    void* legacy_original_vtable[kLegacySlotCount]{};
    bool legacy_vtable_patched = false;
    std::atomic<uint64_t> local_steam_id{0};
    HMODULE eos_module = nullptr;
    bool eos_hooks_installed = false;
    FnEosSendPacket eos_send_original = nullptr;
    FnEosGetNextReceivedPacketSize eos_get_size_original = nullptr;
    FnEosReceivePacket eos_receive_original = nullptr;
    FnEosAcceptConnection eos_accept_original = nullptr;
    FnEosCloseConnection eos_close_original = nullptr;
    FnEosCloseConnections eos_close_all_original = nullptr;
    FnEosPlatformTick eos_tick_original = nullptr;
    FnEosAddNotifyRequest eos_add_request_original = nullptr;
    FnEosRemoveNotify eos_remove_request_original = nullptr;
    FnEosAddNotifyEstablished eos_add_established_original = nullptr;
    FnEosRemoveNotify eos_remove_established_original = nullptr;
    FnEosProductUserIdToString eos_user_id_to_string = nullptr;
    FnEosProductUserIdFromString eos_user_id_from_string = nullptr;
    bool callback_hooks_installed = false;
    FnRegisterCallback register_callback_original = nullptr;
    FnUnregisterCallback unregister_callback_original = nullptr;
    FnSteamApiRunCallbacks steamapi_run_callbacks_original = nullptr;
    FnSteamManualDispatchGetNextCallback manual_get_next_original = nullptr;
    FnSteamManualDispatchFreeLastCallback manual_free_last_original = nullptr;
    std::atomic<bool> manual_synthetic_callback_active{false};
    uint64_t manual_legacy_steam_id = 0;
    bool steam_lobby_hook_installed = false;
    FnSteamCreateLobby steam_create_lobby_original = nullptr;
    std::atomic<bool> legacy_poll_logged{false};

    std::mutex game_callbacks_mutex;
    std::vector<void*> game_callbacks;
    std::vector<void*> legacy_callbacks;
    std::mutex events_mutex;
    std::deque<SteamNetConnectionStatusChangedCallback_t> pending_events;
    std::deque<uint64_t> pending_legacy_requests;
    std::deque<uint64_t> pending_manual_legacy_requests;
    struct EosRequestRegistration {
        uint64_t notification_id = 0;
        std::string local_user_id;
        eos::EosSocketId socket_filter{};
        bool has_socket_filter = false;
        void* client_data = nullptr;
        void* callback = nullptr;
    };
    struct EosEstablishedRegistration {
        uint64_t notification_id = 0;
        std::string local_user_id;
        eos::EosSocketId socket_filter{};
        bool has_socket_filter = false;
        void* client_data = nullptr;
        void* callback = nullptr;
    };
    struct EosPendingRequest {
        std::string remote_user_id;
        eos::EosSocketId socket{};
    };
    struct EosPendingEstablished {
        std::string local_user_id;
        std::string remote_user_id;
        eos::EosSocketId socket{};
    };
    std::vector<EosRequestRegistration> eos_request_registrations;
    std::vector<EosEstablishedRegistration> eos_established_registrations;
    std::deque<EosPendingRequest> pending_eos_requests;
    std::deque<EosPendingEstablished> pending_eos_established;
    std::mutex prompt_mutex;
    std::string last_prompt_host;
    uint16_t last_prompt_port = 0;
    std::atomic<bool> host_prompt_started{false};
    std::atomic<bool> host_forward_logged{false};
    std::mutex join_target_mutex;
    std::string joined_peer_key;
    std::string joined_target_host;
    uint16_t joined_target_port = 0;

    static std::string ConnectionPeerKey(const Connection& connection) {
        if (connection.legacy) {
            return connection.steam_id_remote != 0
                ? "legacy:" + std::to_string(connection.steam_id_remote)
                : std::string{};
        }
        if (connection.eos) return connection.eos_remote_user_id.empty() ? std::string{} : "eos:" + connection.eos_remote_user_id;
        if (connection.remote_identity.m_eType == 1 && connection.remote_identity.m_steamID64 != 0) {
            return "steam:" + std::to_string(connection.remote_identity.m_steamID64);
        }
        return {};
    }

    static std::string Printable(const std::string& value) {
        std::string out = value;
        for (char& c : out) {
            if (static_cast<unsigned char>(c) < 0x20) c = '?';
        }
        if (out.size() > 64) out.resize(64);
        return out;
    }

    static void FillConnectionInfo(const Connection& connection, SteamNetConnectionInfo_t& info) {
        std::memset(&info, 0, sizeof(info));
        info.m_identityRemote = connection.remote_identity;
        info.m_nUserData = connection.user_data;
        info.m_hListenSocket = connection.inbound ? connection.listen_socket_handle : k_HSteamListenSocket_Invalid;
        info.m_eState = connection.state;
        std::snprintf(info.m_szConnectionDescription, sizeof(info.m_szConnectionDescription),
                      "SteamLanBridge direct tunnel #%u", connection.handle);
    }

    static bool SendAllRaw(SOCKET socket_handle, const void* data, int length, const std::atomic<bool>& stop_flag) {
        std::string error;
        return slb::SendAll(socket_handle, static_cast<const char*>(data), length, stop_flag, error);
    }

    bool SendFrame(Connection& connection, uint32_t type, const void* data, uint32_t length) {
        std::lock_guard<std::mutex> send_lock(connection.send_mutex);
        SOCKET socket_handle;
        {
            std::lock_guard<std::mutex> socket_lock(connection.socket_mutex);
            socket_handle = connection.socket_handle;
        }
        if (socket_handle == INVALID_SOCKET) return false;

        FrameHeader header{htonl(kFrameMagic), htonl(type), htonl(length)};
        if (!SendAllRaw(socket_handle, &header, sizeof(header), stop)) return false;
        if (length > 0 && !SendAllRaw(socket_handle, data, static_cast<int>(length), stop)) return false;
        return true;
    }

    bool ReceiveExact(SOCKET socket_handle, void* data, size_t length) {
        uint8_t* destination = static_cast<uint8_t*>(data);
        size_t received_total = 0;
        while (received_total < length && !stop.load()) {
            fd_set read_set;
            FD_ZERO(&read_set);
            FD_SET(socket_handle, &read_set);
            timeval timeout{0, 200 * 1000};
            const int selected = select(0, &read_set, nullptr, nullptr, &timeout);
            if (selected == SOCKET_ERROR) {
                const int code = WSAGetLastError();
                if (code == WSAEINTR) continue;
                return false;
            }
            if (selected == 0) continue;
            const int received = recv(socket_handle, reinterpret_cast<char*>(destination + received_total),
                                      static_cast<int>(length - received_total), 0);
            if (received <= 0) return false;
            received_total += static_cast<size_t>(received);
        }
        return received_total == length;
    }

    bool ReceiveFrame(SOCKET socket_handle, uint32_t& type, std::vector<uint8_t>& payload) {
        FrameHeader header{};
        if (!ReceiveExact(socket_handle, &header, sizeof(header))) return false;
        if (ntohl(header.magic) != kFrameMagic) return false;
        const uint32_t length = ntohl(header.length);
        if (length > kMaxFramePayload) return false;
        type = ntohl(header.type);
        payload.resize(length);
        return length == 0 || ReceiveExact(socket_handle, payload.data(), length);
    }

    void SpawnWorker(std::thread worker) {
        std::lock_guard<std::mutex> lock(workers_mutex);
        workers.emplace_back(std::move(worker));
    }

    void CloseConnectionSocket(Connection& connection) {
        SOCKET socket_handle = INVALID_SOCKET;
        {
            std::lock_guard<std::mutex> lock(connection.socket_mutex);
            socket_handle = connection.socket_handle;
            connection.socket_handle = INVALID_SOCKET;
        }
        if (socket_handle != INVALID_SOCKET) {
            shutdown(socket_handle, SD_BOTH);
            closesocket(socket_handle);
            connection.socket_closed.store(true);
        }
    }

    std::shared_ptr<Connection> FindConnection(uint32_t handle) {
        std::lock_guard<std::mutex> lock(registry.mutex);
        const auto it = registry.connections.find(handle);
        return it == registry.connections.end() ? nullptr : it->second;
    }

    void SetState(const std::shared_ptr<Connection>& connection, ConnectionState new_state) {
        SteamNetConnectionStatusChangedCallback_t event{};
        ConnectionState old_state;
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            old_state = connection->state;
            if (old_state == new_state) return;
            connection->state = new_state;
            event.m_hConn = connection->handle;
            event.m_eOldState = old_state;
            FillConnectionInfo(*connection, event.m_info);
            if (new_state == k_ESteamNetworkingConnectionState_ClosedByPeer ||
                new_state == k_ESteamNetworkingConnectionState_ProblemDetectedLocally) {
                connection->pending_outbound.clear();
            }
        }
        if (!connection->legacy && !connection->eos) {
            std::lock_guard<std::mutex> lock(events_mutex);
            if (pending_events.size() >= 1024) pending_events.pop_front();
            pending_events.push_back(event);
        }
        SLB_LOG_INFO("%s connection %u: %d -> %d",
                     connection->eos ? "EOS P2P" : (connection->legacy ? "Steam legacy" : "Steam SNS"),
                     connection->handle, static_cast<int>(old_state), static_cast<int>(new_state));
        if (connection->eos && new_state == k_ESteamNetworkingConnectionState_Connected) {
            QueueEosEstablished(*connection);
        }
    }

    void FlushPending(const std::shared_ptr<Connection>& connection) {
        std::vector<Message> pending;
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            if (connection->state != k_ESteamNetworkingConnectionState_Connected) return;
            pending.swap(connection->pending_outbound);
        }
        for (const Message& message : pending) {
            bool sent = false;
            if (connection->legacy) {
                std::vector<uint8_t> payload(4 + message.data.size());
                const uint32_t channel = htonl(static_cast<uint32_t>(message.channel));
                std::memcpy(payload.data(), &channel, 4);
                if (!message.data.empty()) std::memcpy(payload.data() + 4, message.data.data(), message.data.size());
                sent = SendFrame(*connection, kFrameLegacyData, payload.data(), static_cast<uint32_t>(payload.size()));
            } else if (connection->eos) {
                std::vector<uint8_t> payload(1 + message.data.size());
                payload[0] = static_cast<uint8_t>(message.channel);
                if (!message.data.empty()) std::memcpy(payload.data() + 1, message.data.data(), message.data.size());
                sent = SendFrame(*connection, kFrameEosData, payload.data(), static_cast<uint32_t>(payload.size()));
            } else {
                sent = SendFrame(*connection, kFrameData, message.data.data(), static_cast<uint32_t>(message.data.size()));
            }
            if (!sent) {
                SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
                CloseConnectionSocket(*connection);
                return;
            }
        }
    }

    int SendData(const std::shared_ptr<Connection>& connection, const void* data, uint32_t length, int flags,
                 int64_t* out_number) {
        (void)flags;
        if (length > kMaxFramePayload || (length > 0 && data == nullptr)) return k_EResultInvalidParam;
        std::vector<uint8_t> bytes;
        if (length > 0) {
            bytes.assign(static_cast<const uint8_t*>(data), static_cast<const uint8_t*>(data) + length);
        }
        int64_t number = 0;
        bool connected = false;
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            number = connection->next_message_number++;
            if (out_number != nullptr) *out_number = number;
            if (connection->state == k_ESteamNetworkingConnectionState_Connected) {
                connected = true;
            } else if (connection->state == k_ESteamNetworkingConnectionState_Connecting) {
                connection->pending_outbound.push_back(Message{std::move(bytes), number});
                return k_EResultOK;
            } else {
                return k_EResultFail;
            }
        }
        if (connected && !SendFrame(*connection, kFrameData, bytes.data(), static_cast<uint32_t>(bytes.size()))) {
            SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
            CloseConnectionSocket(*connection);
            return k_EResultFail;
        }
        return k_EResultOK;
    }

    static void FreeMessageData(SteamNetworkingMessage_t* message) {
        if (message != nullptr && message->m_pData != nullptr) {
            std::free(message->m_pData);
            message->m_pData = nullptr;
        }
    }

    static void ReleaseMessage(SteamNetworkingMessage_t* message) {
        if (message == nullptr) return;
        if (message->m_pfnFreeData != nullptr) message->m_pfnFreeData(message);
        std::free(message);
    }

    SteamNetworkingMessage_t* AllocateMessage(const std::shared_ptr<Connection>& connection, const Message& stored) {
        const size_t size = stored.data.size();
        auto* message = static_cast<SteamNetworkingMessage_t*>(std::malloc(sizeof(SteamNetworkingMessage_t)));
        if (message == nullptr) return nullptr;
        std::memset(message, 0, sizeof(*message));
        void* payload = size > 0 ? std::malloc(size) : nullptr;
        if (size > 0 && payload == nullptr) {
            std::free(message);
            return nullptr;
        }
        if (size > 0) std::memcpy(payload, stored.data.data(), size);
        message->m_pData = payload;
        message->m_cbSize = static_cast<int32_t>(size);
        message->m_conn = connection->handle;
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            message->m_identityPeer = connection->remote_identity;
            message->m_nConnUserData = connection->user_data;
        }
        message->m_usecTimeReceived = std::chrono::duration_cast<std::chrono::microseconds>(
                                           std::chrono::steady_clock::now().time_since_epoch()).count();
        message->m_nMessageNumber = stored.number;
        message->m_pfnFreeData = &FreeMessageData;
        message->m_pfnRelease = &ReleaseMessage;
        message->m_nChannel = 0;
        message->m_nFlags = k_nSteamNetworkingSend_Reliable;
        return message;
    }

    int PopMessages(uint32_t handle, SteamNetworkingMessage_t** out_messages, int max_messages) {
        if (out_messages == nullptr || max_messages <= 0) return 0;
        std::shared_ptr<Connection> connection = FindConnection(handle);
        if (!connection) return 0;
        std::vector<Message> stored;
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            while (!connection->inbound_messages.empty() && static_cast<int>(stored.size()) < max_messages) {
                stored.push_back(std::move(connection->inbound_messages.front()));
                connection->inbound_messages.pop_front();
            }
        }
        int count = 0;
        for (; count < static_cast<int>(stored.size()); ++count) {
            SteamNetworkingMessage_t* message = AllocateMessage(connection, stored[count]);
            if (message == nullptr) break;
            out_messages[count] = message;
        }
        return count;
    }

    void ReaderLoop(const std::shared_ptr<Connection>& connection, SOCKET socket_handle) {
        while (!stop.load()) {
            uint32_t type = 0;
            std::vector<uint8_t> payload;
            if (!ReceiveFrame(socket_handle, type, payload)) break;
            if (type == kFrameData) {
                std::lock_guard<std::mutex> lock(connection->mutex);
                Message message;
                message.number = connection->next_received_number++;
                message.data = std::move(payload);
                connection->inbound_messages.push_back(std::move(message));
            } else if (type == kFrameLegacyData) {
                if (payload.size() < 4) break;
                uint32_t channel = 0;
                std::memcpy(&channel, payload.data(), 4);
                std::vector<uint8_t> data(payload.begin() + 4, payload.end());
                std::lock_guard<std::mutex> lock(connection->mutex);
                Message message;
                message.number = connection->next_received_number++;
                message.channel = static_cast<int>(ntohl(channel));
                message.data = std::move(data);
                connection->inbound_messages.push_back(std::move(message));
            } else if (type == kFrameEosData) {
                if (payload.empty()) break;
                std::vector<uint8_t> data(payload.begin() + 1, payload.end());
                std::lock_guard<std::mutex> lock(connection->mutex);
                Message message;
                message.number = connection->next_received_number++;
                message.channel = static_cast<int>(payload[0]);
                message.data = std::move(data);
                connection->inbound_messages.push_back(std::move(message));
            } else if (type == kFrameClose) {
                break;
            }
        }
        const ConnectionState state = [&] {
            std::lock_guard<std::mutex> lock(connection->mutex);
            return connection->state;
        }();
        if (state == k_ESteamNetworkingConnectionState_Connected ||
            state == k_ESteamNetworkingConnectionState_Connecting) {
            SetState(connection, k_ESteamNetworkingConnectionState_ClosedByPeer);
        }
        CloseConnectionSocket(*connection);
        SLB_LOG_INFO("%s connection %u closed (%s)",
                     connection->eos ? "EOS P2P" : (connection->legacy ? "Steam legacy" : "Steam SNS"),
                     connection->handle,
                     connection->inbound ? "inbound" : "outbound");
    }

    void InboundWorker(SOCKET socket_handle) {
        uint32_t type = 0;
        std::vector<uint8_t> hello;
        if (!ReceiveFrame(socket_handle, type, hello) || type != kFrameHello || hello.size() < 4) {
            closesocket(socket_handle);
            return;
        }
        uint32_t virtual_port_network = 0;
        std::memcpy(&virtual_port_network, hello.data(), 4);
        const int virtual_port = static_cast<int>(ntohl(virtual_port_network));
        SteamNetworkingIdentity remote_identity{};
        if (hello.size() >= 4 + sizeof(remote_identity)) {
            std::memcpy(&remote_identity, hello.data() + 4, sizeof(remote_identity));
        }
        const uint8_t hello_kind = hello.size() > 4 + sizeof(remote_identity)
            ? static_cast<uint8_t>(hello[4 + sizeof(remote_identity)])
            : 0;
        const bool legacy = hello_kind == 1;
        const bool eos_transport = hello_kind == 2;
        eos::EosSocketId eos_socket{};
        std::string eos_remote_user_id;
        if (eos_transport) {
            const size_t socket_offset = 4 + sizeof(remote_identity) + 1;
            if (hello.size() >= socket_offset + sizeof(eos_socket) + kEosHelloUserIdBytes) {
                std::memcpy(&eos_socket, hello.data() + socket_offset, sizeof(eos_socket));
                const char* id_begin = reinterpret_cast<const char*>(hello.data() + socket_offset + sizeof(eos_socket));
                size_t id_length = 0;
                while (id_length < kEosHelloUserIdBytes && id_begin[id_length] != '\0') ++id_length;
                eos_remote_user_id.assign(id_begin, id_length);
            }
        }

        uint32_t listen_handle = 0;
        if (!legacy && !eos_transport) {
            {
                std::lock_guard<std::mutex> lock(registry.mutex);
                for (const auto& entry : registry.listen_sockets) {
                    if (entry.second.virtual_port == virtual_port) {
                        listen_handle = entry.second.handle;
                        break;
                    }
                }
            }
            if (listen_handle == 0) {
                SLB_LOG_WARN("Steam SNS inbound requested unknown virtual port %d", virtual_port);
                closesocket(socket_handle);
                return;
            }
        }

        auto connection = std::make_shared<Connection>();
        connection->handle = next_connection.fetch_add(1);
        connection->listen_socket_handle = listen_handle;
        connection->virtual_port = static_cast<uint32_t>(virtual_port);
        connection->inbound = true;
        connection->remote_identity = remote_identity;
        connection->legacy = legacy;
        connection->steam_id_remote = remote_identity.m_steamID64;
        connection->eos = eos_transport;
        connection->eos_remote_user_id = eos_remote_user_id;
        connection->eos_socket = eos_socket;
        connection->socket_handle = socket_handle;
        {
            std::lock_guard<std::mutex> lock(registry.mutex);
            registry.connections.emplace(connection->handle, connection);
        }
        if (eos_transport) {
            SLB_LOG_INFO("EOS P2P inbound connection %u from %s socket %s", connection->handle,
                         eos_remote_user_id.c_str(), eos_socket.SocketName);
        } else if (legacy) {
            SLB_LOG_INFO("Steam legacy inbound connection %u from SteamID %llu", connection->handle,
                         static_cast<unsigned long long>(connection->steam_id_remote));
        } else {
            SLB_LOG_INFO("Steam SNS inbound connection %u on virtual port %d", connection->handle, virtual_port);
        }
        SetState(connection, k_ESteamNetworkingConnectionState_Connecting);
        if (legacy) QueueLegacySessionRequest(connection->steam_id_remote);
        if (eos_transport) QueueEosRequest(eos_remote_user_id, eos_socket);
        ReaderLoop(connection, socket_handle);
    }

    struct JoinPromptState {
        std::wstring host;
        std::wstring port;
        std::wstring join_host_default;
        std::wstring join_port_default;
        std::wstring host_port_default;
        bool accepted = false;
        bool host_mode = false;
        UINT dpi = 96;
        HFONT font = nullptr;
        const std::atomic<bool>* stop_flag = nullptr;
    };

    static void ApplyPromptMode(HWND window, JoinPromptState* state) {
        if (state == nullptr) return;
        SetWindowTextW(GetDlgItem(window, 1005),
                       state->host_mode ? L"主机监听端口（TCP）" : L"对方直连地址（IP 或域名）");
        ShowWindow(GetDlgItem(window, 1006), state->host_mode ? SW_HIDE : SW_SHOW);
        ShowWindow(GetDlgItem(window, 1002), state->host_mode ? SW_HIDE : SW_SHOW);
        SetWindowTextW(GetDlgItem(window, 1007),
                       state->host_mode ? L"填主机对外监听端口，范围 1–65535；朋友或 FRP 连接到这个端口。"
                                        : L"填主机的直连地址；跨公网时填 FRP 等端口映射后的域名或 IP 和端口。");
        SetWindowTextW(GetDlgItem(window, 1001),
                       state->host_mode ? state->host_port_default.c_str() : state->join_host_default.c_str());
        SetWindowTextW(GetDlgItem(window, 1002), state->host_mode ? L"" : state->join_port_default.c_str());
        SendDlgItemMessageW(window, 1004, CB_SETCURSEL, state->host_mode ? 0 : 1, 0);
        SetFocus(GetDlgItem(window, 1001));
        SendDlgItemMessageW(window, 1001, EM_SETSEL, 0, -1);
    }

    static std::wstring TrimWide(std::wstring text) {
        const wchar_t* whitespace = L" \t\r\n";
        const size_t first = text.find_first_not_of(whitespace);
        if (first == std::wstring::npos) return std::wstring();
        const size_t last = text.find_last_not_of(whitespace);
        return text.substr(first, last - first + 1);
    }

    static void LayoutPromptControls(HWND window, JoinPromptState* state) {
        if (state == nullptr) return;
        const auto place = [&](int id, int x, int y, int width, int height) {
            HWND control = GetDlgItem(window, id);
            if (control == nullptr) return;
            SetWindowPos(control, nullptr, dpi::Scale(x, state->dpi), dpi::Scale(y, state->dpi),
                         dpi::Scale(width, state->dpi), dpi::Scale(height, state->dpi),
                         SWP_NOZORDER | SWP_NOACTIVATE);
        };
        place(1003, 16, 14, 40, 20);
        place(1004, 60, 10, 150, 200);
        place(1005, 16, 46, 360, 20);
        place(1001, 16, 68, 360, 24);
        place(1006, 16, 108, 40, 20);
        place(1002, 60, 104, 100, 24);
        place(IDOK, 190, 102, 90, 28);
        place(IDCANCEL, 290, 102, 90, 28);
        place(1007, 16, 148, 364, 44);
    }

    static void UpdatePromptFont(HWND window, JoinPromptState* state) {
        if (state == nullptr) return;
        HFONT font = CreateFontW(-MulDiv(9, state->dpi, 72), 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE,
                                 DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                                 DEFAULT_PITCH, L"Microsoft YaHei UI");
        if (font == nullptr) font = static_cast<HFONT>(GetStockObject(DEFAULT_GUI_FONT));
        for (HWND child = GetWindow(window, GW_CHILD); child != nullptr; child = GetWindow(child, GW_HWNDNEXT)) {
            SendMessageW(child, WM_SETFONT, reinterpret_cast<WPARAM>(font), TRUE);
        }
        if (state->font != nullptr) DeleteObject(state->font);
        state->font = font != static_cast<HFONT>(GetStockObject(DEFAULT_GUI_FONT)) ? font : nullptr;
    }

    static LRESULT CALLBACK JoinPromptWindowProc(HWND window, UINT message, WPARAM w_param, LPARAM l_param) {
        auto* state = reinterpret_cast<JoinPromptState*>(GetWindowLongPtrW(window, GWLP_USERDATA));
        switch (message) {
            case WM_NCCREATE: {
                auto* create = reinterpret_cast<CREATESTRUCTW*>(l_param);
                SetWindowLongPtrW(window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(create->lpCreateParams));
                return TRUE;
            }
            case WM_CREATE: {
                auto* create = reinterpret_cast<CREATESTRUCTW*>(l_param);
                state = reinterpret_cast<JoinPromptState*>(create->lpCreateParams);
                if (state != nullptr) state->dpi = dpi::ForWindow(window);
                HINSTANCE instance = reinterpret_cast<HINSTANCE>(GetWindowLongPtrW(window, GWLP_HINSTANCE));
                const auto create_control = [&](DWORD ex_style, const wchar_t* class_name, const wchar_t* text,
                                                DWORD style, int x, int y, int width, int height, int id) -> HWND {
                    return CreateWindowExW(ex_style, class_name, text, WS_CHILD | WS_VISIBLE | style, x, y, width,
                                           height, window, reinterpret_cast<HMENU>(static_cast<INT_PTR>(id)), instance,
                                           nullptr);
                };
                const int host_id = 1001;
                const int port_id = 1002;
                create_control(0, L"STATIC", L"角色", 0, 16, 14, 40, 20, 1003);
                HWND role_combo = create_control(0, L"COMBOBOX", L"",
                                                WS_TABSTOP | CBS_DROPDOWNLIST | WS_VSCROLL, 60, 10, 150, 200, 1004);
                SendMessageW(role_combo, CB_ADDSTRING, 0, reinterpret_cast<LPARAM>(L"主机端"));
                SendMessageW(role_combo, CB_ADDSTRING, 0, reinterpret_cast<LPARAM>(L"加入端"));
                create_control(0, L"STATIC", L"对方直连地址（IP 或域名）", 0, 16, 46, 360, 20, 1005);
                HWND host_edit = create_control(WS_EX_CLIENTEDGE, L"EDIT", L"",
                                               WS_TABSTOP | ES_AUTOHSCROLL, 16, 68, 360, 24, host_id);
                HWND port_label = create_control(0, L"STATIC", L"端口", 0, 16, 108, 40, 20, 1006);
                HWND port_edit = create_control(WS_EX_CLIENTEDGE, L"EDIT", L"",
                                               WS_TABSTOP | ES_NUMBER | ES_AUTOHSCROLL, 60, 104, 100, 24, port_id);
                create_control(0, L"BUTTON", L"确定", WS_TABSTOP | BS_DEFPUSHBUTTON, 190, 102, 90, 28, IDOK);
                create_control(0, L"BUTTON", L"取消", WS_TABSTOP | BS_PUSHBUTTON, 290, 102, 90, 28, IDCANCEL);
                HWND hint_label = create_control(0, L"STATIC",
                               L"填主机的直连地址；跨公网时填 FRP 等端口映射后的域名或 IP 和端口。",
                               SS_LEFT, 16, 148, 364, 44, 1007);
                LayoutPromptControls(window, state);
                UpdatePromptFont(window, state);
                if (state != nullptr) {
                    ApplyPromptMode(window, state);
                }
                SetTimer(window, 1, 200, nullptr);
                return 0;
            }
            case WM_DPICHANGED: {
                if (state != nullptr) {
                    state->dpi = HIWORD(w_param);
                    const RECT* suggested = reinterpret_cast<const RECT*>(l_param);
                    SetWindowPos(window, nullptr, suggested->left, suggested->top,
                                 suggested->right - suggested->left, suggested->bottom - suggested->top,
                                 SWP_NOZORDER | SWP_NOACTIVATE);
                    LayoutPromptControls(window, state);
                    UpdatePromptFont(window, state);
                }
                return 0;
            }
            case WM_TIMER: {
                if (state != nullptr && state->stop_flag != nullptr && state->stop_flag->load()) {
                    DestroyWindow(window);
                }
                return 0;
            }
            case WM_COMMAND: {
                if (state == nullptr) return 0;
                if (LOWORD(w_param) == 1004 && HIWORD(w_param) == CBN_SELCHANGE) {
                    state->host_mode = SendDlgItemMessageW(window, 1004, CB_GETCURSEL, 0, 0) == 0;
                    ApplyPromptMode(window, state);
                    return 0;
                }
                if (LOWORD(w_param) == IDOK) {
                    constexpr int host_id = 1001;
                    constexpr int port_id = 1002;
                    wchar_t host_buffer[512]{};
                    wchar_t port_buffer[32]{};
                    GetDlgItemTextW(window, host_id, host_buffer, 512);
                    GetDlgItemTextW(window, port_id, port_buffer, 32);
                    std::wstring host = TrimWide(host_buffer);
                    std::wstring port = TrimWide(port_buffer);
                    if (state->host_mode) {
                        wchar_t* end = nullptr;
                        const unsigned long port_value = wcstoul(host.c_str(), &end, 10);
                        if (host.empty() || end == nullptr || *end != L'\0' || port_value < 1 || port_value > 65535) {
                            MessageBoxW(window, L"请填写主机监听端口，范围 1–65535。", L"SteamLanBridge",
                                        MB_OK | MB_ICONWARNING);
                            SetFocus(GetDlgItem(window, host_id));
                            return 0;
                        }
                        state->host = host;
                        state->port = host;
                        state->accepted = true;
                        DestroyWindow(window);
                        return 0;
                    }
                    wchar_t* end = nullptr;
                    const unsigned long port_value = wcstoul(port.c_str(), &end, 10);
                    const bool valid = !host.empty() && !port.empty() && end != nullptr && *end == L'\0' &&
                                       port_value >= 1 && port_value <= 65535;
                    if (!valid) {
                        MessageBoxW(window, L"请填写对方直连 IP 或域名，端口范围 1–65535。", L"SteamLanBridge",
                                    MB_OK | MB_ICONWARNING);
                        SetFocus(GetDlgItem(window, host.empty() ? host_id : port_id));
                        return 0;
                    }
                    state->host = host;
                    state->port = port;
                    state->accepted = true;
                    DestroyWindow(window);
                    return 0;
                }
                if (LOWORD(w_param) == IDCANCEL) {
                    DestroyWindow(window);
                    return 0;
                }
                return 0;
            }
            case WM_CLOSE:
                DestroyWindow(window);
                return 0;
            case WM_DESTROY:
                KillTimer(window, 1);
                if (state != nullptr && state->font != nullptr) {
                    DeleteObject(state->font);
                    state->font = nullptr;
                }
                PostQuitMessage(0);
                return 0;
            default:
                return DefWindowProcW(window, message, w_param, l_param);
        }
    }

    bool PromptForJoin(std::string& host, uint16_t& port) {
        std::lock_guard<std::mutex> prompt_lock(prompt_mutex);
        if (stop.load()) return false;
        const std::string initial_host = last_prompt_host.empty() ? options.suggested_host : last_prompt_host;
        const uint16_t initial_port = last_prompt_port != 0 ? last_prompt_port : options.suggested_port;

        if (options.use_overlay_ui) {
            overlay::PromptRequest request;
            request.kind = overlay::PromptKind::Join;
            request.join_host = initial_host;
            request.join_port = initial_port;
            request.host_port = options.host_listen_port != 0 ? options.host_listen_port : 30001;
            overlay::PromptResult result;
            const overlay::PromptStatus status = overlay::ShowPrompt(request, result, stop);
            if (status == overlay::PromptStatus::Accepted) {
                if (result.host_role) {
                    host_prompt_started.store(true);
                    if (options.request_host_listen_port && result.port != 0) {
                        options.request_host_listen_port(result.port);
                    }
                    SLB_LOG_INFO("user selected host role in overlay join prompt; listen port %u",
                                 static_cast<unsigned>(result.port));
                    return false;
                }
                host = result.host;
                port = result.port;
                last_prompt_host = host;
                last_prompt_port = port;
                if (options.remember_join_target) options.remember_join_target(host, port);
                SLB_LOG_INFO("Steam SNS join address entered via overlay: %s:%u", host.c_str(),
                             static_cast<unsigned>(port));
                return true;
            }
            if (status == overlay::PromptStatus::Cancelled) {
                SLB_LOG_INFO("Steam SNS join cancelled in overlay prompt");
                return false;
            }
        }

        JoinPromptState state;
        state.host = Utf8ToWide(initial_host);
        state.port = initial_port != 0 ? std::to_wstring(initial_port) : std::wstring();
        state.join_host_default = state.host;
        state.join_port_default = state.port;
        state.host_port_default = std::to_wstring(options.host_listen_port != 0 ? options.host_listen_port : 30001);
        state.stop_flag = &stop;

        HINSTANCE instance = GetModuleHandleW(nullptr);
        WNDCLASSW window_class{};
        window_class.style = CS_HREDRAW | CS_VREDRAW;
        window_class.lpfnWndProc = &Impl::JoinPromptWindowProc;
        window_class.hInstance = instance;
        window_class.hCursor = LoadCursorW(nullptr, IDC_ARROW);
        window_class.hbrBackground = reinterpret_cast<HBRUSH>(static_cast<INT_PTR>(COLOR_WINDOW + 1));
        window_class.lpszClassName = L"SteamLanBridgeJoinPrompt";
        RegisterClassW(&window_class);

        const DWORD style = WS_POPUP | WS_CAPTION | WS_SYSMENU;
        const DWORD ex_style = WS_EX_TOPMOST | WS_EX_CONTROLPARENT | WS_EX_DLGMODALFRAME;
        dpi::ThreadAwarenessScope awareness;
        HWND reference_window = GetForegroundWindow();
        const UINT initial_dpi = dpi::ForWindow(reference_window);
        RECT window_rect{0, 0, dpi::Scale(392, initial_dpi), dpi::Scale(214, initial_dpi)};
        AdjustWindowRectExForDpi(&window_rect, style, FALSE, ex_style, initial_dpi);
        const int width = window_rect.right - window_rect.left;
        const int height = window_rect.bottom - window_rect.top;
        RECT work_area{0, 0, GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN)};
        MONITORINFO monitor_info{sizeof(monitor_info)};
        HMONITOR monitor = MonitorFromWindow(reference_window, MONITOR_DEFAULTTOPRIMARY);
        if (GetMonitorInfoW(monitor, &monitor_info)) work_area = monitor_info.rcWork;
        const int x = work_area.left + (work_area.right - work_area.left - width) / 2;
        const int y = work_area.top + (work_area.bottom - work_area.top - height) / 2;
        HWND window = CreateWindowExW(ex_style, window_class.lpszClassName, L"SteamLanBridge 加入联机", style, x, y,
                                      width, height, nullptr, nullptr, instance, &state);
        if (window == nullptr) {
            SLB_LOG_WARN("Steam SNS join prompt window creation failed: %lu", GetLastError());
            return false;
        }
        ShowWindow(window, SW_SHOWNORMAL);
        UpdateWindow(window);
        SetForegroundWindow(window);
        SetFocus(GetDlgItem(window, 1001));
        SendDlgItemMessageW(window, 1001, EM_SETSEL, 0, -1);

        MSG message{};
        while (GetMessageW(&message, nullptr, 0, 0) > 0) {
            if (IsDialogMessageW(window, &message)) continue;
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
        if (!state.accepted) return false;
        if (state.host_mode) {
            host_prompt_started.store(true);
            const uint16_t host_port = static_cast<uint16_t>(wcstoul(state.host.c_str(), nullptr, 10));
            if (options.request_host_listen_port && host_port != 0) options.request_host_listen_port(host_port);
            SLB_LOG_INFO("user selected host role in join prompt; listen port %u", static_cast<unsigned>(host_port));
            return false;
        }
        host = WideToUtf8(state.host);
        port = static_cast<uint16_t>(wcstoul(state.port.c_str(), nullptr, 10));
        last_prompt_host = host;
        last_prompt_port = port;
        if (options.remember_join_target) options.remember_join_target(host, port);
        SLB_LOG_INFO("Steam SNS join address entered: %s:%u", host.c_str(), static_cast<unsigned>(port));
        return true;
    }

    bool PromptForHostPort(uint16_t& port) {
        std::lock_guard<std::mutex> prompt_lock(prompt_mutex);
        if (stop.load() || !options.request_host_listen_port) return false;
        JoinPromptState state;
        state.host_mode = true;
        state.join_host_default = Utf8ToWide(last_prompt_host.empty() ? options.suggested_host : last_prompt_host);
        state.join_port_default = last_prompt_port != 0
            ? std::to_wstring(last_prompt_port)
            : (options.suggested_port != 0 ? std::to_wstring(options.suggested_port) : std::wstring());
        state.host_port_default = std::to_wstring(options.host_listen_port != 0 ? options.host_listen_port : 30001);
        state.host = state.host_port_default;
        state.stop_flag = &stop;

        if (options.use_overlay_ui) {
            overlay::PromptRequest request;
            request.kind = overlay::PromptKind::Host;
            request.join_host = WideToUtf8(state.join_host_default);
            request.join_port = last_prompt_port != 0 ? last_prompt_port : options.suggested_port;
            request.host_port = options.host_listen_port != 0 ? options.host_listen_port : 30001;
            overlay::PromptResult result;
            const overlay::PromptStatus status = overlay::ShowPrompt(request, result, stop);
            if (status == overlay::PromptStatus::Accepted) {
                if (result.host_role) {
                    port = result.port;
                    SLB_LOG_INFO("Steam P2P host listen port entered via overlay: %u",
                                 static_cast<unsigned>(port));
                    return true;
                }
                if (!result.host.empty() && result.port != 0) {
                    last_prompt_host = result.host;
                    last_prompt_port = result.port;
                    if (options.remember_join_target) options.remember_join_target(result.host, result.port);
                }
                host_prompt_started.store(false);
                SLB_LOG_INFO("user selected join role in overlay host prompt; target saved");
                return false;
            }
            if (status == overlay::PromptStatus::Cancelled) {
                SLB_LOG_INFO("Steam P2P host settings cancelled in overlay prompt; keeping current listen port");
                return false;
            }
        }

        HINSTANCE instance = GetModuleHandleW(nullptr);
        WNDCLASSW window_class{};
        window_class.style = CS_HREDRAW | CS_VREDRAW;
        window_class.lpfnWndProc = &Impl::JoinPromptWindowProc;
        window_class.hInstance = instance;
        window_class.hCursor = LoadCursorW(nullptr, IDC_ARROW);
        window_class.hbrBackground = reinterpret_cast<HBRUSH>(static_cast<INT_PTR>(COLOR_WINDOW + 1));
        window_class.lpszClassName = L"SteamLanBridgeJoinPrompt";
        RegisterClassW(&window_class);

        const DWORD style = WS_POPUP | WS_CAPTION | WS_SYSMENU;
        const DWORD ex_style = WS_EX_TOPMOST | WS_EX_CONTROLPARENT | WS_EX_DLGMODALFRAME;
        dpi::ThreadAwarenessScope awareness;
        HWND reference_window = GetForegroundWindow();
        const UINT initial_dpi = dpi::ForWindow(reference_window);
        RECT window_rect{0, 0, dpi::Scale(392, initial_dpi), dpi::Scale(214, initial_dpi)};
        AdjustWindowRectExForDpi(&window_rect, style, FALSE, ex_style, initial_dpi);
        const int width = window_rect.right - window_rect.left;
        const int height = window_rect.bottom - window_rect.top;
        RECT work_area{0, 0, GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN)};
        MONITORINFO monitor_info{sizeof(monitor_info)};
        HMONITOR monitor = MonitorFromWindow(reference_window, MONITOR_DEFAULTTOPRIMARY);
        if (GetMonitorInfoW(monitor, &monitor_info)) work_area = monitor_info.rcWork;
        const int x = work_area.left + (work_area.right - work_area.left - width) / 2;
        const int y = work_area.top + (work_area.bottom - work_area.top - height) / 2;
        HWND window = CreateWindowExW(ex_style, window_class.lpszClassName, L"SteamLanBridge 主机设置", style, x, y,
                                      width, height, nullptr, nullptr, instance, &state);
        if (window == nullptr) {
            SLB_LOG_WARN("Steam host prompt window creation failed: %lu", GetLastError());
            return false;
        }
        ShowWindow(window, SW_SHOWNORMAL);
        UpdateWindow(window);
        SetForegroundWindow(window);
        SetFocus(GetDlgItem(window, 1001));
        SendDlgItemMessageW(window, 1001, EM_SETSEL, 0, -1);

        MSG message{};
        while (GetMessageW(&message, nullptr, 0, 0) > 0) {
            if (IsDialogMessageW(window, &message)) continue;
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
        if (!state.accepted) return false;
        if (!state.host_mode) {
            std::string join_host = WideToUtf8(state.host);
            const uint16_t join_port = static_cast<uint16_t>(wcstoul(state.port.c_str(), nullptr, 10));
            if (!join_host.empty() && join_port != 0) {
                last_prompt_host = join_host;
                last_prompt_port = join_port;
                if (options.remember_join_target) options.remember_join_target(join_host, join_port);
            }
            host_prompt_started.store(false);
            SLB_LOG_INFO("user selected join role in host prompt; target saved");
            return false;
        }
        port = static_cast<uint16_t>(wcstoul(state.port.c_str(), nullptr, 10));
        SLB_LOG_INFO("Steam P2P host listen port entered: %u", static_cast<unsigned>(port));
        return true;
    }

    void HostPromptWorker() {
        uint16_t port = 0;
        if (!PromptForHostPort(port)) {
            SLB_LOG_INFO("Steam P2P host settings cancelled; keeping current listen port");
            return;
        }
        if (!options.request_host_listen_port(port)) {
            SLB_LOG_WARN("could not request host listen port change");
        }
    }

    void OutboundWorker(std::shared_ptr<Connection> connection) {
        std::string target_host = "127.0.0.1";
        uint16_t target_port = options.join_listen_port;
        if (options.prompt_on_join) {
            const std::string peer_key = ConnectionPeerKey(*connection);
            std::lock_guard<std::mutex> join_lock(join_target_mutex);
            bool reused_target = false;
            if (!peer_key.empty() && peer_key == joined_peer_key && joined_target_port != 0) {
                target_host = joined_target_host;
                target_port = joined_target_port;
                reused_target = true;
                SLB_LOG_INFO("Steam SNS outbound connection %u reusing join target %s:%u", connection->handle,
                             target_host.c_str(), static_cast<unsigned>(target_port));
            }
            if (!reused_target) {
                if (!PromptForJoin(target_host, target_port)) {
                    SLB_LOG_INFO("Steam SNS join cancelled in address prompt");
                    SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
                    return;
                }
                if (!peer_key.empty()) {
                    joined_peer_key = peer_key;
                    joined_target_host = target_host;
                    joined_target_port = target_port;
                }
            }
        }
        sockaddr_in target{};
        std::string error;
        if (!ResolveIPv4(target_host, target_port, target, error)) {
            SLB_LOG_WARN("Steam SNS outbound resolve failed: %s", error.c_str());
            SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
            return;
        }
        SOCKET socket_handle = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        if (socket_handle == INVALID_SOCKET) {
            SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
            return;
        }
        if (!ConnectWithTimeout(socket_handle, target, 8000, stop, error)) {
            SLB_LOG_WARN("Steam SNS outbound connect failed: %s", error.c_str());
            closesocket(socket_handle);
            SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
            return;
        }
        DWORD no_delay = 1;
        setsockopt(socket_handle, IPPROTO_TCP, TCP_NODELAY, reinterpret_cast<const char*>(&no_delay), sizeof(no_delay));
        {
            std::lock_guard<std::mutex> lock(connection->socket_mutex);
            connection->socket_handle = socket_handle;
        }

        const size_t hello_extra = connection->legacy
            ? 1
            : (connection->eos ? 1 + sizeof(eos::EosSocketId) + kEosHelloUserIdBytes : 0);
        std::vector<uint8_t> hello(4 + sizeof(SteamNetworkingIdentity) + hello_extra);
        uint32_t virtual_port_network = htonl(connection->virtual_port);
        std::memcpy(hello.data(), &virtual_port_network, 4);
        SteamNetworkingIdentity local_identity{};
        const size_t kind_offset = 4 + sizeof(SteamNetworkingIdentity);
        if (connection->eos) {
            hello[kind_offset] = 2;
            std::memcpy(hello.data() + kind_offset + 1, &connection->eos_socket, sizeof(connection->eos_socket));
            const size_t id_offset = kind_offset + 1 + sizeof(connection->eos_socket);
            const size_t id_length = std::min(connection->eos_local_user_id.size(), kEosHelloUserIdBytes - 1);
            if (id_length > 0) std::memcpy(hello.data() + id_offset, connection->eos_local_user_id.data(), id_length);
        } else if (connection->legacy) {
            local_identity.m_eType = 1;
            local_identity.m_cbSize = 8;
            local_identity.m_steamID64 = GetLocalSteamId();
            hello[kind_offset] = 1;
        } else if (real_interface != nullptr && original_vtable[kSlotGetIdentity] != nullptr) {
            auto get_identity = reinterpret_cast<FnGetIdentity>(original_vtable[kSlotGetIdentity]);
            get_identity(real_interface, &local_identity);
        }
        std::memcpy(hello.data() + 4, &local_identity, sizeof(local_identity));
        if (!SendFrame(*connection, kFrameHello, hello.data(), static_cast<uint32_t>(hello.size()))) {
            SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
            CloseConnectionSocket(*connection);
            return;
        }

        uint32_t response_type = 0;
        std::vector<uint8_t> response;
        if (!ReceiveFrame(socket_handle, response_type, response) || response_type != kFrameAccept) {
            SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
            CloseConnectionSocket(*connection);
            return;
        }
        SLB_LOG_INFO("%s outbound connection %u connected through tunnel",
                     connection->eos ? "EOS P2P" : (connection->legacy ? "Steam legacy" : "Steam SNS"),
                     connection->handle);
        SetState(connection, k_ESteamNetworkingConnectionState_Connected);
        FlushPending(connection);
        ReaderLoop(connection, socket_handle);
    }

    bool LooksLikeSnsClient(SOCKET client) {
        const auto deadline = std::chrono::steady_clock::now() + std::chrono::milliseconds(750);
        while (!stop.load() && std::chrono::steady_clock::now() < deadline) {
            fd_set read_set;
            FD_ZERO(&read_set);
            FD_SET(client, &read_set);
            timeval timeout{0, 50 * 1000};
            const int selected = select(0, &read_set, nullptr, nullptr, &timeout);
            if (selected == SOCKET_ERROR) {
                const int code = WSAGetLastError();
                if (code == WSAEINTR) continue;
                return false;
            }
            if (selected == 0) continue;
            uint8_t magic_bytes[4]{};
            const int received = recv(client, reinterpret_cast<char*>(magic_bytes), 4, MSG_PEEK);
            if (received >= 4) {
                uint32_t magic = 0;
                std::memcpy(&magic, magic_bytes, sizeof(magic));
                return ntohl(magic) == kFrameMagic;
            }
            if (received <= 0) {
                const int code = received == SOCKET_ERROR ? WSAGetLastError() : 0;
                if (received == 0 || (code != WSAEWOULDBLOCK && code != WSAETIMEDOUT && code != WSAEINTR)) return false;
            }
        }
        return false;
    }

    void FallbackProxyWorker(SOCKET client) {
        if (options.fallback_host.empty() || options.fallback_port == 0) {
            closesocket(client);
            return;
        }
        sockaddr_in target{};
        std::string error;
        if (!ResolveIPv4(options.fallback_host, options.fallback_port, target, error)) {
            SLB_LOG_WARN("Steam SNS host fallback resolve failed: %s", error.c_str());
            closesocket(client);
            return;
        }
        SOCKET upstream = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        if (upstream == INVALID_SOCKET) {
            closesocket(client);
            return;
        }
        if (!ConnectWithTimeout(upstream, target, 8000, stop, error)) {
            if (!stop.load()) SLB_LOG_WARN("Steam SNS host fallback connect failed: %s", error.c_str());
            closesocket(upstream);
            closesocket(client);
            return;
        }
        DWORD no_delay = 1;
        setsockopt(upstream, IPPROTO_TCP, TCP_NODELAY, reinterpret_cast<const char*>(&no_delay), sizeof(no_delay));
        SetSendTimeout(client, 3000);
        SetSendTimeout(upstream, 3000);
        char buffer[16 * 1024];
        while (!stop.load()) {
            fd_set read_set;
            FD_ZERO(&read_set);
            FD_SET(client, &read_set);
            FD_SET(upstream, &read_set);
            timeval timeout{0, 200 * 1000};
            const int selected = select(0, &read_set, nullptr, nullptr, &timeout);
            if (selected == SOCKET_ERROR) {
                const int code = WSAGetLastError();
                if (code == WSAEINTR) continue;
                break;
            }
            if (selected == 0) continue;
            bool relay_ok = true;
            if (FD_ISSET(client, &read_set)) {
                const int received = recv(client, buffer, sizeof(buffer), 0);
                if (received <= 0) {
                    relay_ok = false;
                } else if (!SendAll(upstream, buffer, received, stop, error)) {
                    relay_ok = false;
                }
            }
            if (relay_ok && FD_ISSET(upstream, &read_set)) {
                const int received = recv(upstream, buffer, sizeof(buffer), 0);
                if (received <= 0) {
                    relay_ok = false;
                } else if (!SendAll(client, buffer, received, stop, error)) {
                    relay_ok = false;
                }
            }
            if (!relay_ok) break;
        }
        closesocket(upstream);
        closesocket(client);
    }

    void InboundDispatcher(SOCKET client) {
        if (LooksLikeSnsClient(client)) {
            InboundWorker(client);
        } else {
            SLB_LOG_DEBUG("Steam SNS host listener forwarding non-SNS connection to the game port");
            FallbackProxyWorker(client);
        }
    }

    void AcceptLoop() {
        while (!stop.load()) {
            fd_set read_set;
            FD_ZERO(&read_set);
            FD_SET(listen_socket, &read_set);
            timeval timeout{0, 200 * 1000};
            const int selected = select(0, &read_set, nullptr, nullptr, &timeout);
            if (selected <= 0) continue;
            SOCKET client = accept(listen_socket, nullptr, nullptr);
            if (client == INVALID_SOCKET) continue;
            DWORD no_delay = 1;
            setsockopt(client, IPPROTO_TCP, TCP_NODELAY, reinterpret_cast<const char*>(&no_delay), sizeof(no_delay));
            try {
                SpawnWorker(std::thread([this, client] { InboundDispatcher(client); }));
            } catch (...) {
                closesocket(client);
            }
        }
    }

    static void __fastcall HookSteamRegisterCallback(void* callback, int callback_id) {
        if (current != nullptr && callback != nullptr &&
            (callback_id == k_iSteamNetworkingSocketsCallbacks + 1 || callback_id == kLegacySessionRequestCallback)) {
            std::lock_guard<std::mutex> lock(current->game_callbacks_mutex);
            std::vector<void*>& callbacks =
                callback_id == kLegacySessionRequestCallback ? current->legacy_callbacks : current->game_callbacks;
            if (std::find(callbacks.begin(), callbacks.end(), callback) == callbacks.end()) {
                callbacks.push_back(callback);
            }
        }
        if (current != nullptr && current->register_callback_original != nullptr) {
            current->register_callback_original(callback, callback_id);
        }
    }

    static void __fastcall HookSteamUnregisterCallback(void* callback) {
        if (current != nullptr) {
            std::lock_guard<std::mutex> lock(current->game_callbacks_mutex);
            current->game_callbacks.erase(
                std::remove(current->game_callbacks.begin(), current->game_callbacks.end(), callback),
                current->game_callbacks.end());
            current->legacy_callbacks.erase(
                std::remove(current->legacy_callbacks.begin(), current->legacy_callbacks.end(), callback),
                current->legacy_callbacks.end());
            if (current->unregister_callback_original != nullptr) current->unregister_callback_original(callback);
        }
    }

    static void __fastcall HookSteamApiRunCallbacks() {
        if (current != nullptr) current->DispatchCallbacks();
        if (current != nullptr && current->steamapi_run_callbacks_original != nullptr) {
            current->steamapi_run_callbacks_original();
        }
    }

    static bool __fastcall HookSteamManualDispatchGetNextCallback(int pipe, void* message_pointer) {
        if (current == nullptr) return false;
        if (message_pointer != nullptr) {
            uint64_t steam_id = 0;
            {
                std::lock_guard<std::mutex> lock(current->events_mutex);
                if (!current->pending_manual_legacy_requests.empty()) {
                    steam_id = current->pending_manual_legacy_requests.front();
                    current->pending_manual_legacy_requests.pop_front();
                }
            }
            if (steam_id != 0) {
                struct ManualDispatchCallbackMsg {
                    int32_t steam_user;
                    int32_t callback_id;
                    uint8_t* parameter;
                    int32_t parameter_size;
                };
                auto* message = reinterpret_cast<ManualDispatchCallbackMsg*>(message_pointer);
                int32_t steam_user = 0;
                HMODULE steam_module = GetModuleHandleW(L"steam_api64.dll");
                if (steam_module != nullptr) {
                    using FnGetHSteamUser = int(__cdecl*)();
                    auto get_user = reinterpret_cast<FnGetHSteamUser>(
                        GetProcAddress(steam_module, "SteamAPI_GetHSteamUser"));
                    if (get_user != nullptr) steam_user = get_user();
                }
                current->manual_legacy_steam_id = steam_id;
                message->steam_user = steam_user;
                message->callback_id = kLegacySessionRequestCallback;
                message->parameter = reinterpret_cast<uint8_t*>(&current->manual_legacy_steam_id);
                message->parameter_size = static_cast<int32_t>(sizeof(uint64_t));
                current->manual_synthetic_callback_active.store(true);
                SLB_LOG_INFO("Steam manual dispatch: delivering P2PSessionRequest for %llu",
                             static_cast<unsigned long long>(steam_id));
                return true;
            }
        }
        return current->manual_get_next_original != nullptr
            ? current->manual_get_next_original(pipe, message_pointer)
            : false;
    }

    static void __fastcall HookSteamManualDispatchFreeLastCallback(int pipe) {
        if (current == nullptr) return;
        if (current->manual_synthetic_callback_active.exchange(false)) return;
        if (current->manual_free_last_original != nullptr) current->manual_free_last_original(pipe);
    }

    void DispatchCallbacks() {
        std::deque<SteamNetConnectionStatusChangedCallback_t> events;
        std::deque<uint64_t> legacy_events;
        std::deque<EosPendingRequest> eos_events;
        std::deque<EosPendingEstablished> eos_established_events;
        std::vector<EosRequestRegistration> request_registrations;
        std::vector<EosEstablishedRegistration> established_registrations;
        {
            std::lock_guard<std::mutex> lock(events_mutex);
            events.swap(pending_events);
            legacy_events.swap(pending_legacy_requests);
            eos_events.swap(pending_eos_requests);
            eos_established_events.swap(pending_eos_established);
            request_registrations = eos_request_registrations;
            established_registrations = eos_established_registrations;
        }

        std::vector<void*> callbacks;
        std::vector<void*> legacy_callback_list;
        {
            std::lock_guard<std::mutex> lock(game_callbacks_mutex);
            callbacks = game_callbacks;
            legacy_callback_list = legacy_callbacks;
        }

        for (SteamNetConnectionStatusChangedCallback_t& event : events) {
            for (void* callback : callbacks) {
                if (callback == nullptr) continue;
                // CCallbackBase's first virtual method is Run(void*). The game's
                // CCallback-derived object uses the same slot on x64.
                void** vtable = *reinterpret_cast<void***>(callback);
                using RunCallback = void(__fastcall*)(void*, void*);
                auto run = reinterpret_cast<RunCallback>(vtable[0]);
                run(callback, &event);
            }
        }
        for (uint64_t steam_id : legacy_events) {
            for (void* callback : legacy_callback_list) {
                if (callback == nullptr) continue;
                void** vtable = *reinterpret_cast<void***>(callback);
                using RunCallback = void(__fastcall*)(void*, void*);
                auto run = reinterpret_cast<RunCallback>(vtable[0]);
                run(callback, &steam_id);
            }
        }
        for (const EosPendingRequest& event : eos_events) {
            for (const EosRequestRegistration& registration : request_registrations) {
                if (registration.callback == nullptr) continue;
                if (registration.has_socket_filter && !EosSocketEquals(registration.socket_filter, event.socket)) continue;
                eos::EosIncomingConnectionRequestInfo info{};
                info.ClientData = registration.client_data;
                info.LocalUserId = EosUserIdFromString(registration.local_user_id);
                info.RemoteUserId = EosUserIdFromString(event.remote_user_id);
                info.SocketId = &event.socket;
                if (info.LocalUserId == nullptr || info.RemoteUserId == nullptr) continue;
                using EosRequestCallback = void(__fastcall*)(const eos::EosIncomingConnectionRequestInfo*);
                reinterpret_cast<EosRequestCallback>(registration.callback)(&info);
            }
        }
        for (const EosPendingEstablished& event : eos_established_events) {
            for (const EosEstablishedRegistration& registration : established_registrations) {
                if (registration.callback == nullptr) continue;
                if (!registration.local_user_id.empty() && !event.local_user_id.empty() &&
                    registration.local_user_id != event.local_user_id) continue;
                if (registration.has_socket_filter && !EosSocketEquals(registration.socket_filter, event.socket)) continue;
                eos::EosPeerConnectionEstablishedInfo info{};
                info.ClientData = registration.client_data;
                info.LocalUserId = EosUserIdFromString(event.local_user_id);
                info.RemoteUserId = EosUserIdFromString(event.remote_user_id);
                info.SocketId = &event.socket;
                info.ConnectionType = eos::kConnectionEstablishedNew;
                info.NetworkType = eos::kNetworkRelayed;
                if (info.LocalUserId == nullptr || info.RemoteUserId == nullptr) continue;
                using EosEstablishedCallback = void(__fastcall*)(const eos::EosPeerConnectionEstablishedInfo*);
                reinterpret_cast<EosEstablishedCallback>(registration.callback)(&info);
            }
        }
    }

    static int PatchModuleIat(HMODULE module, const char* import_name, void* replacement, void* expected_original) {
        auto* base = reinterpret_cast<uint8_t*>(module);
        auto* dos = reinterpret_cast<IMAGE_DOS_HEADER*>(base);
        if (dos->e_magic != IMAGE_DOS_SIGNATURE) return 0;
        auto* nt = reinterpret_cast<IMAGE_NT_HEADERS64*>(base + dos->e_lfanew);
        if (nt->Signature != IMAGE_NT_SIGNATURE) return 0;
        const IMAGE_DATA_DIRECTORY& directory = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
        if (directory.VirtualAddress == 0 || directory.Size == 0) return 0;
        auto* descriptor = reinterpret_cast<IMAGE_IMPORT_DESCRIPTOR*>(base + directory.VirtualAddress);
        int patched = 0;
        for (; descriptor->Name != 0; ++descriptor) {
            if (descriptor->OriginalFirstThunk == 0 || descriptor->FirstThunk == 0) continue;
            auto* name_thunk = reinterpret_cast<IMAGE_THUNK_DATA64*>(base + descriptor->OriginalFirstThunk);
            auto* iat_thunk = reinterpret_cast<IMAGE_THUNK_DATA64*>(base + descriptor->FirstThunk);
            for (; name_thunk->u1.AddressOfData != 0; ++name_thunk, ++iat_thunk) {
                if (IMAGE_SNAP_BY_ORDINAL64(name_thunk->u1.Ordinal)) continue;
                auto* by_name = reinterpret_cast<IMAGE_IMPORT_BY_NAME*>(
                    base + static_cast<DWORD>(name_thunk->u1.AddressOfData));
                if (by_name->Name == nullptr || std::strcmp(reinterpret_cast<const char*>(by_name->Name), import_name) != 0) continue;
                if (reinterpret_cast<void*>(iat_thunk->u1.Function) != expected_original) continue;
                DWORD old_protect = 0;
                if (VirtualProtect(&iat_thunk->u1.Function, sizeof(void*), PAGE_READWRITE, &old_protect)) {
                    iat_thunk->u1.Function = reinterpret_cast<ULONG_PTR>(replacement);
                    VirtualProtect(&iat_thunk->u1.Function, sizeof(void*), old_protect, &old_protect);
                    ++patched;
                }
            }
        }
        return patched;
    }

    int PatchAllModuleIats(const char* import_name, void* replacement, void* expected_original) {
        if (expected_original == nullptr) return 0;
        HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, GetCurrentProcessId());
        if (snapshot == INVALID_HANDLE_VALUE) return 0;
        MODULEENTRY32W entry{};
        entry.dwSize = sizeof(entry);
        int total = 0;
        if (Module32FirstW(snapshot, &entry)) {
            do {
                HMODULE module = reinterpret_cast<HMODULE>(entry.modBaseAddr);
                total += PatchModuleIat(module, import_name, replacement, expected_original);
            } while (Module32NextW(snapshot, &entry));
        }
        CloseHandle(snapshot);
        return total;
    }

    void InstallCallbackHooks(HMODULE steam_module) {
        if (callback_hooks_installed) return;
        FARPROC register_proc = GetProcAddress(steam_module, "SteamAPI_RegisterCallback");
        FARPROC unregister_proc = GetProcAddress(steam_module, "SteamAPI_UnregisterCallback");
        FARPROC run_callbacks_proc = GetProcAddress(steam_module, "SteamAPI_RunCallbacks");
        FARPROC manual_get_next_proc = GetProcAddress(steam_module, "SteamAPI_ManualDispatch_GetNextCallback");
        FARPROC manual_free_last_proc = GetProcAddress(steam_module, "SteamAPI_ManualDispatch_FreeLastCallback");
        register_callback_original = reinterpret_cast<FnRegisterCallback>(register_proc);
        unregister_callback_original = reinterpret_cast<FnUnregisterCallback>(unregister_proc);
        steamapi_run_callbacks_original = reinterpret_cast<FnSteamApiRunCallbacks>(run_callbacks_proc);
        int patched = 0;
        if (register_proc != nullptr) {
            patched += PatchAllModuleIats("SteamAPI_RegisterCallback", reinterpret_cast<void*>(&HookSteamRegisterCallback),
                                          reinterpret_cast<void*>(register_callback_original));
        }
        if (unregister_proc != nullptr) {
            patched += PatchAllModuleIats("SteamAPI_UnregisterCallback", reinterpret_cast<void*>(&HookSteamUnregisterCallback),
                                          reinterpret_cast<void*>(unregister_callback_original));
        }
        if (run_callbacks_proc != nullptr) {
            patched += PatchAllModuleIats("SteamAPI_RunCallbacks", reinterpret_cast<void*>(&HookSteamApiRunCallbacks),
                                          reinterpret_cast<void*>(steamapi_run_callbacks_original));
        }
        // Steamworks.NET (used by Facepunch and therefore PlateUp) reaches
        // these exports through CLR P/Invoke, so module IAT patching sees zero
        // entries. Hook the steam_api64.dll exports themselves.
        int hooked = 0;
        const MH_STATUS init_status = MH_Initialize();
        if (init_status != MH_OK && init_status != MH_ERROR_ALREADY_INITIALIZED) {
            SLB_LOG_WARN("MinHook initialize failed for Steam callbacks: %s", MH_StatusToString(init_status));
        } else {
            LPVOID original = nullptr;
            if (register_proc != nullptr &&
                MH_CreateHook(reinterpret_cast<LPVOID>(register_proc),
                              reinterpret_cast<LPVOID>(&HookSteamRegisterCallback), &original) == MH_OK) {
                register_callback_original = reinterpret_cast<FnRegisterCallback>(original);
                MH_EnableHook(reinterpret_cast<LPVOID>(register_proc));
                ++hooked;
            }
            if (unregister_proc != nullptr &&
                MH_CreateHook(reinterpret_cast<LPVOID>(unregister_proc),
                              reinterpret_cast<LPVOID>(&HookSteamUnregisterCallback), &original) == MH_OK) {
                unregister_callback_original = reinterpret_cast<FnUnregisterCallback>(original);
                MH_EnableHook(reinterpret_cast<LPVOID>(unregister_proc));
                ++hooked;
            }
            if (run_callbacks_proc != nullptr &&
                MH_CreateHook(reinterpret_cast<LPVOID>(run_callbacks_proc),
                              reinterpret_cast<LPVOID>(&HookSteamApiRunCallbacks), &original) == MH_OK) {
                steamapi_run_callbacks_original = reinterpret_cast<FnSteamApiRunCallbacks>(original);
                MH_EnableHook(reinterpret_cast<LPVOID>(run_callbacks_proc));
                ++hooked;
            }
            if (manual_get_next_proc != nullptr &&
                MH_CreateHook(reinterpret_cast<LPVOID>(manual_get_next_proc),
                              reinterpret_cast<LPVOID>(&HookSteamManualDispatchGetNextCallback), &original) == MH_OK) {
                manual_get_next_original = reinterpret_cast<FnSteamManualDispatchGetNextCallback>(original);
                MH_EnableHook(reinterpret_cast<LPVOID>(manual_get_next_proc));
                ++hooked;
            }
            if (manual_free_last_proc != nullptr &&
                MH_CreateHook(reinterpret_cast<LPVOID>(manual_free_last_proc),
                              reinterpret_cast<LPVOID>(&HookSteamManualDispatchFreeLastCallback), &original) == MH_OK) {
                manual_free_last_original = reinterpret_cast<FnSteamManualDispatchFreeLastCallback>(original);
                MH_EnableHook(reinterpret_cast<LPVOID>(manual_free_last_proc));
                ++hooked;
            }
        }
        callback_hooks_installed = true;
        SLB_LOG_INFO("Steam callback hooks: %d via MinHook, %d IAT entries patched", hooked, patched);
    }

    void InstallSteamLobbyHook(HMODULE module) {
        if (steam_lobby_hook_installed) return;
        const char* accessors[] = {
            "SteamAPI_SteamMatchmaking_v010", "SteamAPI_SteamMatchmaking_v009",
            "SteamAPI_SteamMatchmaking_v008", "SteamAPI_SteamMatchmaking",
        };
        void* interface_pointer = nullptr;
        const char* accessor_name = nullptr;
        using FnSteamMatchmakingAccessor = void* (__cdecl*)();
        for (const char* name : accessors) {
            FARPROC proc = GetProcAddress(module, name);
            if (proc == nullptr) continue;
            interface_pointer = reinterpret_cast<FnSteamMatchmakingAccessor>(proc)();
            if (interface_pointer != nullptr) {
                accessor_name = name;
                break;
            }
        }
        if (interface_pointer == nullptr) {
            steam_lobby_hook_installed = true;
            SLB_LOG_INFO("Steam Matchmaking interface not available; lobby hook skipped");
            return;
        }
        // steam_api64.dll reuses the same flat-API thunk address for several
        // interface methods (CreateLobby and RemoteStorage.FileExists both go
        // through vtable slot 13). Hooking the export would hijack all of them.
        void** vtable = *reinterpret_cast<void***>(interface_pointer);
        if (vtable == nullptr || vtable[13] == nullptr) {
            steam_lobby_hook_installed = true;
            SLB_LOG_INFO("Steam Matchmaking vtable has no CreateLobby slot; lobby hook skipped");
            return;
        }
        if (vtable[13] == reinterpret_cast<void*>(&HookSteamCreateLobby)) {
            steam_lobby_hook_installed = true;
            return;
        }
        steam_create_lobby_original = reinterpret_cast<FnSteamCreateLobby>(vtable[13]);
        DWORD old_protect = 0;
        if (!VirtualProtect(&vtable[13], sizeof(void*), PAGE_READWRITE, &old_protect)) {
            SLB_LOG_WARN("could not make Steam Matchmaking vtable writable: %lu", GetLastError());
            return;
        }
        vtable[13] = reinterpret_cast<void*>(&HookSteamCreateLobby);
        DWORD ignored_protect = 0;
        VirtualProtect(&vtable[13], sizeof(void*), old_protect, &ignored_protect);
        steam_lobby_hook_installed = true;
        SLB_LOG_INFO("Steam Matchmaking CreateLobby vtable patched via %s", accessor_name);
    }

    void InstallEosHooks(HMODULE module) {
        if (eos_hooks_installed || module == nullptr) return;
        eos_module = module;
        const auto proc = [&](const char* name) { return GetProcAddress(module, name); };
        eos_user_id_to_string = reinterpret_cast<FnEosProductUserIdToString>(proc("EOS_ProductUserId_ToString"));
        eos_user_id_from_string = reinterpret_cast<FnEosProductUserIdFromString>(proc("EOS_ProductUserId_FromString"));

        const MH_STATUS init_status = MH_Initialize();
        if (init_status != MH_OK && init_status != MH_ERROR_ALREADY_INITIALIZED) {
            SLB_LOG_WARN("MinHook initialize failed: %s", MH_StatusToString(init_status));
            return;
        }
        int hooked = 0;
        const auto hook = [&](const char* name, void* detour) -> void* {
            void* target = reinterpret_cast<void*>(proc(name));
            if (target == nullptr) return nullptr;
            LPVOID original = nullptr;
            const MH_STATUS status = MH_CreateHook(target, detour, &original);
            if (status != MH_OK) {
                SLB_LOG_WARN("MinHook create failed for %s: %s", name, MH_StatusToString(status));
                return nullptr;
            }
            ++hooked;
            return original;
        };
        eos_send_original = reinterpret_cast<FnEosSendPacket>(
            hook("EOS_P2P_SendPacket", reinterpret_cast<void*>(&HookEosSendPacket)));
        eos_get_size_original = reinterpret_cast<FnEosGetNextReceivedPacketSize>(
            hook("EOS_P2P_GetNextReceivedPacketSize", reinterpret_cast<void*>(&HookEosGetNextReceivedPacketSize)));
        eos_receive_original = reinterpret_cast<FnEosReceivePacket>(
            hook("EOS_P2P_ReceivePacket", reinterpret_cast<void*>(&HookEosReceivePacket)));
        eos_accept_original = reinterpret_cast<FnEosAcceptConnection>(
            hook("EOS_P2P_AcceptConnection", reinterpret_cast<void*>(&HookEosAcceptConnection)));
        eos_close_original = reinterpret_cast<FnEosCloseConnection>(
            hook("EOS_P2P_CloseConnection", reinterpret_cast<void*>(&HookEosCloseConnection)));
        eos_close_all_original = reinterpret_cast<FnEosCloseConnections>(
            hook("EOS_P2P_CloseConnections", reinterpret_cast<void*>(&HookEosCloseConnections)));
        eos_tick_original = reinterpret_cast<FnEosPlatformTick>(
            hook("EOS_Platform_Tick", reinterpret_cast<void*>(&HookEosPlatformTick)));
        eos_add_request_original = reinterpret_cast<FnEosAddNotifyRequest>(
            hook("EOS_P2P_AddNotifyPeerConnectionRequest", reinterpret_cast<void*>(&HookEosAddNotifyRequest)));
        eos_remove_request_original = reinterpret_cast<FnEosRemoveNotify>(
            hook("EOS_P2P_RemoveNotifyPeerConnectionRequest", reinterpret_cast<void*>(&HookEosRemoveNotifyRequest)));
        eos_add_established_original = reinterpret_cast<FnEosAddNotifyEstablished>(
            hook("EOS_P2P_AddNotifyPeerConnectionEstablished", reinterpret_cast<void*>(&HookEosAddNotifyEstablished)));
        eos_remove_established_original = reinterpret_cast<FnEosRemoveNotify>(
            hook("EOS_P2P_RemoveNotifyPeerConnectionEstablished",
                 reinterpret_cast<void*>(&HookEosRemoveNotifyEstablished)));
        eos_hooks_installed = true;
        const MH_STATUS enable_status = MH_EnableHook(MH_ALL_HOOKS);
        SLB_LOG_INFO("EOS P2P export hooks installed via MinHook: %d (%s)", hooked,
                     MH_StatusToString(enable_status));
    }

    static void* ResolveSnsInterface(HMODULE steam_module) {
        const char* names[] = {
            "SteamAPI_SteamNetworkingSockets_SteamAPI_v013",
            "SteamAPI_SteamNetworkingSockets_SteamAPI_v012",
            "SteamAPI_SteamNetworkingSockets_SteamAPI_v011",
            "SteamAPI_SteamNetworkingSockets_SteamAPI_v009",
        };
        for (const char* name : names) {
            FARPROC proc = GetProcAddress(steam_module, name);
            if (proc == nullptr) continue;
            using Accessor = void* (__cdecl*)();
            void* result = reinterpret_cast<Accessor>(proc)();
            if (result != nullptr) {
                SLB_LOG_INFO("Steam SNS interface acquired via %s", name);
                return result;
            }
        }
        return nullptr;
    }

    static void PatchVtable(Impl& impl, void* interface_pointer) {
        if (impl.vtable_patched) return;
        void** vtable = *reinterpret_cast<void***>(interface_pointer);
        for (int i = 0; i < kSlotCount; ++i) impl.original_vtable[i] = vtable[i];
        DWORD old_protect = 0;
        if (!VirtualProtect(vtable, kSlotCount * sizeof(void*), PAGE_READWRITE, &old_protect)) {
            SLB_LOG_WARN("could not make Steam SNS vtable writable: %lu", GetLastError());
            return;
        }
        vtable[kSlotCreateListenSocketP2P] = reinterpret_cast<void*>(&Impl::HookCreateListenSocketP2P);
        vtable[kSlotConnectP2P] = reinterpret_cast<void*>(&Impl::HookConnectP2P);
        vtable[kSlotAcceptConnection] = reinterpret_cast<void*>(&Impl::HookAcceptConnection);
        vtable[kSlotCloseConnection] = reinterpret_cast<void*>(&Impl::HookCloseConnection);
        vtable[kSlotCloseListenSocket] = reinterpret_cast<void*>(&Impl::HookCloseListenSocket);
        vtable[kSlotSetConnectionUserData] = reinterpret_cast<void*>(&Impl::HookSetConnectionUserData);
        vtable[kSlotGetConnectionUserData] = reinterpret_cast<void*>(&Impl::HookGetConnectionUserData);
        vtable[kSlotSetConnectionName] = reinterpret_cast<void*>(&Impl::HookSetConnectionName);
        vtable[kSlotGetConnectionName] = reinterpret_cast<void*>(&Impl::HookGetConnectionName);
        vtable[kSlotSendMessageToConnection] = reinterpret_cast<void*>(&Impl::HookSendMessageToConnection);
        vtable[kSlotSendMessages] = reinterpret_cast<void*>(&Impl::HookSendMessages);
        vtable[kSlotFlushMessagesOnConnection] = reinterpret_cast<void*>(&Impl::HookFlushMessagesOnConnection);
        vtable[kSlotReceiveMessagesOnConnection] = reinterpret_cast<void*>(&Impl::HookReceiveMessagesOnConnection);
        vtable[kSlotGetConnectionInfo] = reinterpret_cast<void*>(&Impl::HookGetConnectionInfo);
        vtable[kSlotGetConnectionRealTimeStatus] = reinterpret_cast<void*>(&Impl::HookGetConnectionRealTimeStatus);
        vtable[kSlotGetDetailedConnectionStatus] = reinterpret_cast<void*>(&Impl::HookGetDetailedConnectionStatus);
        vtable[kSlotGetListenSocketAddress] = reinterpret_cast<void*>(&Impl::HookGetListenSocketAddress);
        vtable[kSlotCreatePollGroup] = reinterpret_cast<void*>(&Impl::HookCreatePollGroup);
        vtable[kSlotDestroyPollGroup] = reinterpret_cast<void*>(&Impl::HookDestroyPollGroup);
        vtable[kSlotSetConnectionPollGroup] = reinterpret_cast<void*>(&Impl::HookSetConnectionPollGroup);
        vtable[kSlotReceiveMessagesOnPollGroup] = reinterpret_cast<void*>(&Impl::HookReceiveMessagesOnPollGroup);
        vtable[kSlotRunCallbacks] = reinterpret_cast<void*>(&Impl::HookRunCallbacks);
        DWORD ignored_protect = 0;
        VirtualProtect(vtable, kSlotCount * sizeof(void*), old_protect, &ignored_protect);
        impl.vtable_patched = true;
        SLB_LOG_INFO("Steam SNS vtable patched (x64, interface at %p)", interface_pointer);
    }

    static void* ResolveLegacyInterface(HMODULE steam_module) {
        const char* names[] = {
            "SteamAPI_SteamNetworking_v006",
            "SteamAPI_SteamNetworking_v005",
        };
        for (const char* name : names) {
            FARPROC proc = GetProcAddress(steam_module, name);
            if (proc == nullptr) continue;
            using Accessor = void* (__cdecl*)();
            void* result = reinterpret_cast<Accessor>(proc)();
            if (result != nullptr) {
                SLB_LOG_INFO("Steam legacy networking interface acquired via %s", name);
                return result;
            }
        }
        return nullptr;
    }

    static void PatchLegacyVtable(Impl& impl, void* interface_pointer) {
        if (impl.legacy_vtable_patched) return;
        void** vtable = *reinterpret_cast<void***>(interface_pointer);
        for (int i = 0; i < kLegacySlotCount; ++i) impl.legacy_original_vtable[i] = vtable[i];
        DWORD old_protect = 0;
        if (!VirtualProtect(vtable, kLegacySlotCount * sizeof(void*), PAGE_READWRITE, &old_protect)) {
            SLB_LOG_WARN("could not make Steam legacy networking vtable writable: %lu", GetLastError());
            return;
        }
        vtable[0] = reinterpret_cast<void*>(&Impl::HookLegacySendP2PPacket);
        vtable[1] = reinterpret_cast<void*>(&Impl::HookLegacyIsP2PPacketAvailable);
        vtable[2] = reinterpret_cast<void*>(&Impl::HookLegacyReadP2PPacket);
        vtable[3] = reinterpret_cast<void*>(&Impl::HookLegacyAcceptP2PSessionWithUser);
        vtable[4] = reinterpret_cast<void*>(&Impl::HookLegacyCloseP2PSessionWithUser);
        vtable[5] = reinterpret_cast<void*>(&Impl::HookLegacyCloseP2PChannelWithUser);
        vtable[6] = reinterpret_cast<void*>(&Impl::HookLegacyGetP2PSessionState);
        vtable[7] = reinterpret_cast<void*>(&Impl::HookLegacyAllowP2PPacketRelay);
        DWORD ignored_protect = 0;
        VirtualProtect(vtable, kLegacySlotCount * sizeof(void*), old_protect, &ignored_protect);
        impl.legacy_vtable_patched = true;
        SLB_LOG_INFO("Steam legacy networking vtable patched (x64, interface at %p)", interface_pointer);
    }

    void HookLoop() {
        bool logged_steam_ready = false;
        const auto steam_api_initialized = [](HMODULE steam_module) {
            using FnGetHandle = int(__cdecl*)();
            bool saw_check = false;
            const char* checks[] = {"SteamAPI_GetHSteamUser", "SteamAPI_GetHSteamPipe"};
            for (const char* check : checks) {
                FARPROC proc = GetProcAddress(steam_module, check);
                if (proc == nullptr) continue;
                saw_check = true;
                if (reinterpret_cast<FnGetHandle>(proc)() == 0) return false;
            }
            return saw_check;
        };
        while (!stop.load()) {
            HMODULE steam_module = GetModuleHandleW(L"steam_api64.dll");
            if (steam_module != nullptr) {
                if (!callback_hooks_installed) InstallCallbackHooks(steam_module);
                // Interface accessors such as SteamAPI_SteamNetworking_v006 cache
                // the interface pointer on first use. Calling them before the
                // game finishes SteamAPI_Init can poison that cache with null
                // and later crash the game when it opens online multiplayer.
                const bool steam_ready = steam_api_initialized(steam_module);
                if (steam_ready && !logged_steam_ready) {
                    logged_steam_ready = true;
                    SLB_LOG_INFO("Steam API initialized; resolving networking interfaces");
                }
                if (steam_ready && !steam_lobby_hook_installed) InstallSteamLobbyHook(steam_module);
                if (steam_ready && !vtable_patched) {
                    void* interface_pointer = ResolveSnsInterface(steam_module);
                    if (interface_pointer != nullptr) {
                        real_interface = interface_pointer;
                        std::atomic_thread_fence(std::memory_order_seq_cst);
                        PatchVtable(*this, interface_pointer);
                    }
                }
                if (steam_ready && !legacy_vtable_patched) {
                    void* interface_pointer = ResolveLegacyInterface(steam_module);
                    if (interface_pointer != nullptr) {
                        legacy_interface = interface_pointer;
                        std::atomic_thread_fence(std::memory_order_seq_cst);
                        PatchLegacyVtable(*this, interface_pointer);
                    }
                }
            }
            if (!eos_hooks_installed) {
                HMODULE eos_module_handle = GetModuleHandleW(L"EOSSDK-Win64-Shipping.dll");
                if (eos_module_handle != nullptr) {
                    InstallEosHooks(eos_module_handle);
                }
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(50));
        }
    }

    static void MemBarrier() { std::atomic_thread_fence(std::memory_order_seq_cst); }

    uint64_t GetLocalSteamId() {
        const uint64_t cached = local_steam_id.load();
        if (cached != 0) return cached;
        HMODULE steam_module = GetModuleHandleW(L"steam_api64.dll");
        if (steam_module == nullptr) return 0;
        const char* accessors[] = {
            "SteamAPI_SteamUser_v024", "SteamAPI_SteamUser_v023", "SteamAPI_SteamUser_v022",
            "SteamAPI_SteamUser_v021", "SteamAPI_SteamUser_v020", "SteamAPI_SteamUser_v019",
            "SteamAPI_SteamUser_v018", "SteamAPI_SteamUser_v017", "SteamAPI_SteamUser_v016",
            "SteamAPI_SteamUser_v015", "SteamAPI_SteamUser_v014", "SteamAPI_SteamUser_v013",
        };
        using Accessor = void* (__cdecl*)();
        using GetSteamIdFlat = uint64_t (__fastcall*)(void*);
        auto get_steam_id = reinterpret_cast<GetSteamIdFlat>(
            GetProcAddress(steam_module, "SteamAPI_ISteamUser_GetSteamID"));
        for (const char* name : accessors) {
            FARPROC proc = GetProcAddress(steam_module, name);
            if (proc == nullptr) continue;
            void* user = reinterpret_cast<Accessor>(proc)();
            if (user == nullptr) continue;
            uint64_t steam_id = 0;
            if (get_steam_id != nullptr) {
                steam_id = get_steam_id(user);
            } else {
                void** vtable = *reinterpret_cast<void***>(user);
                using GetSteamIdMember = uint64_t (__fastcall*)(void*);
                steam_id = reinterpret_cast<GetSteamIdMember>(vtable[2])(user);
            }
            if (steam_id != 0) {
                local_steam_id.store(steam_id);
                return steam_id;
            }
        }
        return 0;
    }

    std::shared_ptr<Connection> FindLegacyConnection(uint64_t steam_id) {
        std::lock_guard<std::mutex> lock(registry.mutex);
        for (const auto& entry : registry.connections) {
            if (entry.second->legacy && entry.second->steam_id_remote == steam_id) return entry.second;
        }
        return nullptr;
    }

    void QueueLegacySessionRequest(uint64_t steam_id) {
        if (steam_id == 0) return;
        std::lock_guard<std::mutex> lock(events_mutex);
        if (pending_legacy_requests.size() >= 1024) pending_legacy_requests.pop_front();
        pending_legacy_requests.push_back(steam_id);
        if (pending_manual_legacy_requests.size() >= 1024) pending_manual_legacy_requests.pop_front();
        pending_manual_legacy_requests.push_back(steam_id);
    }

    bool SendLegacyPacket(const std::shared_ptr<Connection>& connection, const void* data, uint32_t length, int channel) {
        if (length > kMaxFramePayload - 4 || (length > 0 && data == nullptr)) return false;
        std::vector<uint8_t> bytes;
        if (length > 0) bytes.assign(static_cast<const uint8_t*>(data), static_cast<const uint8_t*>(data) + length);
        bool connected = false;
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            const int64_t number = connection->next_message_number++;
            if (connection->state == k_ESteamNetworkingConnectionState_Connected) {
                connected = true;
            } else if (connection->state == k_ESteamNetworkingConnectionState_Connecting) {
                connection->pending_outbound.push_back(Message{std::move(bytes), number, channel});
                return true;
            } else {
                return false;
            }
        }
        if (connected) {
            std::vector<uint8_t> payload(4 + bytes.size());
            const uint32_t channel_network = htonl(static_cast<uint32_t>(channel));
            std::memcpy(payload.data(), &channel_network, 4);
            if (!bytes.empty()) std::memcpy(payload.data() + 4, bytes.data(), bytes.size());
            if (!SendFrame(*connection, kFrameLegacyData, payload.data(), static_cast<uint32_t>(payload.size()))) {
                SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
                CloseConnectionSocket(*connection);
                return false;
            }
        }
        return true;
    }

    bool LegacyIsAvailable(uint32_t* size, int channel) {
        if (size != nullptr) *size = 0;
        std::vector<std::shared_ptr<Connection>> connections;
        {
            std::lock_guard<std::mutex> lock(registry.mutex);
            for (const auto& entry : registry.connections) {
                if (entry.second->legacy) connections.push_back(entry.second);
            }
        }
        for (const auto& connection : connections) {
            std::lock_guard<std::mutex> lock(connection->mutex);
            if (connection->state != k_ESteamNetworkingConnectionState_Connected) continue;
            for (const Message& message : connection->inbound_messages) {
                if (message.channel != channel) continue;
                if (size != nullptr) *size = static_cast<uint32_t>(message.data.size());
                return true;
            }
        }
        return false;
    }

    bool LegacyRead(void* destination, uint32_t destination_size, uint32_t* out_size, uint64_t* remote_steam_id,
                    int channel) {
        if (out_size != nullptr) *out_size = 0;
        if (remote_steam_id != nullptr) *remote_steam_id = 0;
        std::vector<std::shared_ptr<Connection>> connections;
        {
            std::lock_guard<std::mutex> lock(registry.mutex);
            for (const auto& entry : registry.connections) {
                if (entry.second->legacy) connections.push_back(entry.second);
            }
        }
        for (const auto& connection : connections) {
            std::lock_guard<std::mutex> lock(connection->mutex);
            if (connection->state != k_ESteamNetworkingConnectionState_Connected) continue;
            for (auto it = connection->inbound_messages.begin(); it != connection->inbound_messages.end(); ++it) {
                if (it->channel != channel) continue;
                const uint32_t size = static_cast<uint32_t>(it->data.size());
                if (out_size != nullptr) *out_size = size;
                if (size > destination_size || (size > 0 && destination == nullptr)) return false;
                if (size > 0) std::memcpy(destination, it->data.data(), size);
                if (remote_steam_id != nullptr) *remote_steam_id = connection->steam_id_remote;
                connection->inbound_messages.erase(it);
                return true;
            }
        }
        return false;
    }

    std::string EosUserIdToString(void* product_user_id) {
        if (product_user_id == nullptr || eos_user_id_to_string == nullptr) return {};
        char buffer[256]{};
        int32_t length = static_cast<int32_t>(sizeof(buffer));
        if (eos_user_id_to_string(product_user_id, buffer, &length) != eos::kSuccess) return {};
        buffer[sizeof(buffer) - 1] = '\0';
        return std::string(buffer);
    }

    void* EosUserIdFromString(const std::string& product_user_id) {
        if (product_user_id.empty() || eos_user_id_from_string == nullptr) return nullptr;
        return eos_user_id_from_string(product_user_id.c_str());
    }

    static bool EosSocketEquals(const eos::EosSocketId& left, const eos::EosSocketId& right) {
        return std::strncmp(left.SocketName, right.SocketName, sizeof(left.SocketName)) == 0;
    }

    std::shared_ptr<Connection> FindEosConnection(const std::string& remote_user_id,
                                                  const eos::EosSocketId& socket) {
        std::lock_guard<std::mutex> lock(registry.mutex);
        for (const auto& entry : registry.connections) {
            if (entry.second->eos && entry.second->eos_remote_user_id == remote_user_id &&
                EosSocketEquals(entry.second->eos_socket, socket)) {
                return entry.second;
            }
        }
        return nullptr;
    }

    void QueueEosRequest(const std::string& remote_user_id, const eos::EosSocketId& socket) {
        std::lock_guard<std::mutex> lock(events_mutex);
        if (pending_eos_requests.size() >= 1024) pending_eos_requests.pop_front();
        pending_eos_requests.push_back(EosPendingRequest{remote_user_id, socket});
    }

    void QueueEosEstablished(Connection& connection) {
        EosPendingEstablished event;
        {
            std::lock_guard<std::mutex> lock(connection.mutex);
            if (!connection.eos) return;
            event.local_user_id = connection.eos_local_user_id;
            event.remote_user_id = connection.eos_remote_user_id;
            event.socket = connection.eos_socket;
        }
        if (event.remote_user_id.empty()) return;
        std::lock_guard<std::mutex> lock(events_mutex);
        if (pending_eos_established.size() >= 1024) pending_eos_established.pop_front();
        pending_eos_established.push_back(std::move(event));
    }

    bool SendEosPacket(const std::shared_ptr<Connection>& connection, const void* data, uint32_t length,
                       int channel) {
        if (length > kMaxFramePayload - 1 || (length > 0 && data == nullptr)) return false;
        std::vector<uint8_t> bytes;
        if (length > 0) bytes.assign(static_cast<const uint8_t*>(data), static_cast<const uint8_t*>(data) + length);
        bool connected = false;
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            const int64_t number = connection->next_message_number++;
            if (connection->state == k_ESteamNetworkingConnectionState_Connected) {
                connected = true;
            } else if (connection->state == k_ESteamNetworkingConnectionState_Connecting) {
                connection->pending_outbound.push_back(Message{std::move(bytes), number, channel});
                return true;
            } else {
                return false;
            }
        }
        if (connected) {
            std::vector<uint8_t> payload(1 + bytes.size());
            payload[0] = static_cast<uint8_t>(channel);
            if (!bytes.empty()) std::memcpy(payload.data() + 1, bytes.data(), bytes.size());
            if (!SendFrame(*connection, kFrameEosData, payload.data(), static_cast<uint32_t>(payload.size()))) {
                SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
                CloseConnectionSocket(*connection);
                return false;
            }
        }
        return true;
    }

    bool EosPeekPacketSize(const uint8_t* requested_channel, uint32_t& packet_size) {
        std::vector<std::shared_ptr<Connection>> connections;
        {
            std::lock_guard<std::mutex> lock(registry.mutex);
            for (const auto& entry : registry.connections) {
                if (entry.second->eos) connections.push_back(entry.second);
            }
        }
        for (const auto& connection : connections) {
            std::lock_guard<std::mutex> lock(connection->mutex);
            if (connection->state != k_ESteamNetworkingConnectionState_Connected) continue;
            for (const Message& message : connection->inbound_messages) {
                if (requested_channel != nullptr && message.channel != *requested_channel) continue;
                packet_size = static_cast<uint32_t>(message.data.size());
                return true;
            }
        }
        return false;
    }

    bool EosReadPacket(const uint8_t* requested_channel, uint32_t max_data_size, eos::EosSocketId& out_socket,
                       std::string& out_remote_user_id, uint8_t& out_channel, void* out_data, uint32_t& out_written) {
        std::vector<std::shared_ptr<Connection>> connections;
        {
            std::lock_guard<std::mutex> lock(registry.mutex);
            for (const auto& entry : registry.connections) {
                if (entry.second->eos) connections.push_back(entry.second);
            }
        }
        for (const auto& connection : connections) {
            std::lock_guard<std::mutex> lock(connection->mutex);
            if (connection->state != k_ESteamNetworkingConnectionState_Connected) continue;
            for (auto it = connection->inbound_messages.begin(); it != connection->inbound_messages.end(); ++it) {
                if (requested_channel != nullptr && it->channel != *requested_channel) continue;
                const uint32_t size = static_cast<uint32_t>(it->data.size());
                out_written = std::min(size, max_data_size);
                if (out_written > 0 && out_data != nullptr) std::memcpy(out_data, it->data.data(), out_written);
                out_socket = connection->eos_socket;
                out_remote_user_id = connection->eos_remote_user_id;
                out_channel = static_cast<uint8_t>(it->channel);
                connection->inbound_messages.erase(it);
                return true;
            }
        }
        return false;
    }

    bool StartServer(uint16_t& port, std::string& error) {
        sockaddr_in address{};
        address.sin_family = AF_INET;
        address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
        address.sin_port = 0;
        listen_socket = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        if (listen_socket == INVALID_SOCKET) {
            error = "Steam SNS listener socket failed: " + HexError(WSAGetLastError());
            return false;
        }
        if (bind(listen_socket, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) == SOCKET_ERROR ||
            listen(listen_socket, SOMAXCONN) == SOCKET_ERROR) {
            error = "Steam SNS listener bind/listen failed: " + HexError(WSAGetLastError());
            closesocket(listen_socket);
            listen_socket = INVALID_SOCKET;
            return false;
        }
        sockaddr_in actual{};
        int length = sizeof(actual);
        if (getsockname(listen_socket, reinterpret_cast<sockaddr*>(&actual), &length) == SOCKET_ERROR) {
            error = "Steam SNS listener getsockname failed";
            closesocket(listen_socket);
            listen_socket = INVALID_SOCKET;
            return false;
        }
        port = ntohs(actual.sin_port);
        host_port = port;
        accept_thread = std::thread([this] { AcceptLoop(); });
        SLB_LOG_INFO("Steam SNS host tunnel listening on 127.0.0.1:%u", static_cast<unsigned>(port));
        return true;
    }

    // ------------------------------------------------------------------
    // Hooked ISteamNetworkingSockets methods.
    // ------------------------------------------------------------------
    static int32_t __fastcall HookEosSendPacket(void* handle, const eos::EosSendPacketOptions* options) {
        if (current == nullptr || options == nullptr) return eos::kInvalidParameters;
        const auto forward = [&]() {
            return current->eos_send_original != nullptr
                ? current->eos_send_original(handle, options)
                : eos::kNoConnection;
        };
        if ((options->DataLengthBytes > 0 && options->Data == nullptr)) return eos::kInvalidParameters;
        const std::string local_user_id = current->EosUserIdToString(options->LocalUserId);
        const std::string remote_user_id = current->EosUserIdToString(options->RemoteUserId);
        if (local_user_id.empty() || remote_user_id.empty()) return forward();
        eos::EosSocketId socket{};
        if (options->SocketId != nullptr) socket = *options->SocketId;
        else socket.ApiVersion = eos::kSocketIdApiVersion;

        std::shared_ptr<Connection> connection;
        while (true) {
            std::shared_ptr<Connection> candidate = current->FindEosConnection(remote_user_id, socket);
            if (!candidate) break;
            bool active = false;
            {
                std::lock_guard<std::mutex> lock(candidate->mutex);
                active = candidate->state == k_ESteamNetworkingConnectionState_Connected ||
                         candidate->state == k_ESteamNetworkingConnectionState_Connecting;
            }
            if (active) {
                connection = candidate;
                break;
            }
            std::lock_guard<std::mutex> lock(current->registry.mutex);
            current->registry.connections.erase(candidate->handle);
        }
        if (!connection) {
            // Once this process has started hosting, outbound invite/handshake P2P
            // traffic must stay on real Steam instead of opening a join prompt.
            if (current->options.host && (current->host_prompt_started.load() || !current->options.prompt_on_join)) {
                if (!current->host_forward_logged.exchange(true)) {
                    SLB_LOG_INFO("hosting: forwarding outbound P2P invite traffic to Steam");
                }
                return forward();
            }
            connection = std::make_shared<Connection>();
            connection->handle = current->next_connection.fetch_add(1);
            connection->eos = true;
            connection->inbound = false;
            connection->eos_local_user_id = local_user_id;
            connection->eos_remote_user_id = remote_user_id;
            connection->eos_socket = socket;
            connection->virtual_port = 0;
            {
                std::lock_guard<std::mutex> lock(current->registry.mutex);
                current->registry.connections.emplace(connection->handle, connection);
            }
            SLB_LOG_INFO("EOS P2P outbound connection %u to %s socket %s", connection->handle,
                         remote_user_id.c_str(), socket.SocketName);
            current->SetState(connection, k_ESteamNetworkingConnectionState_Connecting);
            current->SpawnWorker(std::thread([impl = current, connection] { impl->OutboundWorker(connection); }));
        }
        return current->SendEosPacket(connection, options->Data, options->DataLengthBytes, options->Channel)
            ? eos::kSuccess
            : eos::kNoConnection;
    }

    static int32_t __fastcall HookEosGetNextReceivedPacketSize(
        void* handle, const eos::EosGetNextReceivedPacketSizeOptions* options, uint32_t* out_packet_size) {
        if (current != nullptr && out_packet_size != nullptr) {
            uint32_t size = 0;
            if (current->EosPeekPacketSize(options != nullptr ? options->RequestedChannel : nullptr, size)) {
                *out_packet_size = size;
                return eos::kSuccess;
            }
        }
        auto original = current != nullptr ? current->eos_get_size_original : nullptr;
        return original != nullptr ? original(handle, options, out_packet_size) : eos::kNotFound;
    }

    static int32_t __fastcall HookEosReceivePacket(
        void* handle, const eos::EosReceivePacketOptions* options, void** out_peer_id,
        eos::EosSocketId* out_socket_id, uint8_t* out_channel, void* out_data, uint32_t* out_bytes_written) {
        if (current != nullptr && options != nullptr && out_peer_id != nullptr && out_socket_id != nullptr &&
            out_channel != nullptr && out_bytes_written != nullptr) {
            eos::EosSocketId socket{};
            std::string remote_user_id;
            uint8_t channel = 0;
            uint32_t written = 0;
            if (current->EosReadPacket(options->RequestedChannel, options->MaxDataSizeBytes, socket, remote_user_id,
                                       channel, out_data, written)) {
                *out_peer_id = current->EosUserIdFromString(remote_user_id);
                *out_socket_id = socket;
                *out_channel = channel;
                *out_bytes_written = written;
                return eos::kSuccess;
            }
        }
        auto original = current != nullptr ? current->eos_receive_original : nullptr;
        return original != nullptr
            ? original(handle, options, out_peer_id, out_socket_id, out_channel, out_data, out_bytes_written)
            : eos::kNotFound;
    }

    static int32_t __fastcall HookEosAcceptConnection(
        void* handle, const eos::EosAcceptConnectionOptions* options) {
        if (current == nullptr || options == nullptr) return eos::kInvalidParameters;
        const std::string local_user_id = current->EosUserIdToString(options->LocalUserId);
        const std::string remote_user_id = current->EosUserIdToString(options->RemoteUserId);
        eos::EosSocketId socket{};
        if (options->SocketId != nullptr) socket = *options->SocketId;
        std::shared_ptr<Connection> connection = current->FindEosConnection(remote_user_id, socket);
        if (!connection && options->SocketId == nullptr) {
            std::lock_guard<std::mutex> lock(current->registry.mutex);
            for (const auto& entry : current->registry.connections) {
                if (entry.second->eos && entry.second->inbound &&
                    entry.second->eos_remote_user_id == remote_user_id) {
                    connection = entry.second;
                    break;
                }
            }
        }
        if (!connection) {
            auto original = current->eos_accept_original;
            return original != nullptr ? original(handle, options) : eos::kNoConnection;
        }
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            if (!connection->inbound) return eos::kSuccess;
            if (connection->state == k_ESteamNetworkingConnectionState_Connected) return eos::kSuccess;
            if (connection->state != k_ESteamNetworkingConnectionState_Connecting) return eos::kInvalidState;
            connection->eos_local_user_id = local_user_id;
        }
        if (!current->SendFrame(*connection, kFrameAccept, nullptr, 0)) {
            current->SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
            return eos::kNoConnection;
        }
        current->SetState(connection, k_ESteamNetworkingConnectionState_Connected);
        current->FlushPending(connection);
        return eos::kSuccess;
    }

    static int32_t __fastcall HookEosCloseConnection(void* handle, const eos::EosCloseConnectionOptions* options) {
        if (current == nullptr || options == nullptr) return eos::kInvalidParameters;
        const std::string remote_user_id = current->EosUserIdToString(options->RemoteUserId);
        std::shared_ptr<Connection> connection;
        {
            std::lock_guard<std::mutex> lock(current->registry.mutex);
            for (const auto& entry : current->registry.connections) {
                if (!entry.second->eos || entry.second->eos_remote_user_id != remote_user_id) continue;
                if (options->SocketId != nullptr && !EosSocketEquals(entry.second->eos_socket, *options->SocketId)) continue;
                connection = entry.second;
                break;
            }
            if (connection) current->registry.connections.erase(connection->handle);
        }
        if (!connection) {
            auto original = current->eos_close_original;
            return original != nullptr ? original(handle, options) : eos::kNoConnection;
        }
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            connection->local_closed = true;
            connection->state = k_ESteamNetworkingConnectionState_ClosedByPeer;
        }
        current->SendFrame(*connection, kFrameClose, nullptr, 0);
        current->CloseConnectionSocket(*connection);
        return eos::kSuccess;
    }

    static int32_t __fastcall HookEosCloseConnections(
        void* handle, const eos::EosCloseConnectionsOptions* options) {
        if (current == nullptr || options == nullptr) return eos::kInvalidParameters;
        const std::string local_user_id = current->EosUserIdToString(options->LocalUserId);
        std::vector<std::shared_ptr<Connection>> to_close;
        {
            std::lock_guard<std::mutex> lock(current->registry.mutex);
            for (auto it = current->registry.connections.begin(); it != current->registry.connections.end();) {
                const std::shared_ptr<Connection>& entry = it->second;
                const bool matches_socket = options->SocketId == nullptr ||
                    EosSocketEquals(entry->eos_socket, *options->SocketId);
                const bool matches_user = local_user_id.empty() || entry->eos_local_user_id.empty() ||
                    entry->eos_local_user_id == local_user_id;
                if (entry->eos && matches_socket && matches_user) {
                    to_close.push_back(entry);
                    it = current->registry.connections.erase(it);
                } else {
                    ++it;
                }
            }
        }
        if (to_close.empty()) {
            auto original = current->eos_close_all_original;
            return original != nullptr ? original(handle, options) : eos::kNoConnection;
        }
        for (const auto& connection : to_close) {
            {
                std::lock_guard<std::mutex> lock(connection->mutex);
                connection->local_closed = true;
                connection->state = k_ESteamNetworkingConnectionState_ClosedByPeer;
            }
            current->SendFrame(*connection, kFrameClose, nullptr, 0);
            current->CloseConnectionSocket(*connection);
        }
        return eos::kSuccess;
    }

    static void __fastcall HookEosPlatformTick(void* handle) {
        if (current != nullptr) current->DispatchCallbacks();
        if (current != nullptr && current->eos_tick_original != nullptr) current->eos_tick_original(handle);
    }

    static uint64_t __fastcall HookEosAddNotifyRequest(
        void* handle, const eos::EosAddNotifyPeerConnectionRequestOptions* options, void* client_data,
        void* callback) {
        if (current == nullptr) return 0;
        uint64_t notification_id = 0;
        if (current->eos_add_request_original != nullptr) {
            notification_id = current->eos_add_request_original(handle, options, client_data, callback);
        }
        if (options != nullptr && callback != nullptr) {
            EosRequestRegistration registration;
            registration.notification_id = notification_id;
            registration.local_user_id = current->EosUserIdToString(options->LocalUserId);
            if (options->SocketId != nullptr) {
                registration.socket_filter = *options->SocketId;
                registration.has_socket_filter = true;
            }
            registration.client_data = client_data;
            registration.callback = callback;
            std::lock_guard<std::mutex> lock(current->events_mutex);
            current->eos_request_registrations.push_back(std::move(registration));
        }
        return notification_id;
    }

    static void __fastcall HookEosRemoveNotifyRequest(void* handle, uint64_t notification_id) {
        if (current == nullptr) return;
        if (current->eos_remove_request_original != nullptr) {
            current->eos_remove_request_original(handle, notification_id);
        }
        std::lock_guard<std::mutex> lock(current->events_mutex);
        current->eos_request_registrations.erase(
            std::remove_if(current->eos_request_registrations.begin(), current->eos_request_registrations.end(),
                           [notification_id](const EosRequestRegistration& registration) {
                               return registration.notification_id == notification_id;
                           }),
            current->eos_request_registrations.end());
    }

    static uint64_t __fastcall HookEosAddNotifyEstablished(
        void* handle, const eos::EosAddNotifyPeerConnectionEstablishedOptions* options, void* client_data,
        void* callback) {
        if (current == nullptr) return 0;
        uint64_t notification_id = 0;
        if (current->eos_add_established_original != nullptr) {
            notification_id = current->eos_add_established_original(handle, options, client_data, callback);
        }
        if (options != nullptr && callback != nullptr) {
            EosEstablishedRegistration registration;
            registration.notification_id = notification_id;
            registration.local_user_id = current->EosUserIdToString(options->LocalUserId);
            if (options->SocketId != nullptr) {
                registration.socket_filter = *options->SocketId;
                registration.has_socket_filter = true;
            }
            registration.client_data = client_data;
            registration.callback = callback;
            std::lock_guard<std::mutex> lock(current->events_mutex);
            current->eos_established_registrations.push_back(std::move(registration));
        }
        return notification_id;
    }

    static void __fastcall HookEosRemoveNotifyEstablished(void* handle, uint64_t notification_id) {
        if (current == nullptr) return;
        if (current->eos_remove_established_original != nullptr) {
            current->eos_remove_established_original(handle, notification_id);
        }
        std::lock_guard<std::mutex> lock(current->events_mutex);
        current->eos_established_registrations.erase(
            std::remove_if(current->eos_established_registrations.begin(), current->eos_established_registrations.end(),
                           [notification_id](const EosEstablishedRegistration& registration) {
                               return registration.notification_id == notification_id;
                           }),
            current->eos_established_registrations.end());
    }

    static bool __fastcall HookLegacySendP2PPacket(void* self, uint64_t steam_id, const void* data, uint32_t size,
                                                    int send_type, int channel) {
        if (current == nullptr || steam_id == 0) return false;
        std::shared_ptr<Connection> connection;
        while (true) {
            std::shared_ptr<Connection> candidate = current->FindLegacyConnection(steam_id);
            if (!candidate) break;
            bool active = false;
            {
                std::lock_guard<std::mutex> lock(candidate->mutex);
                active = candidate->state == k_ESteamNetworkingConnectionState_Connected ||
                         candidate->state == k_ESteamNetworkingConnectionState_Connecting;
            }
            if (active) {
                connection = candidate;
                break;
            }
            std::lock_guard<std::mutex> lock(current->registry.mutex);
            current->registry.connections.erase(candidate->handle);
        }
        if (!connection) {
            if (current->options.host && (current->host_prompt_started.load() || !current->options.prompt_on_join)) {
                if (!current->host_forward_logged.exchange(true)) {
                    SLB_LOG_INFO("hosting: forwarding outbound P2P invite traffic to Steam");
                }
                auto original = reinterpret_cast<FnLegacySendP2PPacket>(current->legacy_original_vtable[0]);
                return original != nullptr
                    ? original(self, steam_id, data, size, send_type, channel)
                    : false;
            }
            connection = std::make_shared<Connection>();
            connection->handle = current->next_connection.fetch_add(1);
            connection->legacy = true;
            connection->inbound = false;
            connection->steam_id_remote = steam_id;
            connection->virtual_port = 0;
            {
                std::lock_guard<std::mutex> lock(current->registry.mutex);
                current->registry.connections.emplace(connection->handle, connection);
            }
            SLB_LOG_INFO("Steam legacy outbound connection %u to SteamID %llu", connection->handle,
                         static_cast<unsigned long long>(steam_id));
            current->SetState(connection, k_ESteamNetworkingConnectionState_Connecting);
            current->SpawnWorker(std::thread([impl = current, connection] { impl->OutboundWorker(connection); }));
        }
        return current->SendLegacyPacket(connection, data, size, channel);
    }

    static bool __fastcall HookLegacyIsP2PPacketAvailable(void* self, uint32_t* size, int channel) {
        if (current != nullptr && !current->legacy_poll_logged.exchange(true)) {
            SLB_LOG_INFO("Steam legacy P2P polling intercepted");
        }
        if (current != nullptr && current->LegacyIsAvailable(size, channel)) return true;
        auto original = reinterpret_cast<FnLegacyIsP2PPacketAvailable>(current != nullptr
            ? current->legacy_original_vtable[1] : nullptr);
        return original != nullptr ? original(self, size, channel) : false;
    }

    static bool __fastcall HookLegacyReadP2PPacket(void* self, void* destination, uint32_t destination_size,
                                                    uint32_t* out_size, uint64_t* remote_steam_id, int channel) {
        if (current != nullptr &&
            current->LegacyRead(destination, destination_size, out_size, remote_steam_id, channel)) {
            return true;
        }
        auto original = reinterpret_cast<FnLegacyReadP2PPacket>(current != nullptr
            ? current->legacy_original_vtable[2] : nullptr);
        return original != nullptr
            ? original(self, destination, destination_size, out_size, remote_steam_id, channel)
            : false;
    }

    static bool __fastcall HookLegacyAcceptP2PSessionWithUser(void* self, uint64_t steam_id) {
        if (current == nullptr) return false;
        std::shared_ptr<Connection> connection = current->FindLegacyConnection(steam_id);
        if (!connection) {
            auto original = reinterpret_cast<FnLegacyAcceptP2PSessionWithUser>(
                current->legacy_original_vtable[3]);
            return original != nullptr ? original(self, steam_id) : false;
        }
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            if (!connection->inbound) return true;
            if (connection->state == k_ESteamNetworkingConnectionState_Connected) return true;
            if (connection->state != k_ESteamNetworkingConnectionState_Connecting) return false;
        }
        if (!current->SendFrame(*connection, kFrameAccept, nullptr, 0)) {
            current->SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
            return false;
        }
        current->SetState(connection, k_ESteamNetworkingConnectionState_Connected);
        current->FlushPending(connection);
        return true;
    }

    static bool __fastcall HookLegacyCloseP2PSessionWithUser(void* self, uint64_t steam_id) {
        if (current == nullptr) return false;
        std::shared_ptr<Connection> connection = current->FindLegacyConnection(steam_id);
        if (!connection) {
            auto original = reinterpret_cast<FnLegacyCloseP2PSessionWithUser>(
                current->legacy_original_vtable[4]);
            return original != nullptr ? original(self, steam_id) : false;
        }
        {
            std::lock_guard<std::mutex> lock(current->registry.mutex);
            current->registry.connections.erase(connection->handle);
        }
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            connection->local_closed = true;
            connection->state = k_ESteamNetworkingConnectionState_ClosedByPeer;
        }
        current->SendFrame(*connection, kFrameClose, nullptr, 0);
        current->CloseConnectionSocket(*connection);
        return true;
    }

    static bool __fastcall HookLegacyCloseP2PChannelWithUser(void* self, uint64_t steam_id, int channel) {
        if (current == nullptr) return false;
        std::shared_ptr<Connection> connection = current->FindLegacyConnection(steam_id);
        if (!connection) {
            auto original = reinterpret_cast<FnLegacyCloseP2PChannelWithUser>(
                current->legacy_original_vtable[5]);
            return original != nullptr ? original(self, steam_id, channel) : false;
        }
        std::lock_guard<std::mutex> lock(connection->mutex);
        connection->inbound_messages.erase(
            std::remove_if(connection->inbound_messages.begin(), connection->inbound_messages.end(),
                           [channel](const Message& message) { return message.channel == channel; }),
            connection->inbound_messages.end());
        return true;
    }

    static bool __fastcall HookLegacyGetP2PSessionState(void* self, uint64_t steam_id, void* state_pointer) {
        if (current == nullptr) return false;
        std::shared_ptr<Connection> connection = current->FindLegacyConnection(steam_id);
        if (!connection) {
            auto original = reinterpret_cast<FnLegacyGetP2PSessionState>(current->legacy_original_vtable[6]);
            return original != nullptr ? original(self, steam_id, state_pointer) : false;
        }
        if (state_pointer == nullptr) return false;
        LegacySessionState state{};
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            state.m_bConnectionActive = connection->state == k_ESteamNetworkingConnectionState_Connected ? 1 : 0;
            state.m_bConnecting = connection->state == k_ESteamNetworkingConnectionState_Connecting ? 1 : 0;
            state.m_bUsingRelay = 1;
            state.m_nPacketsQueuedForSend = static_cast<int32_t>(connection->pending_outbound.size());
            for (const Message& message : connection->pending_outbound) {
                state.m_nBytesQueuedForSend += static_cast<int32_t>(message.data.size());
            }
        }
        std::memcpy(state_pointer, &state, sizeof(state));
        return true;
    }

    static bool __fastcall HookLegacyAllowP2PPacketRelay(void* self, bool allow) {
        auto original = reinterpret_cast<FnLegacyAllowP2PPacketRelay>(current != nullptr
            ? current->legacy_original_vtable[7] : nullptr);
        return original != nullptr ? original(self, allow) : allow;
    }

    static uint64_t __fastcall HookSteamCreateLobby(void* self, int lobby_type, int max_members) {
        if (current == nullptr) return 0;
        if (!current->host_prompt_started.exchange(true)) {
            SLB_LOG_INFO("Steam Matchmaking CreateLobby intercepted; showing host settings");
            current->SpawnWorker(std::thread([impl = current] { impl->HostPromptWorker(); }));
        }
        return current->steam_create_lobby_original != nullptr
            ? current->steam_create_lobby_original(self, lobby_type, max_members)
            : 0;
    }

    static uint32_t __fastcall HookCreateListenSocketP2P(void*, int virtual_port, int, const void*) {
        if (current == nullptr) return k_HSteamListenSocket_Invalid;
        ListenSocket listen;
        listen.handle = current->next_listen_socket.fetch_add(1);
        listen.virtual_port = virtual_port;
        {
            std::lock_guard<std::mutex> lock(current->registry.mutex);
            current->registry.listen_sockets.emplace(listen.handle, listen);
        }
        SLB_LOG_INFO("Steam SNS virtual listener %u on port %d", listen.handle, virtual_port);
        if (!current->host_prompt_started.exchange(true)) {
            current->SpawnWorker(std::thread([impl = current] { impl->HostPromptWorker(); }));
        }
        return listen.handle;
    }

    static uint32_t __fastcall HookConnectP2P(void* self, const SteamNetworkingIdentity* identity, int virtual_port,
                                              int options, const void* config) {
        if (current == nullptr) return k_HSteamNetConnection_Invalid;
        if (current->options.host && (current->host_prompt_started.load() || !current->options.prompt_on_join)) {
            if (!current->host_forward_logged.exchange(true)) {
                SLB_LOG_INFO("hosting: forwarding outbound P2P invite traffic to Steam");
            }
            auto original = reinterpret_cast<FnConnectP2P>(current->original_vtable[kSlotConnectP2P]);
            return original != nullptr
                ? original(self, identity, virtual_port, options, config)
                : k_HSteamNetConnection_Invalid;
        }
        if (current->options.join_listen_port == 0 && !current->options.prompt_on_join) {
            return k_HSteamNetConnection_Invalid;
        }
        auto connection = std::make_shared<Connection>();
        connection->handle = current->next_connection.fetch_add(1);
        connection->virtual_port = static_cast<uint32_t>(virtual_port);
        if (identity != nullptr) connection->remote_identity = *identity;
        {
            std::lock_guard<std::mutex> lock(current->registry.mutex);
            current->registry.connections.emplace(connection->handle, connection);
        }
        SLB_LOG_INFO("Steam SNS ConnectP2P intercepted as connection %u (virtual port %d)", connection->handle, virtual_port);
        current->SetState(connection, k_ESteamNetworkingConnectionState_Connecting);
        current->SpawnWorker(std::thread([impl = current, connection] { impl->OutboundWorker(connection); }));
        return connection->handle;
    }

    static int __fastcall HookAcceptConnection(void* self, uint32_t handle) {
        if (current == nullptr) return k_EResultFail;
        std::shared_ptr<Connection> connection = current->FindConnection(handle);
        if (!connection) {
            auto original = reinterpret_cast<FnAcceptConnection>(current->original_vtable[kSlotAcceptConnection]);
            return original != nullptr ? original(self, handle) : k_EResultFail;
        }
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            if (connection->state != k_ESteamNetworkingConnectionState_Connecting) return k_EResultFail;
        }
        if (!current->SendFrame(*connection, kFrameAccept, nullptr, 0)) {
            current->SetState(connection, k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
            return k_EResultFail;
        }
        current->SetState(connection, k_ESteamNetworkingConnectionState_Connected);
        current->FlushPending(connection);
        return k_EResultOK;
    }

    static bool __fastcall HookCloseConnection(void* self, uint32_t handle, int reason, const char* debug, bool linger) {
        if (current == nullptr) return false;
        std::shared_ptr<Connection> connection;
        {
            std::lock_guard<std::mutex> lock(current->registry.mutex);
            auto it = current->registry.connections.find(handle);
            if (it == current->registry.connections.end()) {
                auto original = reinterpret_cast<FnCloseConnection>(current->original_vtable[kSlotCloseConnection]);
                return original != nullptr ? original(self, handle, reason, debug, linger) : false;
            }
            connection = it->second;
            current->registry.connections.erase(it);
        }
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            connection->local_closed = true;
            connection->state = k_ESteamNetworkingConnectionState_ClosedByPeer;
        }
        current->SendFrame(*connection, kFrameClose, nullptr, 0);
        current->CloseConnectionSocket(*connection);
        return true;
    }

    static bool __fastcall HookCloseListenSocket(void* self, uint32_t handle) {
        if (current == nullptr) return false;
        std::lock_guard<std::mutex> lock(current->registry.mutex);
        if (current->registry.listen_sockets.erase(handle) > 0) return true;
        auto original = reinterpret_cast<FnCloseListenSocket>(current->original_vtable[kSlotCloseListenSocket]);
        return original != nullptr ? original(self, handle) : false;
    }

    static bool __fastcall HookSetConnectionUserData(void* self, uint32_t handle, int64_t data) {
        auto connection = current != nullptr ? current->FindConnection(handle) : nullptr;
        if (!connection) {
            auto original = reinterpret_cast<FnSetConnectionUserData>(current != nullptr
                ? current->original_vtable[kSlotSetConnectionUserData] : nullptr);
            return original != nullptr ? original(self, handle, data) : false;
        }
        std::lock_guard<std::mutex> lock(connection->mutex);
        connection->user_data = data;
        return true;
    }

    static int64_t __fastcall HookGetConnectionUserData(void* self, uint32_t handle) {
        auto connection = current != nullptr ? current->FindConnection(handle) : nullptr;
        if (!connection) {
            auto original = reinterpret_cast<FnGetConnectionUserData>(current != nullptr
                ? current->original_vtable[kSlotGetConnectionUserData] : nullptr);
            return original != nullptr ? original(self, handle) : -1;
        }
        std::lock_guard<std::mutex> lock(connection->mutex);
        return connection->user_data;
    }

    static void __fastcall HookSetConnectionName(void* self, uint32_t handle, const char* name) {
        auto connection = current != nullptr ? current->FindConnection(handle) : nullptr;
        if (!connection) {
            auto original = reinterpret_cast<FnSetConnectionName>(current != nullptr
                ? current->original_vtable[kSlotSetConnectionName] : nullptr);
            if (original != nullptr) original(self, handle, name);
            return;
        }
        std::lock_guard<std::mutex> lock(connection->mutex);
        connection->name = name != nullptr ? name : "";
    }

    static bool __fastcall HookGetConnectionName(void* self, uint32_t handle, char* name, int max_length) {
        auto connection = current != nullptr ? current->FindConnection(handle) : nullptr;
        if (!connection) {
            auto original = reinterpret_cast<FnGetConnectionName>(current != nullptr
                ? current->original_vtable[kSlotGetConnectionName] : nullptr);
            return original != nullptr ? original(self, handle, name, max_length) : false;
        }
        if (name == nullptr || max_length <= 0) return false;
        std::lock_guard<std::mutex> lock(connection->mutex);
        std::snprintf(name, static_cast<size_t>(max_length), "%s", connection->name.c_str());
        return true;
    }

    static int __fastcall HookSendMessageToConnection(void* self, uint32_t handle, const void* data, uint32_t length,
                                                       int flags, int64_t* out_number) {
        auto connection = current != nullptr ? current->FindConnection(handle) : nullptr;
        if (!connection) {
            auto original = reinterpret_cast<FnSendMessageToConnection>(current != nullptr
                ? current->original_vtable[kSlotSendMessageToConnection] : nullptr);
            return original != nullptr ? original(self, handle, data, length, flags, out_number) : k_EResultFail;
        }
        return current->SendData(connection, data, length, flags, out_number);
    }

    static void __fastcall HookSendMessages(void* self, int count, SteamNetworkingMessage_t* const* messages,
                                             int64_t* results) {
        if (current == nullptr || messages == nullptr) return;
        for (int i = 0; i < count; ++i) {
            SteamNetworkingMessage_t* message = messages[i];
            int result = k_EResultFail;
            if (message != nullptr) {
                auto connection = current->FindConnection(message->m_conn);
                if (connection) {
                    int64_t number = 0;
                    result = current->SendData(connection, message->m_pData, static_cast<uint32_t>(message->m_cbSize),
                                               message->m_nFlags, &number);
                    if (results != nullptr) results[i] = result == k_EResultOK ? number : result;
                    continue;
                }
                auto original = reinterpret_cast<FnSendMessages>(current->original_vtable[kSlotSendMessages]);
                if (original != nullptr) {
                    SteamNetworkingMessage_t* single = message;
                    int64_t original_result = k_EResultFail;
                    original(self, 1, &single, &original_result);
                    if (results != nullptr) results[i] = original_result;
                    continue;
                }
            }
            if (results != nullptr) results[i] = result;
        }
    }

    static int __fastcall HookFlushMessagesOnConnection(void* self, uint32_t handle) {
        auto connection = current != nullptr ? current->FindConnection(handle) : nullptr;
        if (connection) return k_EResultOK;
        auto original = reinterpret_cast<FnFlushMessagesOnConnection>(current != nullptr
            ? current->original_vtable[kSlotFlushMessagesOnConnection] : nullptr);
        return original != nullptr ? original(self, handle) : k_EResultFail;
    }

    static int __fastcall HookReceiveMessagesOnConnection(void* self, uint32_t handle, SteamNetworkingMessage_t** out_messages,
                                                          int max_messages) {
        if (current == nullptr) return 0;
        if (current->FindConnection(handle)) return current->PopMessages(handle, out_messages, max_messages);
        auto original = reinterpret_cast<FnReceiveMessagesOnConnection>(current->original_vtable[kSlotReceiveMessagesOnConnection]);
        return original != nullptr ? original(self, handle, out_messages, max_messages) : 0;
    }

    static bool __fastcall HookGetConnectionInfo(void* self, uint32_t handle, SteamNetConnectionInfo_t* info) {
        auto connection = current != nullptr ? current->FindConnection(handle) : nullptr;
        if (!connection) {
            auto original = reinterpret_cast<FnGetConnectionInfo>(current != nullptr
                ? current->original_vtable[kSlotGetConnectionInfo] : nullptr);
            return original != nullptr ? original(self, handle, info) : false;
        }
        if (info == nullptr) return false;
        std::lock_guard<std::mutex> lock(connection->mutex);
        FillConnectionInfo(*connection, *info);
        return true;
    }

    static int __fastcall HookGetConnectionRealTimeStatus(void* self, uint32_t handle,
                                                           SteamNetConnectionRealTimeStatus_t* status, int lane_count,
                                                           SteamNetConnectionRealTimeLaneStatus_t* lanes) {
        auto connection = current != nullptr ? current->FindConnection(handle) : nullptr;
        if (!connection) {
            auto original = reinterpret_cast<FnGetConnectionRealTimeStatus>(current != nullptr
                ? current->original_vtable[kSlotGetConnectionRealTimeStatus] : nullptr);
            return original != nullptr ? original(self, handle, status, lane_count, lanes) : 3;
        }
        if (status != nullptr) {
            std::memset(status, 0, sizeof(*status));
            std::lock_guard<std::mutex> lock(connection->mutex);
            status->m_eState = connection->state;
            status->m_nPing = 1;
            status->m_flConnectionQualityLocal = 1.0f;
            status->m_flConnectionQualityRemote = 1.0f;
            status->m_nSendRateBytesPerSecond = 1 << 20;
        }
        if (lanes != nullptr && lane_count > 0) {
            std::memset(lanes, 0, static_cast<size_t>(lane_count) * sizeof(*lanes));
        }
        return k_EResultOK;
    }

    static int __fastcall HookGetDetailedConnectionStatus(void* self, uint32_t handle, char* buffer, int buffer_size) {
        auto connection = current != nullptr ? current->FindConnection(handle) : nullptr;
        if (!connection) {
            auto original = reinterpret_cast<FnGetDetailedConnectionStatus>(current != nullptr
                ? current->original_vtable[kSlotGetDetailedConnectionStatus] : nullptr);
            return original != nullptr ? original(self, handle, buffer, buffer_size) : -1;
        }
        if (buffer == nullptr || buffer_size <= 0) return 64;
        std::string text = "SteamLanBridge direct tunnel";
        {
            std::lock_guard<std::mutex> lock(connection->mutex);
            text += " state=" + std::to_string(static_cast<int>(connection->state));
        }
        std::snprintf(buffer, static_cast<size_t>(buffer_size), "%s", text.c_str());
        return static_cast<int>(text.size()) < buffer_size ? 0 : static_cast<int>(text.size()) + 1;
    }

    static bool __fastcall HookGetListenSocketAddress(void* self, uint32_t handle, SteamNetworkingIPAddr* address) {
        if (current == nullptr) return false;
        std::lock_guard<std::mutex> lock(current->registry.mutex);
        if (current->registry.listen_sockets.find(handle) == current->registry.listen_sockets.end()) {
            auto original = reinterpret_cast<FnGetListenSocketAddress>(current->original_vtable[kSlotGetListenSocketAddress]);
            return original != nullptr ? original(self, handle, address) : false;
        }
        if (address != nullptr) {
            std::memset(address, 0, sizeof(*address));
            address->m_ipv6[10] = 0xFF;
            address->m_ipv6[11] = 0xFF;
            address->m_ipv6[12] = 127;
            address->m_ipv6[15] = 1;
            address->m_port = 0;
        }
        return true;
    }

    static uint32_t __fastcall HookCreatePollGroup(void*) {
        if (current == nullptr) return k_HSteamNetPollGroup_Invalid;
        uint32_t handle = current->next_poll_group.fetch_add(1);
        std::lock_guard<std::mutex> lock(current->registry.mutex);
        current->registry.poll_groups.emplace(handle, PollGroup{});
        return handle;
    }

    static bool __fastcall HookDestroyPollGroup(void* self, uint32_t handle) {
        if (current == nullptr) return false;
        std::lock_guard<std::mutex> lock(current->registry.mutex);
        if (current->registry.poll_groups.erase(handle) > 0) return true;
        auto original = reinterpret_cast<FnDestroyPollGroup>(current->original_vtable[kSlotDestroyPollGroup]);
        return original != nullptr ? original(self, handle) : false;
    }

    static bool __fastcall HookSetConnectionPollGroup(void* self, uint32_t connection_handle, uint32_t group_handle) {
        if (current == nullptr) return false;
        {
            std::lock_guard<std::mutex> lock(current->registry.mutex);
            auto connection_it = current->registry.connections.find(connection_handle);
            auto group_it = current->registry.poll_groups.find(group_handle);
            if (connection_it != current->registry.connections.end() &&
                group_it != current->registry.poll_groups.end()) {
                for (auto& entry : current->registry.poll_groups) entry.second.connections.erase(connection_handle);
                group_it->second.connections.insert(connection_handle);
                std::lock_guard<std::mutex> connection_lock(connection_it->second->mutex);
                connection_it->second->poll_group = group_handle;
                return true;
            }
        }
        auto original = reinterpret_cast<FnSetConnectionPollGroup>(current->original_vtable[kSlotSetConnectionPollGroup]);
        return original != nullptr ? original(self, connection_handle, group_handle) : false;
    }

    static int __fastcall HookReceiveMessagesOnPollGroup(void* self, uint32_t group_handle, SteamNetworkingMessage_t** out_messages,
                                                          int max_messages) {
        if (current == nullptr || out_messages == nullptr || max_messages <= 0) return 0;
        std::vector<uint32_t> handles;
        bool found = false;
        {
            std::lock_guard<std::mutex> lock(current->registry.mutex);
            auto it = current->registry.poll_groups.find(group_handle);
            if (it != current->registry.poll_groups.end()) {
                found = true;
                handles.assign(it->second.connections.begin(), it->second.connections.end());
            }
        }
        if (!found) {
            auto original = reinterpret_cast<FnReceiveMessagesOnPollGroup>(
                current->original_vtable[kSlotReceiveMessagesOnPollGroup]);
            return original != nullptr ? original(self, group_handle, out_messages, max_messages) : 0;
        }
        int total = 0;
        for (uint32_t handle : handles) {
            if (total >= max_messages) break;
            total += current->PopMessages(handle, out_messages + total, max_messages - total);
        }
        return total;
    }

    static void __fastcall HookRunCallbacks(void* self) {
        if (current == nullptr) return;
        current->DispatchCallbacks();
        if (current->original_vtable[kSlotRunCallbacks] != nullptr) {
            auto original = reinterpret_cast<FnRunCallbacks>(current->original_vtable[kSlotRunCallbacks]);
            original(self);
        }
    }
};

SteamSnsAdapter::Impl* SteamSnsAdapter::Impl::current = nullptr;

SteamSnsAdapter::SteamSnsAdapter() : impl_(std::make_unique<Impl>()) {}
SteamSnsAdapter::~SteamSnsAdapter() { Stop(); }

bool SteamSnsAdapter::Start(const Options& options, uint16_t& host_tunnel_port, std::string& error) {
    if (impl_->running.load()) {
        error = "Steam SNS adapter already started";
        return false;
    }
    impl_->options = options;
    impl_->stop.store(false);
    impl_->current = impl_.get();
    if (options.host) {
        if (!impl_->StartServer(host_tunnel_port, error)) {
            impl_->current = nullptr;
            return false;
        }
    } else {
        host_tunnel_port = 0;
        if (options.join_listen_port == 0 && !options.prompt_on_join) {
            error = "Steam SNS join mode needs the local TCP listener port";
            impl_->current = nullptr;
            return false;
        }
    }
    impl_->running.store(true);
    impl_->hook_thread = std::thread([impl = impl_.get()] { impl->HookLoop(); });
    SLB_LOG_INFO("Steam SNS adapter started (%s)", options.host ? "host" : "join");
    return true;
}

void SteamSnsAdapter::Stop() {
    if (impl_ == nullptr || !impl_->running.exchange(false)) return;
    impl_->stop.store(true);
    if (impl_->eos_hooks_installed || impl_->steam_lobby_hook_installed) {
        MH_DisableHook(MH_ALL_HOOKS);
    }
    if (impl_->listen_socket != INVALID_SOCKET) {
        closesocket(impl_->listen_socket);
        impl_->listen_socket = INVALID_SOCKET;
    }
    {
        std::lock_guard<std::mutex> lock(impl_->registry.mutex);
        for (auto& entry : impl_->registry.connections) impl_->CloseConnectionSocket(*entry.second);
    }
    if (impl_->accept_thread.joinable()) impl_->accept_thread.join();
    if (impl_->hook_thread.joinable()) impl_->hook_thread.join();
    {
        std::lock_guard<std::mutex> lock(impl_->workers_mutex);
        for (std::thread& worker : impl_->workers) {
            if (worker.joinable()) worker.join();
        }
        impl_->workers.clear();
    }
    if (Impl::current == impl_.get()) Impl::current = nullptr;
}

bool SteamSnsAdapter::Running() const { return impl_ != nullptr && impl_->running.load(); }

uint64_t SteamSnsAdapter::ConnectionCount() const {
    if (impl_ == nullptr) return 0;
    std::vector<std::shared_ptr<Impl::Connection>> connections;
    {
        std::lock_guard<std::mutex> lock(impl_->registry.mutex);
        connections.reserve(impl_->registry.connections.size());
        for (const auto& entry : impl_->registry.connections) connections.push_back(entry.second);
    }
    uint64_t count = 0;
    for (const auto& connection : connections) {
        std::lock_guard<std::mutex> lock(connection->mutex);
        if (connection->state == steam_sns::k_ESteamNetworkingConnectionState_Connected) ++count;
    }
    return count;
}

#endif

}  // namespace slb
