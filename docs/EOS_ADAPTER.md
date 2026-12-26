# EOS P2P 适配

[项目首页](../README.md) · [图形界面指南](GUI.md) · [配置和状态参考](CONFIG.md) · [Steam P2P](SNS_ADAPTER.md)

SteamLanBridge 为使用 Epic Online Services P2P 的 Windows 游戏提供 TCP 隧道。EOS 负责登录、玩家身份、会话和大厅。对局数据按套接字和通道传输。

| 游戏架构 | 游戏使用的运行库 | 模组 |
| --- | --- | --- |
| x64 | `EOSSDK-Win64-Shipping.dll` | x64 |
| Win32 | `EOSSDK-Win32-Shipping.dll` | x86 |

[Epic SDK 版本说明](https://dev.epicgames.com/docs/epic-online-services/release-notes)将 1.18.1.2 列为支持 Win32 的最后一个版本。

## 建房和加入

1. 双方安装模组并启动游戏。房主按游戏原有流程创建房间。
2. 房主打开 `slb_status.txt`，核对 `pid`、`updated` 和 `tunnel.listen`。默认 TCP 端口为 `30001`。将可访问的地址和端口发给朋友。
3. 加入端通过邀请或大厅进入房间。游戏首次向房主调用 `EOS_P2P_SendPacket` 时，在弹窗中分别填写房主地址和端口。
4. 房主游戏接受请求后，双方通过 `steam.adapter.connections` 查看会话数。

Steam 和 EOS 共用 `[steam]` 配置。图形版自动准备运行参数。手动安装时使用[房主示例](../examples/slb_config.host.ini)或[加入端示例](../examples/slb_config.join.ini)。固定地址和弹窗设置见[配置参考](CONFIG.md)。

## 从发包到建立会话

| 阶段 | 游戏与适配器的操作 |
| --- | --- |
| 首次发送 | `EOS_P2P_SendPacket` 提供远端 `ProductUserId`、`SocketId` 和通道，适配器连接房主 |
| 接收请求 | 握手携带加入端身份和套接字信息。游戏调用 `EOS_Platform_Tick` 时，适配器分发已注册的连接请求通知 |
| 接受 | 主机调用 `EOS_P2P_AcceptConnection`，两端进入已连接状态，游戏收到连接建立通知 |
| 收发 | `EOS_P2P_GetNextReceivedPacketSize` 查询长度，`EOS_P2P_ReceivePacket` 读取数据包 |
| 关闭 | `EOS_P2P_CloseConnection` 关闭单个连接，`EOS_P2P_CloseConnections` 关闭对应套接字上的连接 |

## 按日志排查

| 日志或现象 | 下一步 |
| --- | --- |
| `EOS P2P export hooks installed` | 核对加入操作是否触发 `EOS_P2P_SendPacket` |
| `EOS P2P outbound connection` | 在房主日志查找同一时间的入站记录，核对双方填写的端口和映射 |
| `EOS P2P inbound connection`，连接数为零 | 检查游戏是否处理请求、执行 Tick 并接受连接 |
| 已建立连接，游戏仍在同步 | 对照双方的游戏版本、房间、套接字和通道 |
