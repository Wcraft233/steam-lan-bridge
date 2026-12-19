# Steam P2P 接管（实验性，x64）

`[steam] enabled=true` 与 `prompt_on_join=true` 默认启用。`SteamLanBridge.dll` 会在真实 Steam 完成登录后接管 `ISteamNetworkingSockets` 的 P2P 数据面。好友、大厅和身份仍由 Steam 处理；当游戏调用 `ConnectP2P(SteamID)` 时，消息改走主机 / 加入端已经配置的直连 TCP 桥，或弹窗输入直连地址。

这个功能目前只支持 **x64 Steamworks 游戏**、**主机作为服务端、加入端调用 `ConnectP2P`** 的拓扑。具体游戏需要在真实 Steam 环境中验证。

## 配置

在 `slb_config.ini` 中启用：

```ini
[steam]
enabled=true
prompt_on_join=true
```

同时保持 `[tcp] enabled=true`。GUI 的“编辑配置”窗口中，“接管 Steam P2P（保留 Steam 登录与大厅，x64）”和“加入游戏时询问直连 IP / 域名和端口”默认勾选。TCP 未启用且没有显式设置 `steam.enabled` 时，接管会自动关闭；显式设置 `steam.enabled=true` 但禁用 TCP 会报配置错误。x86 构建会跳过 SNS 适配器并继续使用普通直连桥。

主机端：

```ini
[bridge]
role=host

[tcp]
enabled=true
listen_host=0.0.0.0
listen_port=30001
# 启用 Steam P2P 接管后，主机的 target_port 改由内部隧道自动占用。

[steam]
enabled=true
```

加入端：

```ini
[bridge]
role=join

[tcp]
enabled=true
listen_host=127.0.0.1
listen_port=27015
target_host=host.example.com
target_port=30001

[steam]
enabled=true
prompt_on_join=true
```

主机的 `tcp.listen_port` 仍然是暴露给外部映射 / 直连的端口；原生运行时会把它转发到临时的本机 SNS 适配器端口。加入端不启用 `prompt_on_join` 时，适配器在游戏调用 `ConnectP2P` 时连接本机的 `tcp.listen_port`，再加入端桥把它转发到 `target_host:target_port`。

主机端启用接管后，普通的非 SNS 直连连接仍会由适配器转发到配置里的 `target_host:target_port`，所以不需要 Steam P2P 联机的游戏也能继续使用默认配置。适配器会用一小段时间识别连接开头是否是 SNS 帧。

## 加入时输入地址

加入端启用 `[steam] prompt_on_join=true`（GUI 勾选“加入游戏时询问直连 IP / 域名和端口”）后，每次游戏调用 `ConnectP2P`，后台拨号线程会先显示一个置顶的“SteamLanBridge 加入联机”窗口：

- 第一栏填主机的直连 IP 或域名，域名通过系统 DNS 解析为 IPv4；
- 第二栏填端口，范围 1–65535；
- 初始值来自当前配置的 `target_host`、`target_port`，窗口会记住本次运行中上次填写的地址；
- 点击“连接”后适配器直接连接这个地址，走与普通 SNS 隧道相同的帧协议；
- 点击“取消”或关闭窗口时，这次连接以 `ProblemDetectedLocally` 状态回调给游戏，游戏可以继续显示自己的联机失败提示。

弹窗在独立的后台线程运行，不会阻塞游戏主线程；多个同时到来的加入请求会依次弹窗。主机端不需要这个开关。弹窗模式不再经过加入端本地 TCP 桥，启用接管后 GUI 的“已接管联机转发”提示会读取状态文件中的 `steam.adapter.connections` 来判断活动连接。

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
