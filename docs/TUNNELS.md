# Steam 和 EOS 联机排查

[项目首页](../README.md) · [管理器使用指南](GUI.md) · [配置与状态参考](CONFIG.md)

加入房间后一直等待连接时，先看房主是否已经监听，再看好友的请求到了哪一步。Steam 和 EOS 共用 TCP 隧道、`[steam]` 配置和状态字段。登录、邀请和大厅仍由游戏原有服务处理。

## 先检查连接

双方在管理器中点击 **打开安装目录**，用 `slb_status.txt` 的 `pid` 和 `updated` 确认记录来自本次游戏。然后按同一次加入操作的时间对照双方的 `slb.log`。

| 检查项 | 怎么判断 |
| --- | --- |
| 房主是否在监听 | 查看 `tunnel.listen`。例如 `0.0.0.0:30001` 表示监听本机所有 IPv4 接口的 TCP 端口 `30001` |
| 好友该连哪个地址 | `tunnel.address` 给出候选地址。多网卡电脑选双方能互通的地址，使用 [FRP](../examples/optional-frp/README.md) 时填写服务器域名和外部端口 |
| 加入时没有弹窗 | 同一次运行中，重复连接同一玩家会复用已确认的地址。按默认快捷键 `F8` 可重新打开联机设置 |
| 已经进了大厅，仍看不到对方 | 查看两端的 `steam.adapter.connections`。它统计游戏已接受的 P2P 会话，包括 EOS 会话。若为零，按下面的接口日志排查 |

手动安装时可直接使用[房主配置](../examples/slb_config.host.ini)或[加入端配置](../examples/slb_config.join.ini)。需要固定目标地址时，参阅 [INI 字段](CONFIG.md#ini-字段)。

## Steam P2P

Win32 游戏使用 `steam_api.dll`，x64 游戏使用 `steam_api64.dll`。游戏调用 `CreateListenSocketP2P` 或 `CreateLobby` 时可触发主机设置。

### 《绿色地狱》三人及以上联机

如果房主能看到所有人，客机之间却看不到对方，先确认**每位玩家都升级了游戏里的模组**。在《绿色地狱》（Green Hell，AppID `815370`）中，所有客机都填写同一位房主的地址和端口。

房主接受两名客机后，按目标 SteamID 转发他们之间的消息。接收方仍按原玩家的 SteamID 和通道读取。每位客机只需要连接房主。三人局可先在房主日志中查找 `2 accepted guest links`，再在两名客机的日志中查找 `guest session`。

### Steam 日志

| 日志片段 | 含义与下一步 |
| --- | --- |
| `Steam SNS interface acquired` 或 `Steam legacy networking interface acquired` | 已取得游戏使用的网络接口 |
| `Steam SNS virtual listener` 或 `Steam Matchmaking CreateLobby` | 已观察到建房，核对房主的 `tunnel.listen` |
| `Steam SNS ConnectP2P` 或 `Steam legacy outbound connection` | 加入端正在发起会话 |
| `reusing join target` | 复用了本次运行中确认的地址 |
| `outbound resolve failed` 或 `outbound connect failed` | 检查 IPv4 解析、房主监听和端口映射 |
| `unknown virtual port` | 核对房间、游戏版本和房主的虚拟监听记录 |
| `connected through tunnel` | 已通过隧道建立连接 |
| `Steam legacy room: 2 accepted guest links` | 房主已接纳两名支持转发的客机 |
| `Steam legacy guest session` | 客机已收到另一名玩家通过房主发来的会话请求 |
| `host supports direct packets only` | 房主没有启用旧版 P2P 的多人转发，请核对房主的模组版本 |

### Steam 接口和会话

| 阶段 | `ISteamNetworkingSockets` | `ISteamNetworking` |
| --- | --- | --- |
| 接口版本 | v013、v012、v011、v009 | v006、v005 |
| 发起 | `ConnectP2P` 提交远端身份和虚拟端口 | 首次调用 `SendP2PPacket` 时建立会话，暂存待发送数据 |
| 接受 | 房主匹配虚拟监听端口，游戏调用 `AcceptConnection` | 游戏收到 `P2PSessionRequest_t`，调用 `AcceptP2PSessionWithUser` |
| 收发 | 通过连接或轮询组读取消息 | 按通道读取数据包并返回远端 SteamID |
| 结束 | 连接状态回调报告关闭 | 游戏关闭会话或通道 |

游戏指定的虚拟端口用于匹配房间内的监听对象。玩家在弹窗中填写的 TCP 端口用于连接房主的隧道。

## EOS P2P

游戏首次调用 `EOS_P2P_SendPacket` 向房主发送数据时，加入端会提示填写地址。房主游戏处理并接受请求后，会话数才会增加。

x64 游戏使用 `EOSSDK-Win64-Shipping.dll`，Win32 游戏使用 `EOSSDK-Win32-Shipping.dll`。[Epic SDK 版本说明](https://dev.epicgames.com/docs/epic-online-services/release-notes)将 1.18.1.2 列为支持 Win32 的最后一个版本。

### EOS 日志

| 日志或现象 | 下一步 |
| --- | --- |
| `EOS P2P export hooks installed` | 核对加入操作是否触发 `EOS_P2P_SendPacket` |
| `EOS P2P outbound connection` | 在房主日志查找同一时间的入站记录，核对双方填写的端口和映射 |
| `EOS P2P inbound connection`，连接数为零 | 检查游戏是否处理请求、执行 Tick 并接受连接 |
| 已建立连接，游戏仍在同步 | 对照双方的游戏版本、房间、套接字和通道 |

### EOS 接口和会话

| 阶段 | 游戏与适配器的操作 |
| --- | --- |
| 首次发送 | `EOS_P2P_SendPacket` 提供远端 `ProductUserId`、`SocketId` 和通道，适配器连接房主 |
| 接收请求 | 握手携带加入端身份和套接字信息。游戏调用 `EOS_Platform_Tick` 时，适配器分发已注册的连接请求通知 |
| 接受 | 主机调用 `EOS_P2P_AcceptConnection`，两端进入已连接状态，游戏收到连接建立通知 |
| 收发 | `EOS_P2P_GetNextReceivedPacketSize` 查询长度，`EOS_P2P_ReceivePacket` 读取数据包 |
| 关闭 | `EOS_P2P_CloseConnection` 关闭单个连接，`EOS_P2P_CloseConnections` 关闭对应套接字上的连接 |
