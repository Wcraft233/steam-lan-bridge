# Steam P2P 接管（实验性，x64）

`[steam] enabled=true` 与 `prompt_on_join=true` 默认启用。`SteamLanBridge.dll` 会在真实 Steam 完成登录后接管 Steam 的 P2P 数据面：现代 `ISteamNetworkingSockets` v011–v013 的 `ConnectP2P` 等调用，以及旧版 `ISteamNetworking` v006 的 `SendP2PPacket` / `ReadP2PPacket` 等调用。好友、大厅和身份仍由 Steam 处理；实际联机流量走主机端的 TCP 隧道。

这个功能目前只支持 **x64 Steamworks 游戏**、**主机作为服务端、加入端主动连接** 的拓扑。具体游戏需要在真实 Steam 环境中验证。

## 配置

程序默认并强制启用以下参数，GUI 不提供关闭开关：

```ini
[steam]
enabled=true
prompt_on_join=true
```

主机端保持 `[tcp] enabled=true`。GUI 不再提供 P2P 接管或弹窗开关；抓取到 `CreateListenSocketP2P` 或 Steam 大厅 `CreateLobby` 建房时会弹主机 TCP 监听端口设置，抓取到加入尝试时弹地址输入框并带入上次保存的地址。主机目标地址默认 `127.0.0.1`。x86 构建会跳过 P2P 适配器并继续使用普通直连桥。

主机端：

```ini
[bridge]
role=host

[tcp]
enabled=true
listen_host=0.0.0.0
listen_port=30001
target_host=127.0.0.1
target_port=27015

[steam]
enabled=true
```

加入端（弹窗输入地址，最小配置）：

```ini
[bridge]
role=join

[steam]
enabled=true
prompt_on_join=true
```

主机的 `tcp.listen_port` 是暴露给外部映射 / 直连的端口；原生运行时会把它转发到临时的本机适配器端口。主机在内网时只需要在主机端运行 FRP，把公网端口映射到 `listen_port`；加入端不需要 FRP，填 FRP 提供的公网域名/IP 和端口即可。FRP 映射 TCP 即可。加入端不启用 `prompt_on_join` 时，仍可按原来的方式通过本地 TCP 桥和 `target_host:target_port` 连接。

主机端启用接管后，普通的非 P2P 直连连接仍会由适配器转发到配置里的 `target_host:target_port`，所以不需要 Steam P2P 联机的游戏也能继续使用默认配置。适配器会用一小段时间识别连接开头是否是隧道帧。

## 加入时输入地址

加入端启用 `[steam] prompt_on_join=true`（GUI 勾选“加入游戏时询问直连 IP / 域名和端口”）后，每次游戏调用 `ConnectP2P`，后台拨号线程会先显示一个置顶的“SteamLanBridge 加入联机”窗口：

- 第一栏填主机的直连 IP 或域名，域名通过系统 DNS 解析为 IPv4；
- 第二栏填端口，范围 1–65535；
- 初始值来自当前配置的 `target_host`、`target_port`，窗口会记住本次运行中上次填写的地址；
- 点击“连接”后适配器直接连接这个地址，走与普通 SNS 隧道相同的帧协议；
- 点击“取消”或关闭窗口时，这次连接以 `ProblemDetectedLocally` 状态回调给游戏，游戏可以继续显示自己的联机失败提示。

弹窗在独立的后台线程运行，不会阻塞游戏主线程；多个同时到来的加入请求会依次弹窗。主机端不需要弹窗。弹窗模式不再经过加入端本地 TCP 桥，启用接管后 GUI 的“已接管联机转发”提示会读取状态文件中的 `steam.adapter.connections` 来判断活动连接。

## 旧版 ISteamNetworking（v006）

PlateUp 等旧式 Steamworks 游戏使用 `ISteamNetworking::SendP2PPacket` / `ReadP2PPacket`，没有 `ConnectP2P`。适配器会在同一个 x64 进程中替换旧接口的这些方法：

适配器会等 `SteamAPI_GetHSteamUser` / `SteamAPI_GetHSteamPipe` 变为非零后再调用 `SteamAPI_SteamNetworking_v006` 等接口 accessor；Steam 接口 accessor 会缓存第一次取得的指针，初始化前提前调用可能把缓存写成空指针，导致游戏点击联机时在 `steam_api64.dll` 内崩溃。

替换 SNS / 旧版 `ISteamNetworking` 的 vtable 前，会先用 `VirtualProtect` 把对应页面改为可写，写完后恢复原保护；vtable 位于只读数据段，直接写入会导致启动崩溃。

