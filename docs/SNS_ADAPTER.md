# Steam P2P 适配

[项目首页](../README.md) · [图形界面指南](GUI.md) · [配置和状态参考](CONFIG.md) · [EOS P2P](EOS_ADAPTER.md)

Steam P2P 适配面向 **x64 Windows 游戏**，目前处于实验阶段。适合一名玩家作为主机、其他玩家主动加入的房间。Steam 仍负责账号、好友、邀请和大厅，适配器通过 TCP 隧道传送支持的 P2P 消息。

## 判断游戏是否适用

| 游戏使用的接口 | 覆盖范围 | 可观察到的行为 |
| --- | --- | --- |
| `ISteamNetworkingSockets`（SNS） | 依次尝试 v013、v012、v011、v009 | 建立 P2P 监听或发起 `ConnectP2P`，游戏通过连接或轮询组收发消息 |
| `ISteamNetworking`（旧版） | 优先 v006，也尝试 v005 | 游戏针对 SteamID 发送和读取分通道的数据包 |
| `ISteamNetworkingMessages`、专用服务器或其他传输 | 未提供相应的 P2P 适配 | 登录或邀请正常也可能没有直连弹窗 |
| Win32 游戏 | 跳过 Steam P2P 适配 | 仍可使用普通转发和检测 |

接口探测成功只能说明存在相应入口。实际连接还取决于游戏是否调用这些接口、使用哪种回调机制，以及房间是否采用主机与加入者的结构。

## 图形版联机

1. 双方启动 Steam 并正常登录。确认游戏允许使用模组，然后按 [图形界面指南](GUI.md) 安装并启动游戏。
2. 主机在游戏中创建房间。首次遇到 `CreateListenSocketP2P` 或 Steam 大厅 `CreateLobby` 时，程序会尝试显示主机设置。确认 TCP 监听端口，首次默认 `30001`。取消会保留当前端口。
3. 主机把实际可达的 IPv4 地址或域名和端口告知朋友。存在端口映射时应提供外部地址和外部端口。
4. 加入端通过原游戏的邀请或大厅加入。现代接口在发起 P2P 连接时询问地址，旧版接口可能到首次向该 SteamID 发包时才询问。
5. 加入端确认后，等待游戏接受连接。双方都进入同一对局并能正常交互，才算完成验证。

**弹窗何时会再次出现？** 同一次运行中，连续连接同一个可识别的远端身份时可复用刚确认的目标。下次启动时，上次保存的地址和端口用于预填。已进入主机流程后，向外发出的部分邀请或握手流量仍交给 Steam 处理，避免再次弹出加入窗口。

## 独立安装的最小配置

以下示例用于独立 INI。图形版会管理 `[steam]` 设置，无需把示例复制进管理器的数据目录。

### 主机端

主机在 TCP `30001` 等待加入端连接。`27015` 是普通 TCP 流量的示例回退目标，请按游戏实际情况调整。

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
prompt_on_join=true
```

### 加入端

以下配置由弹窗收集目标地址，适配器直接连接主机。加入端无需额外的本地 TCP 或 UDP 转发器。

```ini
[bridge]
role=join

[steam]
enabled=true
prompt_on_join=true
```

如果需要固定目标，在加入端将 `prompt_on_join` 设为 `false`，同时启用 TCP 并配置本机监听端口和主机目标。此时适配器连接本机回环地址上的 TCP 转发器。完整字段见 [配置参考](CONFIG.md)。

## 数据和状态如何流转

主机的 TCP 转发器把入站连接交给本机回环地址上的适配器。适配器识别隧道消息后，将其交给游戏。普通 TCP 连接可以回退到 `tcp.target_host` 和 `tcp.target_port`。

| 阶段 | 现代 SNS | 旧版接口 |
| --- | --- | --- |
| 发起 | `ConnectP2P` 建立连接，携带目标身份与虚拟端口 | `SendP2PPacket` 首次发包时建立会话，等待连接期间暂存数据 |
| 接受 | 主机确认虚拟监听端口，游戏调用 `AcceptConnection` | 主机收到 `P2PSessionRequest_t`，游戏调用 `AcceptP2PSessionWithUser` |
| 收发 | 使用连接或轮询组读取消息，保留连接信息和用户数据 | 按通道查询、读取数据包并返回远端 SteamID |
| 结束 | 通过连接状态回调报告关闭或本地连接失败 | 游戏可关闭会话或通道，取消加入时可能等到游戏自身超时 |

Steam 虚拟端口由游戏决定，与朋友填写的 TCP 监听端口用途不同。隧道按 TCP 顺序交付数据，延迟和丢包时的表现可能与原平台传输不同。

## 排查连接

先查看双方本次启动生成的 `slb.log` 和 `slb_status.txt`。日志中的下列片段可帮助定位连接停在哪一步。

| 现象或日志片段 | 含义与下一步 |
| --- | --- |
| `steam.adapter=unsupported` | 当前原生构建未提供 P2P 适配，核对实际游戏进程位数 |
| `Steam SNS interface acquired` 或 `Steam legacy networking interface acquired` | 已取得对应接口。继续确认真实联机动作是否产生下列记录 |
| `Steam SNS virtual listener` 或 `Steam Matchmaking CreateLobby` | 已观察到建房。确认主机 `tcp.bound_port` 和朋友实际填写的端口 |
| `Steam SNS ConnectP2P` 或 `Steam legacy outbound connection` | 已尝试加入。若出现 `reusing join target`，本次沿用了已确认的地址 |
| `outbound resolve failed` 或 `outbound connect failed` | 依次检查域名能否解析为 IPv4、主机是否在监听以及映射端口是否正确 |
| `unknown virtual port` | 主机未找到游戏请求的虚拟监听端口。确认加入了正确房间，双方游戏版本一致 |
| `steam.adapter.connections` 大于零 | 已有适配器连接。仍不能进入游戏时，核对游戏的接受流程和回调兼容性 |

`steam.adapter=host` 或 `join` 表示启动配置。图形版默认以 `host` 初始化，也可以在同一进程中发起加入。弹窗直连可能不会增加加入端的 `tcp.active_connections`。

## 已知限制

- 手动分发回调、非标准 SDK 封装和不同的连接拓扑可能不兼容。自动化测试不覆盖真实 Steam 账号之间的完整对局。
- 隧道不复现 Steam 证书握手或 SDR 加密。请仅在可信网络和获准使用模组的私人会话中使用。
- 独立 INI 可将 `[steam]` 下的 `enabled` 设为 `false`，同时关闭 Steam 和 EOS 适配。游戏需原本支持直连，才能使用普通 TCP 或 UDP 转发。
