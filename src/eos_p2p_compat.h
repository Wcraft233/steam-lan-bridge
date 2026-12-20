#pragma once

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

#if defined(_M_X64)
#define SLB_EOS_ASSERT_SIZE(type, size) static_assert(sizeof(type) == size)
#else
#define SLB_EOS_ASSERT_SIZE(type, size) static_assert(true)
#endif

struct EosSocketId {
    int32_t ApiVersion;
    char SocketName[33];
    uint8_t padding[3];
};
SLB_EOS_ASSERT_SIZE(EosSocketId, 40);

struct EosSendPacketOptions {
    int32_t ApiVersion;
    int32_t padding0;
    void* LocalUserId;
    void* RemoteUserId;
    const EosSocketId* SocketId;
    uint8_t Channel;
    uint8_t padding1[3];
    uint32_t DataLengthBytes;
    const void* Data;
    int32_t bAllowDelayedDelivery;
    int32_t Reliability;
    int32_t bDisableAutoAcceptConnection;
    int32_t padding2;
};
SLB_EOS_ASSERT_SIZE(EosSendPacketOptions, 64);

struct EosGetNextReceivedPacketSizeOptions {
    int32_t ApiVersion;
    int32_t padding0;
    void* LocalUserId;
    const uint8_t* RequestedChannel;
};
SLB_EOS_ASSERT_SIZE(EosGetNextReceivedPacketSizeOptions, 24);

struct EosReceivePacketOptions {
    int32_t ApiVersion;
    int32_t padding0;
    void* LocalUserId;
    uint32_t MaxDataSizeBytes;
    uint32_t padding1;
    const uint8_t* RequestedChannel;
};
SLB_EOS_ASSERT_SIZE(EosReceivePacketOptions, 32);

struct EosAddNotifyPeerConnectionRequestOptions {
    int32_t ApiVersion;
    int32_t padding0;
    void* LocalUserId;
    const EosSocketId* SocketId;
};
SLB_EOS_ASSERT_SIZE(EosAddNotifyPeerConnectionRequestOptions, 24);

struct EosAcceptConnectionOptions {
    int32_t ApiVersion;
    int32_t padding0;
    void* LocalUserId;
    void* RemoteUserId;
    const EosSocketId* SocketId;
};
SLB_EOS_ASSERT_SIZE(EosAcceptConnectionOptions, 32);

struct EosCloseConnectionOptions {
    int32_t ApiVersion;
    int32_t padding0;
    void* LocalUserId;
    void* RemoteUserId;
    const EosSocketId* SocketId;
};
SLB_EOS_ASSERT_SIZE(EosCloseConnectionOptions, 32);

struct EosCloseConnectionsOptions {
    int32_t ApiVersion;
    int32_t padding0;
    void* LocalUserId;
    const EosSocketId* SocketId;
};
SLB_EOS_ASSERT_SIZE(EosCloseConnectionsOptions, 24);

struct EosAddNotifyPeerConnectionEstablishedOptions {
    int32_t ApiVersion;
    int32_t padding0;
    void* LocalUserId;
    const EosSocketId* SocketId;
};
SLB_EOS_ASSERT_SIZE(EosAddNotifyPeerConnectionEstablishedOptions, 24);

struct EosIncomingConnectionRequestInfo {
    void* ClientData;
    void* LocalUserId;
    void* RemoteUserId;
    const EosSocketId* SocketId;
};
SLB_EOS_ASSERT_SIZE(EosIncomingConnectionRequestInfo, 32);

struct EosPeerConnectionEstablishedInfo {
    void* ClientData;
    void* LocalUserId;
    void* RemoteUserId;
    const EosSocketId* SocketId;
    int32_t ConnectionType;
    int32_t NetworkType;
};
SLB_EOS_ASSERT_SIZE(EosPeerConnectionEstablishedInfo, 40);

}  // namespace slb::eos
