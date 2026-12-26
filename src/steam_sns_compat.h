#pragma once

#include <cstddef>
#include <cstdint>

namespace slb::steam_sns {

// Steamworks for Windows uses pack(8), except for the two packed network identifiers.
#pragma pack(push, 8)

using HSteamNetConnection = uint32_t;
using HSteamListenSocket = uint32_t;
using HSteamNetPollGroup = uint32_t;
using SteamNetworkingMicroseconds = int64_t;
using SteamNetworkingPOPID = uint32_t;

constexpr HSteamNetConnection k_HSteamNetConnection_Invalid = 0;
constexpr HSteamListenSocket k_HSteamListenSocket_Invalid = 0;
constexpr HSteamNetPollGroup k_HSteamNetPollGroup_Invalid = 0;
constexpr int k_nSteamNetworkingSend_Reliable = 8;
constexpr int k_EResultOK = 1;
constexpr int k_EResultFail = 2;
constexpr int k_EResultInvalidParam = 8;
constexpr int k_iSteamNetworkingSocketsCallbacks = 1220;
constexpr int k_iSteamNetworkingCallbacks = 1200;
constexpr int kLegacySessionRequestCallback = k_iSteamNetworkingCallbacks + 2;

enum ConnectionState : int32_t {
    k_ESteamNetworkingConnectionState_None = 0,
    k_ESteamNetworkingConnectionState_Connecting = 1,
    k_ESteamNetworkingConnectionState_FindingRoute = 2,
    k_ESteamNetworkingConnectionState_Connected = 3,
    k_ESteamNetworkingConnectionState_ClosedByPeer = 4,
    k_ESteamNetworkingConnectionState_ProblemDetectedLocally = 5,
};

#pragma pack(push, 1)
struct SteamNetworkingIPAddr {
    union {
        uint8_t m_ipv6[16];
        struct {
            uint64_t m_8zeros;
            uint16_t m_0000;
            uint16_t m_ffff;
            uint8_t m_ip[4];
        } m_ipv4;
    };
    uint16_t m_port;
};
static_assert(sizeof(SteamNetworkingIPAddr) == 18);

struct SteamNetworkingIdentity {
    int32_t m_eType;
    int32_t m_cbSize;
    union {
        uint64_t m_steamID64;
        char m_szUnknownRawString[128];
        uint32_t m_reserved[32];
    };
};
static_assert(sizeof(SteamNetworkingIdentity) == 136);
#pragma pack(pop)

struct SteamNetConnectionInfo_t {
    SteamNetworkingIdentity m_identityRemote;
    int64_t m_nUserData;
    HSteamListenSocket m_hListenSocket;
    SteamNetworkingIPAddr m_addrRemote;
    uint16_t m__pad1;
    SteamNetworkingPOPID m_idPOPRemote;
    SteamNetworkingPOPID m_idPOPRelay;
    ConnectionState m_eState;
    int32_t m_eEndReason;
    char m_szEndDebug[128];
    char m_szConnectionDescription[128];
    int32_t m_nFlags;
    uint32_t reserved[63];
};
static_assert(sizeof(SteamNetConnectionInfo_t) == 696);
static_assert(offsetof(SteamNetConnectionInfo_t, m_addrRemote) == 148);
static_assert(offsetof(SteamNetConnectionInfo_t, m_eState) == 176);

struct SteamNetConnectionRealTimeLaneStatus_t {
    int32_t m_cbPendingUnreliable;
    int32_t m_cbPendingReliable;
    int32_t m_cbSentUnackedReliable;
    int32_t _reservePad1;
    SteamNetworkingMicroseconds m_usecQueueTime;
    uint32_t reserved[10];
};
static_assert(sizeof(SteamNetConnectionRealTimeLaneStatus_t) == 64);

struct SteamNetConnectionRealTimeStatus_t {
    ConnectionState m_eState;
    int32_t m_nPing;
    float m_flConnectionQualityLocal;
    float m_flConnectionQualityRemote;
    float m_flOutPacketsPerSec;
    float m_flOutBytesPerSec;
    float m_flInPacketsPerSec;
    float m_flInBytesPerSec;
    int32_t m_nSendRateBytesPerSecond;
    int32_t m_cbPendingUnreliable;
    int32_t m_cbPendingReliable;
    int32_t m_cbSentUnackedReliable;
    SteamNetworkingMicroseconds m_usecQueueTime;
    int32_t m_usecMaxJitter;
    uint32_t reserved[15];
};
static_assert(sizeof(SteamNetConnectionRealTimeStatus_t) == 120);

struct SteamNetworkingMessage_t {
    void* m_pData;
    int32_t m_cbSize;
    HSteamNetConnection m_conn;
    SteamNetworkingIdentity m_identityPeer;
    int64_t m_nConnUserData;
    SteamNetworkingMicroseconds m_usecTimeReceived;
    int64_t m_nMessageNumber;
    void (*m_pfnFreeData)(SteamNetworkingMessage_t*);
    void (*m_pfnRelease)(SteamNetworkingMessage_t*);
    int32_t m_nChannel;
    int32_t m_nFlags;
    int64_t m_nUserData;
    uint16_t m_idxLane;
    uint16_t _pad1__;
};
static_assert(sizeof(SteamNetworkingMessage_t) == (sizeof(void*) == 4 ? 208 : 216));
static_assert(offsetof(SteamNetworkingMessage_t, m_identityPeer) == sizeof(void*) + 8);
static_assert(offsetof(SteamNetworkingMessage_t, m_pfnFreeData) == 176);
static_assert(offsetof(SteamNetworkingMessage_t, m_nChannel) == 176 + 2 * sizeof(void*));

struct SteamNetConnectionStatusChangedCallback_t {
    HSteamNetConnection m_hConn;
    SteamNetConnectionInfo_t m_info;
    ConnectionState m_eOldState;
};
static_assert(sizeof(SteamNetConnectionStatusChangedCallback_t) == 712);
static_assert(offsetof(SteamNetConnectionStatusChangedCallback_t, m_info) == 8);
static_assert(offsetof(SteamNetConnectionStatusChangedCallback_t, m_eOldState) == 704);

struct LegacySessionState {
    uint8_t m_bConnectionActive;
    uint8_t m_bConnecting;
    uint8_t m_eP2PSessionError;
    uint8_t m_bUsingRelay;
    int32_t m_nBytesQueuedForSend;
    int32_t m_nPacketsQueuedForSend;
    uint32_t m_nRemoteIP;
    uint16_t m_nRemotePort;
    uint16_t padding_;
};
static_assert(sizeof(LegacySessionState) == 20);

#pragma pack(pop)

// Slot indices for ISteamNetworkingSockets (v012). Methods are appended in
// later interface versions, so these indices remain valid for existing calls.
enum SnsSlot : int {
    kSlotCreateListenSocketIP = 0,
    kSlotConnectByIPAddress = 1,
    kSlotCreateListenSocketP2P = 2,
    kSlotConnectP2P = 3,
    kSlotAcceptConnection = 4,
    kSlotCloseConnection = 5,
    kSlotCloseListenSocket = 6,
    kSlotSetConnectionUserData = 7,
    kSlotGetConnectionUserData = 8,
    kSlotSetConnectionName = 9,
    kSlotGetConnectionName = 10,
    kSlotSendMessageToConnection = 11,
    kSlotSendMessages = 12,
    kSlotFlushMessagesOnConnection = 13,
    kSlotReceiveMessagesOnConnection = 14,
    kSlotGetConnectionInfo = 15,
    kSlotGetConnectionRealTimeStatus = 16,
    kSlotGetDetailedConnectionStatus = 17,
    kSlotGetListenSocketAddress = 18,
    kSlotGetIdentity = 21,
    kSlotCreatePollGroup = 24,
    kSlotDestroyPollGroup = 25,
    kSlotSetConnectionPollGroup = 26,
    kSlotReceiveMessagesOnPollGroup = 27,
    kSlotRunCallbacks = 41,
    kSlotCount = 47,
};

}  // namespace slb::steam_sns