- `SendP2PPacket`：首次向某个 SteamID 发包时创建虚拟会话，在后台弹窗输入主机的直连 IP / 域名和端口，先缓存数据；
- `IsP2PPacketAvailable` / `ReadP2PPacket`：从对应通道的虚拟会话队列读取，返回对方 SteamID；
- `AcceptP2PSessionWithUser`：主机接受连接并回 `ACCEPT`；
- `CloseP2PSessionWithUser`、`CloseP2PChannelWithUser`、`GetP2PSessionState`；
- `AllowP2PPacketRelay` 保持原样。

旧版游戏经常用 Steam 大厅建房而不是 `CreateListenSocketP2P`。适配器额外用 MinHook 在 `SteamAPI_ISteamMatchmaking_CreateLobby` 的导出入口安装 Hook（`SteamAPI_ISteamMatchmaking_CreateLobby` 对原生调用和托管 P/Invoke 都生效）；抓取到建房后弹出主机 TCP 监听端口设置，然后继续调用原函数。

主机收到加入端的虚拟会话时，会向游戏注册的 `P2PSessionRequest_t` 回调投递加入端的 SteamID（通过 `SteamAPI_ISteamUser_GetSteamID` 读取），游戏调用 `AcceptP2PSessionWithUser` 后再开始收发数据。加入端如果在弹窗中取消，旧接口没有对应的连接状态回调，游戏会按自己的超时流程处理。

`P2PSessionRequest_t` 只对通过已替换的 `ISteamNetworking` 建立、且经过隧道进来的会话生效；直接建立的真实 Steam 会话仍会转给原接口。CI 已覆盖编译和配置逻辑，旧接口路径尚未在真实 Steam 游戏中自动化验证。

## 拦截点

适配器在 `steam_api64.dll` 加载并初始化后取得真实的 `ISteamNetworkingSockets` 对象，备份现有 vtable，然后替换与 P2P 连接相关的方法。未命中的真实连接（IP 直连等）仍转发给原实现。

主要被替换的方法：

- `CreateListenSocketP2P`：记录虚拟端口，返回模组的监听 socket 句柄。
- `ConnectP2P`：创建模组连接句柄；后台连接本机加入端桥（未开启弹窗时），或弹窗让用户输入 IP / 域名和端口后直接连接。
- `AcceptConnection`、`CloseConnection`、`SendMessageToConnection`、`ReceiveMessagesOnConnection`、`FlushMessagesOnConnection`。
- 连接用户数据、名称、信息、实时状态、详情、监听地址。
- `CreatePollGroup`、`SetConnectionPollGroup`、`ReceiveMessagesOnPollGroup` 等轮询组方法。
- `RunCallbacks`：分发模组连接的状态回调。

回调注册通过替换游戏模块 IAT 中的 `SteamAPI_RegisterCallback`、`SteamAPI_UnregisterCallback` 捕获；`SteamAPI_RunCallbacks` 也会触发状态回调分发。

## 传输

宿主适配器监听 `127.0.0.1` 的临时端口；每个加入端连接是一条 TCP 流，带简单二进制帧头（魔数、类型、长度）：

- `HELLO`：加入端发送虚拟端口和本机 Steam 身份；
- `ACCEPT`：宿主游戏接受连接后发回；
- `DATA`：一条 Steam 网络消息；
- `CLOSE`：关闭连接。

消息经 TCP 按顺序传输，接收端按 `SteamNetworkingMessage_t` 布局分配并返回；`Release()` 调用模组提供的释放函数。UDP 直连桥在这个模式下不使用。

## 状态

`slb_status.txt` 增加：

```text
steam.adapter=host
steam.adapter.connections=1
```

或 `steam.adapter=join`。连接建立后，原有 `tcp.active_connections` 和字节统计也会变化，GUI 据此显示“已接管联机转发”提示。

## 验证与限制

CI 已验证 C++/x64 与 x86 编译、`SteamNetworkingIdentity` / `SteamNetworkingMessage_t` 等结构的 x64 大小断言、配置解析、桥接与 GUI 服务测试；**尚未在真实 Steam 游戏中自动化验证 vtable 拦截、回调与游戏内联机**。首次使用请在非反作弊游戏上测试，并查看安装目录的 `slb.log`。

当前边界：

- 仅 x64 Steamworks 客户端；不使用 `ISteamNetworkingMessages` 或旧版 `ISteamNetworking`。
- 主机端不处理自己发起的 `ConnectP2P`；加入端不创建可被其他 peer 接入的 P2P 服务端。
- 通过 IAT 捕获回调；使用手工回调分发、延迟加载导出表或非标准封装的游戏可能收不到状态回调。
- 连接身份取自真实 `GetIdentity` 与 `ConnectP2P` 的目标身份；不重新实现 Steam 证书握手或 SDR 加密。
- 没有真实游戏回归用例，遇到不兼容时关闭 `[steam] enabled` 即可回到普通直连桥模式。
