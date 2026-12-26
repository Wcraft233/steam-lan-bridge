# SteamLanBridge

SteamLanBridge 为 Windows x64 和 Win32 游戏提供 Steam 和 EOS P2P 隧道。玩家照常登录、建房、邀请好友，加入时填写房主地址和端口。对局消息通过一条 TCP 隧道传输。

**[下载 Windows x64 图形版](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-Gui-win-x64.zip)** · [全部发布包与 SHA-256 校验文件](https://github.com/Wcraft233/steam-lan-bridge/releases/latest) · [图形界面指南](docs/GUI.md)

[Photon PUN 2 房主直连（实验性）](docs/PHOTON.md)适用于 Unity Mono 和 BepInEx 5 游戏，保留 Photon 大厅、邀请和房间服务，全员就绪后由房主通过 UDP 转发非可靠状态同步。

## 第一次使用 Steam 或 EOS 隧道

1. **双方安装模组。** 完整解压图形版，运行 `SteamLanBridge.Gui.exe`。在列表中选择游戏，或点击 **添加本地游戏** 选择游戏主程序。核对路径后点击 **安装模组**。
2. **启动游戏。** 从 Steam、桌面或管理器启动。看到 **已加载** 后，按任意键或点击关闭提示。
3. **房主建房。** 在游戏里创建房间。主机设置中默认监听 TCP `30001`。点击管理器的 **打开安装目录**，从 `slb_status.txt` 读取 `tunnel.address`，把可访问的地址和端口发给朋友。
4. **好友加入。** 接受游戏邀请或从大厅进入房间，在联机弹窗中分别填写房主地址和端口，点击 **确定**。

## 加入端填什么地址？

| 网络环境 | 地址栏 | 端口栏 |
| --- | --- | --- |
| 同一局域网 | 房主的局域网地址，如 `192.168.1.50` | `30001` |
| 虚拟局域网 | 房主的虚拟网卡 IPv4 地址 | `30001` |
| 已将 `play.example.com:41001` 映射至房主的 `30001` | `play.example.com` | `41001` |

多网卡电脑按双方所在网络选择房主的 IPv4 地址。使用外部映射时，参见 [FRP 配置示例](examples/optional-frp/README.md)。

## 支持的联机接口

图形版运行在 64 位 Windows 上，根据游戏进程选择 x64 或 x86 模组。两种架构共用隧道协议。Win32 版 EOS 适用于使用 1.18.1.2 或更早版本 SDK 的游戏。

| 对局数据接口 | 加入时机 | 指南 |
| --- | --- | --- |
| Steam Networking Sockets | 游戏发起 `ConnectP2P` | [Steam P2P](docs/SNS_ADAPTER.md) |
| 旧版 Steam Networking | 游戏首次向目标 SteamID 发包 | [旧版会话与通道](docs/SNS_ADAPTER.md) |
| Photon PUN 2 | 进入同一房间并完成配对 | [通用指南](docs/PHOTON.md) · [PEAK](docs/PEAK.md) |
| Epic Online Services P2P | 游戏首次向房主调用 `EOS_P2P_SendPacket` | [EOS P2P](docs/EOS_ADAPTER.md) |

## 管理与开发

- [图形界面指南](docs/GUI.md)介绍界面语言、管理器更新、更新代理、兼容性清单和诊断日志导出。
- [配置和状态参考](docs/CONFIG.md)提供房主、加入端及端口检测的 INI 示例，说明怎样查看已建立的会话。
- [加载器集成](docs/INTEGRATIONS.md)列出 BepInEx 5、MelonLoader 和 UE4SS 的安装目录。
- [架构与开发](docs/ARCHITECTURE.md)介绍隧道、构建、测试和发布流程。

## 许可

[MIT](LICENSE)
