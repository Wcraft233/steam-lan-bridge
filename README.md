<img align="right" width="96" height="96" alt="" src="https://raw.githubusercontent.com/Wcraft233/steam-lan-bridge/main/tools/icons/bridge.svg">

# SteamLanBridge

[![最新版本](https://img.shields.io/github/v/release/Wcraft233/steam-lan-bridge?label=release)](https://github.com/Wcraft233/steam-lan-bridge/releases/latest)
[![构建状态](https://github.com/Wcraft233/steam-lan-bridge/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/Wcraft233/steam-lan-bridge/actions/workflows/build.yml)
[![MIT 许可证](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

SteamLanBridge 为 Windows 上的 Steam 和 EOS P2P 游戏提供直连隧道。玩家照常使用游戏大厅和好友邀请，加入时填写房主的 IP 地址和端口。

**[下载 Windows x64 图形版](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-Gui-win-x64.zip)**　·　[全部下载与更新记录](https://github.com/Wcraft233/steam-lan-bridge/releases/latest)　·　[使用指南](docs/GUI.md)　·　[反馈问题](https://github.com/Wcraft233/steam-lan-bridge/issues)

图形版支持 **Windows 10 / 11 x64**，自带运行环境，可自动为 32 位和 64 位游戏安装对应模组。

## 和好友开始一局

以下步骤适用于 **Steam / EOS P2P**。玩 **PEAK** 时，请先按 [Photon PUN 2 指南](docs/PHOTON.md) 设置 UDP 直连。

1. **所有玩家安装模组。** 退出游戏，完整解压下载包，运行 `SteamLanBridge.Gui.exe`。选中游戏，点击 **安装模组**。列表里找不到游戏时，点击 **添加本地游戏** 并选择游戏主程序。
2. **房主建房。** 启动游戏，照常创建房间。弹出主机设置时确认 TCP 端口，默认是 `30001`。在管理器中点击 **打开安装目录**，从 `slb_status.txt` 找到 `tunnel.address`，把好友能访问的地址和端口发给他们。
3. **好友加入。** 接受邀请或从大厅进入房间。联机弹窗出现后，在地址栏粘贴房主发来的地址（例如 `192.168.1.50:30001`），核对自动填入的端口，点击 **确定**。

游戏中按 `F8` 可重新打开联机设置。所有好友都填同一个房主地址。使用虚拟局域网时选房主的虚拟网卡地址，使用[端口映射](examples/optional-frp/README.md)时填映射后的外部地址和端口。

## 支持的联机方式

| 游戏使用的接口 | 通过房主传输的数据 | 设置与排查 |
| --- | --- | --- |
| Steam Networking Sockets、旧版 Steam Networking | P2P 消息通过 TCP 隧道收发。旧版接口支持房主在多名客机之间转发消息 | [Steam 联机与《绿色地狱》多人设置](docs/TUNNELS.md#steam-p2p) |
| Epic Online Services（EOS）P2P | 按玩家、套接字和通道传输 P2P 数据包，使用 TCP 隧道 | [EOS 适配与日志](docs/TUNNELS.md#eos-p2p) |
| Photon PUN 2（实验性） | 符合条件的实时状态快照走 UDP，房间、RPC 和可靠消息继续使用 Photon | [PEAK 与其他 PUN 2 游戏](docs/PHOTON.md) |

**不确定游戏用哪种联机方式？** 在详情页选择 **高级启动模式 → 启动诊断模式**，建房或加入一次。退出游戏后，管理器会打开诊断目录，里面有调用链日志 `calls.log` 和方案草稿 `profile.json`。

## 游戏兼容性

在管理器的 **设置 → 兼容性解决方案** 中搜索游戏或 AppID，悬停查看适用性说明。标有红底 **不兼容** 的游戏会在安装模组前显示原因。例如，《为了吾王 II》使用自有对局服务器，无法通过房主直连。

## 文档

- [管理器使用指南](docs/GUI.md) — 安装、更新、快捷键、网络提醒和诊断。
- [加载器安装指南](docs/INTEGRATIONS.md) — 手动安装 BepInEx 5、MelonLoader 或 UE4SS 插件。
- [配置与状态参考](docs/CONFIG.md) — 设置固定房主、查看监听端口和已连接的会话。
- [架构与开发](docs/ARCHITECTURE.md) — 从源码构建、运行测试和打包发布。

[提交问题](https://github.com/Wcraft233/steam-lan-bridge/issues/new) 时，请附上游戏名或 AppID、模组版本、玩家人数，以及哪一步出现了问题。联机故障可附上[诊断日志](docs/GUI.md#诊断和测试方案)。

## 参与项目

- **提交游戏兼容性信息** · 按[清单格式](docs/ARCHITECTURE.md#维护兼容性清单)添加游戏、适用性和原因。只提供适用性时，省略入口点。
- **贡献翻译** · 编辑 [locales](https://github.com/Wcraft233/steam-lan-bridge/tree/main/locales) 中的语言文件并提交 Pull Request。管理器和游戏内提示使用同一份翻译，详见[翻译指南](docs/ARCHITECTURE.md#贡献翻译)。

## 许可证

[MIT](LICENSE)
