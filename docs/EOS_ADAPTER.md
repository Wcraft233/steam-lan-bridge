# EOS P2P 接管（x64）

面向使用 Epic Online Services P2P 的跨平台联机游戏。EOS 负责登录、会话、大厅和用户身份；当游戏实际调用 EOS P2P 发送数据包时，适配器把数据改走主机端的 TCP 隧道。

## 配置

EOS 共用 `[steam]` 开关，不需要额外配置：

```ini
[steam]
enabled=true
prompt_on_join=true
```

主机端保持 `[tcp] enabled=true` 并提供 `listen_port`；加入端使用弹窗时可以不启用 TCP/UDP。FRP 只需要主机端运行，把公网端口映射到主机的 `listen_port`。运行时按游戏行为自动支持主机监听和加入弹窗，不再需要手动选择角色。当前监听端口弹窗由现代 Steam SNS 的 `CreateListenSocketP2P` 触发；EOS 主机沿用临时配置中的监听端口（默认 `30001`）。

适配器会自动检测游戏加载的 `EOSSDK-Win64-Shipping.dll`，不需要修改 EOS SDK 或游戏文件。

## 拦截的接口

EOS P2P 是 C 导出函数接口，不是 C++ vtable。适配器用 MinHook 在 `EOSSDK-Win64-Shipping.dll` 的导出函数入口安装跳板，因此原生导入调用和 Unity Mono 的 P/Invoke 调用都会经过以下 Hook：

- `EOS_P2P_SendPacket`
- `EOS_P2P_GetNextReceivedPacketSize`
- `EOS_P2P_ReceivePacket`
- `EOS_P2P_AcceptConnection`
- `EOS_P2P_CloseConnection` / `EOS_P2P_CloseConnections`
- `EOS_P2P_AddNotifyPeerConnectionRequest` / `RemoveNotifyPeerConnectionRequest`
- `EOS_P2P_AddNotifyPeerConnectionEstablished` / `RemoveNotifyPeerConnectionEstablished`
- `EOS_Platform_Tick`（分发连接请求和连接建立通知）

未识别为自建隧道的 EOS 调用会转发给原函数。

## 连接流程

```text
加入端：游戏首次 EOS_P2P_SendPacket(RemoteUserId, SocketId, Channel, 数据)
        → 创建 EOS 虚拟会话
        → 后台弹窗输入主机的直连 IP/域名和端口
        → 隧道 HELLO 携带加入端 ProductUserId 和 EosSocketId
主机端：收到 HELLO
        → 在 EOS_Platform_Tick 时调用游戏注册的连接请求回调
          (EOS_P2P_OnIncomingConnectionRequestInfo)
        → 游戏调用 EOS_P2P_AcceptConnection
        → 回 ACCEPT，双方进入已连接状态并触发连接建立通知
数据：  EOS_P2P_SendPacket → EOS 帧 → 隧道 → 对方 ReceivePacket 队列
```

主机端连接请求信息里的 `LocalUserId` 来自游戏注册回调时的 `LocalUserId`；`RemoteUserId` 由加入端的 ProductUserId 字符串还原。`SocketId` 和 `Channel` 随帧保留，`EOS_P2P_ReceivePacket` 会返回对方的 ProductUserId、SocketId 和通道。

## 当前范围

- 只支持 x64、动态加载 `EOSSDK-Win64-Shipping.dll` 的游戏；使用其它 EOSSDK 文件名、静态链接 EOS 或自行封装 EOS 的游戏可能需要额外适配。
- PEAK 的 `EpicOnlineService.dll` 是 Unity Mono 托管程序集，经 P/Invoke 调用 EOS；早期的 IAT Hook 抓不到，现已改为导出函数入口 Hook。
- 只会接管实际调用 EOS P2P 的游戏。只用 EOS 做登录/会话、实际联机走 Steam、专用服务器或 Photon 等其它传输的游戏不会经过这条隧道。
- 已实现连接请求、连接建立、收发和关闭；连接中断/关闭通知 `EOS_P2P_AddNotifyPeerConnectionClosed` / `Interrupted` 暂未合成。
- 不改变 EOS 登录、好友、会话和大厅，也不使用 Epic 的中继服务器承载数据。
- CI 已验证 x64/Win32 编译、结构大小断言和现有测试；**尚未在真实 EOS 跨平台游戏中自动化验证**。你机器上的 PEAK 的 `EpicOnlineService.dll` 已确认引用了 EOS P2P 导出函数，可作为首个实机测试目标。
