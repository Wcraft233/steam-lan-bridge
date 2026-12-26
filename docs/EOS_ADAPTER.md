# EOS P2P 适配

[项目首页](../README.md) · [图形界面指南](GUI.md) · [配置和状态参考](CONFIG.md) · [Steam P2P](SNS_ADAPTER.md)

这条路径面向实际使用 Epic Online Services（EOS）P2P 收发数据的 **Windows x64 游戏**。适配器保留平台的登录、玩家身份、会话和大厅逻辑，将匹配的 P2P 数据包通过 TCP 隧道交给对端。

## 先确认三个条件

| 条件 | 如何判断 |
| --- | --- |
| 两端都能运行原生模组 | 双方都使用受支持的 Windows x64 游戏进程，并已看到模组加载提示 |
| 游戏使用受支持的 EOS SDK | 当前适配器识别动态加载的 `EOSSDK-Win64-Shipping.dll`。其他文件名或静态链接的 SDK 可能无法识别 |
| 对局数据实际经过 EOS P2P | 加入时游戏调用 `EOS_P2P_SendPacket`。只有 EOS 登录或大厅功能的游戏可能通过 Steam、Photon 或专用服务器传输对局数据 |

跨平台大厅中的各个参与端仍需满足上述条件。当前版本没有提供游戏主机或移动设备客户端。自动化测试尚未覆盖真实 EOS 跨平台对局。

## 建房和加入

### 主机端

1. 通过游戏正常创建房间。仅有 EOS 建房事件时可能不会出现 Steam 主机设置窗口。
2. 打开安装目录中的 `slb_status.txt`，确认 `updated` 和 `pid` 对应当前游戏，再读取 `tcp.bound_port`。图形版首次默认端口是 `30001`。
3. 将朋友能够访问的主机地址和 TCP 端口发给对方。若使用外部端口映射，提供映射后的端口。

### 加入端

1. 通过游戏的邀请或大厅进入目标房间。首次向对应玩家发送 EOS P2P 数据时，程序尝试建立连接。
2. 在出现的加入弹窗中分别填写主机的 IPv4 地址或域名、TCP 端口。目标已在本次运行中确认过时，程序可能直接复用。
3. 等待主机游戏接受请求。双方检查游戏内状态，并用 `steam.adapter.connections` 辅助判断。

## 独立配置

EOS 和 Steam P2P 共用 `[steam]`，没有单独的 `[eos]` 开关。图形版已自动准备设置。手动安装可使用 [Steam P2P 指南中的主机端和加入端配置](SNS_ADAPTER.md)。

| 情况 | 要求 |
| --- | --- |
| 主机接收隧道连接 | `role=host`、`steam.enabled=true`、`tcp.enabled=true`，并配置有效的 TCP 监听端口和回退目标 |
| 加入端通过弹窗直连 | `role=join`、`steam.enabled=true`、`steam.prompt_on_join=true`。可省略加入端本地 TCP 和 UDP 转发器 |
| 关闭适配器 | 独立 INI 中设置 `steam.enabled=false`，同时影响 EOS 和 Steam |

EOS 隧道依赖 TCP。仅为这条路径配置端口映射时，无需另外映射 UDP。`steam.adapter` 和 `steam.adapter.connections` 同样用于 EOS，字段名不反映游戏的发行平台。

## 连接如何建立

| 阶段 | 游戏和适配器的行为 |
| --- | --- |
| 首次发送 | 加入端调用 `EOS_P2P_SendPacket`，适配器记录远端 `ProductUserId`、`SocketId` 和通道，后台连接主机 |
| 主机收到请求 | 隧道握手带入加入端身份和套接字信息。游戏调用 `EOS_Platform_Tick` 时，适配器分发已注册的连接请求通知 |
| 游戏接受 | 主机调用 `EOS_P2P_AcceptConnection`。两端进入已连接状态，并向游戏分发连接建立通知 |
| 数据收发 | 数据帧保留套接字与通道信息。游戏用 `EOS_P2P_GetNextReceivedPacketSize` 查询长度，用 `EOS_P2P_ReceivePacket` 取包 |
| 关闭 | 处理 `EOS_P2P_CloseConnection` 和 `EOS_P2P_CloseConnections`。未匹配的会话仍由原 SDK 处理 |

主机请求通知中的本地身份来自游戏注册回调时提供的 `LocalUserId`。远端身份由对方的产品用户 ID 还原。适配器支持连接请求和连接建立通知的注册与移除，尚未合成连接关闭和中断通知。依赖这些通知恢复会话的游戏可能出现重连问题。

## 从日志判断进度

| 现象 | 检查方法 |
| --- | --- |
| 已登录 EOS，却没有弹窗 | 在 `slb.log` 中查找 `EOS P2P export hooks installed`。这条记录只说明接口适配已尝试初始化，还需确认游戏确实发送了 P2P 数据 |
| 出现 `EOS P2P outbound connection`，主机没有入站记录 | 检查加入端的解析或连接错误，核对主机实际端口和外部映射 |
| 主机出现 `EOS P2P inbound connection`，连接数仍为零 | 数据已到达主机。继续检查游戏是否处理连接请求、执行 Tick 并接受连接 |
| 已连接但游戏未完成同步 | 对照游戏版本、房间、通道以及实际传输方式。部分游戏可能混用多种网络服务 |
| 玩家退出后无法重新加入 | 记录断开、重连的先后顺序及两端日志，留意关闭和中断通知的限制 |

报告问题时请隐去日志中的 `ProductUserId`、网络地址和本机路径。
