# Steam P2P 适配

[项目首页](../README.md) · [图形界面指南](GUI.md) · [配置和状态参考](CONFIG.md) · [EOS P2P](EOS_ADAPTER.md)

Steam 负责登录、好友、邀请和大厅。SteamLanBridge 在 Windows x64 和 Win32 游戏中通过 TCP 隧道传送房主与加入端之间的 P2P 消息。

Win32 游戏使用 `steam_api.dll`，x64 游戏使用 `steam_api64.dll`。图形版按游戏主程序位数选取模组。

## 建房和加入

1. 双方登录 Steam，安装模组并启动游戏。
2. 房主在游戏中创建房间。首次调用 `CreateListenSocketP2P` 或 `CreateLobby` 时会触发主机设置。确认 TCP 监听端口，默认 `30001`。取消后保留当前端口，下次建房再询问。确认后再次建房时，右上角显示当前端口。按 `F8` 重新打开设置，可在管理器的 **设置 → 通用** 中换键。
3. 房主从 `slb_status.txt` 读取 `tunnel.address`，将地址和端口发给朋友。使用端口映射时提供外部地址和端口。
4. 加入端通过游戏原有的邀请或大厅加入。游戏发起 P2P 请求时在地址栏粘贴 `IP:端口` 或 `域名:端口`，点击 **确定**。
5. 房主游戏接受连接后，双方在 `steam.adapter.connections` 中查看已连接会话数。

本次运行中，连续连接同一个可识别的远端身份时复用已确认的地址。手动安装用户可使用[房主配置](../examples/slb_config.host.ini)或[加入端配置](../examples/slb_config.join.ini)。固定房主的设置见[配置参考](CONFIG.md)。

## 三人及以上联机

《绿色地狱》（Green Hell，AppID `815370`）使用 Steam 旧版 P2P 接口。房主和所有加入端都需要升级游戏里的模组。每位加入端填写同一个房主的地址和端口。

加入端先与房主建立连接。房主游戏接受两名玩家后，桥接会按目标 SteamID 转发两人之间的消息。接收方仍按原玩家的 SteamID 和通道读取，房主自己的游戏不会收到这份消息。客机之间共用各自到房主的隧道，无需互相开放端口。房主和旧版模组之间仍能使用原来的双人连接。

## 两类 Steam 接口

| 阶段 | `ISteamNetworkingSockets` | `ISteamNetworking` |
| --- | --- | --- |
| 接口版本 | v013、v012、v011、v009 | v006、v005 |
| 发起 | `ConnectP2P` 提交远端身份和虚拟端口 | 首次调用 `SendP2PPacket` 时建立会话，暂存待发送数据 |
| 接受 | 房主匹配虚拟监听端口，游戏调用 `AcceptConnection` | 游戏收到 `P2PSessionRequest_t`，调用 `AcceptP2PSessionWithUser` |
| 收发 | 通过连接或轮询组读取消息 | 按通道读取数据包并返回远端 SteamID |
| 结束 | 连接状态回调报告关闭 | 游戏关闭会话或通道 |

游戏指定的虚拟端口用于匹配房间内的监听对象。玩家在弹窗中填写的 TCP 端口用于连接房主的隧道。

## 按日志排查

打开双方的 `slb.log`，按同一次建房与加入的时间核对以下记录。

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
