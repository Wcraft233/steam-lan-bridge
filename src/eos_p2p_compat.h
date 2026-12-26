#pragma once

#include <cstddef>
#include <cstdint>

namespace slb::eos {

constexpr int32_t kSuccess = 0;
constexpr int32_t kNoConnection = 1;
constexpr int32_t kInvalidParameters = 10;
constexpr int32_t kNotFound = 18;
constexpr int32_t kInvalidState = 38;
constexpr int32_t kConnectionEstablishedNew = 0;
constexpr int32_t kNetworkRelayed = 2;
constexpr int32_t kSocketIdApiVersion = 1;
constexpr size_t kProductUserIdMaxLength = 256;

// EOS uses the platform's pointer size. Let the compiler align pointers and
// tail padding, and verify both SDK layouts below.
#pragma pack(push, 8)
constexpr bool kWin32 = sizeof(void*) == 4;

struct EosSocketId {
    int32_t ApiVersion;
    char SocketName[33];
    uint8_t padding[3];
};
static_assert(sizeof(EosSocketId) == 40);

struct EosSendPacketOptions {
    int32_t ApiVersion;
    void* LocalUserId;
    void* RemoteUserId;
    const EosSocketId* SocketId;
    uint8_t Channel;
    uint32_t DataLengthBytes;
    const void* Data;
    int32_t bAllowDelayedDelivery;
    int32_t Reliability;
    int32_t bDisableAutoAcceptConnection;
};
static_assert(sizeof(EosSendPacketOptions) == (kWin32 ? 40 : 64));

struct EosGetNextReceivedPacketSizeOptions {
    int32_t ApiVersion;
    void* LocalUserId;
    const uint8_t* RequestedChannel;
};
static_assert(sizeof(EosGetNextReceivedPacketSizeOptions) == (kWin32 ? 12 : 24));

struct EosReceivePacketOptions {
    int32_t ApiVersion;
    void* LocalUserId;
    uint32_t MaxDataSizeBytes;
    const uint8_t* RequestedChannel;
};
static_assert(sizeof(EosReceivePacketOptions) == (kWin32 ? 16 : 32));

struct EosAddNotifyPeerConnectionRequestOptions {
    int32_t ApiVersion;
    void* LocalUserId;
    const EosSocketId* SocketId;
};
static_assert(sizeof(EosAddNotifyPeerConnectionRequestOptions) == (kWin32 ? 12 : 24));

struct EosAcceptConnectionOptions {
    int32_t ApiVersion;
    void* LocalUserId;
    void* RemoteUserId;
    const EosSocketId* SocketId;
};
static_assert(sizeof(EosAcceptConnectionOptions) == (kWin32 ? 16 : 32));

struct EosCloseConnectionOptions {
    int32_t ApiVersion;
    void* LocalUserId;
    void* RemoteUserId;
    const EosSocketId* SocketId;
};
static_assert(sizeof(EosCloseConnectionOptions) == (kWin32 ? 16 : 32));

struct EosCloseConnectionsOptions {
    int32_t ApiVersion;
    void* LocalUserId;
    const EosSocketId* SocketId;
};
static_assert(sizeof(EosCloseConnectionsOptions) == (kWin32 ? 12 : 24));

struct EosAddNotifyPeerConnectionEstablishedOptions {
    int32_t ApiVersion;
    void* LocalUserId;
    const EosSocketId* SocketId;
};
static_assert(sizeof(EosAddNotifyPeerConnectionEstablishedOptions) == (kWin32 ? 12 : 24));

struct EosIncomingConnectionRequestInfo {
    void* ClientData;
    void* LocalUserId;
    void* RemoteUserId;
    const EosSocketId* SocketId;
};
static_assert(sizeof(EosIncomingConnectionRequestInfo) == (kWin32 ? 16 : 32));

struct EosPeerConnectionEstablishedInfo {
    void* ClientData;
    void* LocalUserId;
    void* RemoteUserId;
    const EosSocketId* SocketId;
    int32_t ConnectionType;
    int32_t NetworkType;
};
static_assert(sizeof(EosPeerConnectionEstablishedInfo) == (kWin32 ? 24 : 40));

static_assert(offsetof(EosSendPacketOptions, LocalUserId) == (kWin32 ? 4 : 8));
static_assert(offsetof(EosSendPacketOptions, Channel) == (kWin32 ? 16 : 32));
static_assert(offsetof(EosSendPacketOptions, Data) == (kWin32 ? 24 : 40));
static_assert(offsetof(EosReceivePacketOptions, RequestedChannel) == (kWin32 ? 12 : 24));
#pragma pack(pop)

}  // namespace slb::eos
