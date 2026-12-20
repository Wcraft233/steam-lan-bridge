# SteamLanBridge

把 Windows 上只支持 Steam 联机的游戏，变成可以通过局域网 IP 直连的游戏；跨公网时，在主机外使用 FRP 等端口映射，加入端填入映射后的域名/IP 和端口即可联机。

## 能做什么

- **把 Steam 联机变成 IP 直连**：原本只能在游戏里走 Steam 联机的 Windows 游戏，可以通过局域网 `IP:端口` 直连；配合 FRP 等外部端口映射即可跨公网联机。
- **主机端直连**：把本机游戏监听的端口开放为 `本机 IP:端口`，供朋友直接连接。
- **加入端连接**：在本机监听游戏需要的端口，转发到对方填写的直连 IP/域名和端口。
- **TCP / UDP 独立配置**：两种协议分别启用、分别设置端口和地址。
- **自动检测**：查看游戏进程使用的 TCP 监听端口、UDP 绑定端口和实际转发情况。
- **桌面 GUI**：扫描 Steam 游戏库或手动添加 exe，识别 x64 或 Win32，基础识别 Unity、Unreal Engine、Godot，安装对应的模组，支持启动游戏、编辑配置和卸载模组。
- **Steam / EOS P2P 接管**：保留真实平台登录、好友和大厅；在游戏建立 Steam 或 EOS P2P 联机时，把数据连接改走已经配好的直连桥，也可以在加入时弹窗输入主机的直连 IP / 域名和端口。适用于只提供平台大厅入口的 x64 游戏（实验性）。
- **多种加载方式**：`slb_launch.exe` 启动器；BepInEx 5、MelonLoader 0.7.3、UE4SS 加载外壳。

## 下载

以下链接直接下载最新 Release 中的对应文件。

### 图形界面

- [SteamLanBridge-Gui-win-x64.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-Gui-win-x64.zip)：图形界面，内含 x64 和 Win32 两套模组文件。

### 手动安装

- [SteamLanBridge-x64.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-x64.zip)：用于 x64 游戏。
- [SteamLanBridge-Win32.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-Win32.zip)：用于 Win32 游戏。

### 引擎外壳（可选）

- [SteamLanBridge-BepInEx5-x64.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-BepInEx5-x64.zip) / [Win32 版](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-BepInEx5-x86.zip)：BepInEx 5 外壳。
- [SteamLanBridge-MelonLoader-x64.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-MelonLoader-x64.zip) / [Win32 版](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-MelonLoader-x86.zip)：MelonLoader 0.7.3 外壳。
- [SteamLanBridge-UE4SS.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-UE4SS.zip)：UE4SS x64 外壳。

## 手动安装与配置

### 1. 准备文件

根据游戏选择 `SteamLanBridge-x64.zip` 或 `SteamLanBridge-Win32.zip`，解压到单独目录，例如 `C:\SLB\x64\`。目录中至少有 `slb_launch.exe` 和 `SteamLanBridge.dll`。

把 [examples/slb_config.host.ini](examples/slb_config.host.ini) 或 [examples/slb_config.join.ini](examples/slb_config.join.ini) 复制为同目录的 `slb_config.ini`，再按下面对应角色修改。

### 2. 主机端配置

```ini
[bridge]
role=host

[tcp]
enabled=true
listen_host=0.0.0.0
listen_port=30001          ; 给朋友连接的直连端口
target_host=127.0.0.1
target_port=27015          ; 游戏在本机监听的 TCP 端口

[udp]
enabled=true
listen_host=0.0.0.0
listen_port=30002          ; 给朋友连接的直连端口
target_host=127.0.0.1
target_port=27015          ; 游戏在本机监听的 UDP 端口
```

只需要启用游戏实际使用的协议。不知道用哪种时，把 TCP 和 UDP 都设为 `enabled=false`，用 [examples/slb_config.detect-only.ini](examples/slb_config.detect-only.ini) 运行一次，再查看 `slb_status.txt`。

### 3. 加入端配置

```ini
[bridge]
role=join

[tcp]
enabled=true
listen_host=127.0.0.1
listen_port=27015          ; 游戏在本机连接的端口
target_host=192.168.1.50    ; 对方直连 IP 或域名
target_port=30001           ; 对方 TCP 直连端口

[udp]
enabled=true
listen_host=127.0.0.1
listen_port=27015           ; 游戏在本机连接的端口
target_host=192.168.1.50    ; 对方直连 IP 或域名
target_port=30002           ; 对方 UDP 直连端口
```

启动游戏后，在游戏的直连 IP / 局域网联机界面填写 `127.0.0.1:27015`。同局域网时 `target_host` 填主机的局域网 IP；跨公网时填主机的公网 IP 或外部端口映射后的域名/IP。

### 4. 启动游戏

先登录 Steam，再执行：

```powershell
.\slb_launch.exe --game "D:\SteamLibrary\steamapps\common\MyGame\Game.exe"
```

也可以用 `--config "C:\SLB\host.ini"` 指定其他位置的配置，或设置环境变量 `SLB_CONFIG`。运行后同目录的 `slb_status.txt` 显示检测结果和直连地址，`slb.log` 记录启动和错误信息。

### 5. 主机在内网时

先在程序外把主机的直连监听端口映射到公网，再把映射后的域名/IP 和端口填进加入端的 `target_host`、`target_port`。

- FRP 等映射工具的示例在 [examples/optional-frp](examples/optional-frp)。
- 也可以使用 nginx stream、云服务器端口转发、WireGuard 或 ZeroTier 虚拟局域网。

## Steam / EOS P2P 接管怎么配

接管支持现代 `ISteamNetworkingSockets`（v011–v013）、旧版 `ISteamNetworking` v006（PlateUp 等使用 `SendP2PPacket` 的游戏）和 EOS P2P（跨平台联机游戏）。角色仍按 `[bridge] role` 手动选择。`[steam]` 的两个开关默认启用，EOS 共用同一个开关，不需要单独配置：

```ini
[steam]
enabled=true
prompt_on_join=true
```

需要关闭时把对应项设为 `false`。在 GUI 的“编辑配置”里，“接管 Steam / EOS P2P（保留登录和大厅，x64）”和“加入游戏时询问直连 IP / 域名和端口”默认勾选。

### 主机端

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

主机端的 `listen_port` 是给朋友或 FRP 连接的端口；`target_host=127.0.0.1`、`target_port=27015` 用于普通直连回退。主机在内网时，只在主机端运行 FRP，把公网端口映射到 `listen_port`，再把公网域名/IP 和端口给朋友。FRP 只需要映射 TCP；加入端不需要运行 FRP。

### 加入时输入直连地址

加入端使用弹窗时，TCP/UDP 可以都不启用，最小配置为：

```ini
[bridge]
role=join

[steam]
enabled=true
prompt_on_join=true
```

在 GUI 中选择“加入端”会把目标地址和端口清空，并关闭 TCP/UDP；对应弹窗开关默认勾选。选择“主机端”时目标地址默认填 `127.0.0.1`。

在 Steam 点击“加入游戏”后，游戏发起 Steam P2P 连接时会弹出“SteamLanBridge 加入联机”窗口，填写主机的直连 IP 或域名和端口，点击“连接”即可。输入框支持域名，端口范围 1–65535；如果配置里有 `target_host`、`target_port` 会预填，并记住本次运行中上次输入的地址。点击“取消”时，这次游戏连接以失败结束。

主机端不需要 `prompt_on_join`。使用 FRP 等端口映射时，加入端填映射后的公网域名或 IP 和端口。详细说明见 [docs/SNS_ADAPTER.md](docs/SNS_ADAPTER.md)。

### EOS 跨平台游戏

EOS 适配会自动识别游戏加载的 `EOSSDK-Win64-Shipping.dll`，拦截 `EOS_P2P_SendPacket`、`EOS_P2P_GetNextReceivedPacketSize`、`EOS_P2P_ReceivePacket`、`EOS_P2P_AcceptConnection` 和连接请求/建立通知。EOS 登录、会话和大厅保持原样；只有游戏实际使用 EOS P2P 发包时才会被接管。配置方式与上面的主机端/加入端相同，FRP 仍只需要主机端运行。详见 [docs/EOS_ADAPTER.md](docs/EOS_ADAPTER.md)。

## 配置项

| 配置段 | 键 | 说明 |
|---|---|---|
| `[bridge]` | `role` | `host`（主机端）或 `join`（加入端） |
| `[bridge]` | `log_level` | `debug` / `info` / `warn` / `error` |
| `[tcp]`、`[udp]` | `enabled` | 是否启用该协议 |
| `[tcp]`、`[udp]` | `listen_host` | 监听地址；主机端默认 `0.0.0.0`，加入端默认 `127.0.0.1` |
| `[tcp]`、`[udp]` | `listen_port` | 监听端口 |
| `[tcp]`、`[udp]` | `target_host` | 目标 IP 或域名；主机端默认 `127.0.0.1`，加入端填对方直连地址 |
| `[tcp]`、`[udp]` | `target_port` | 目标端口 |
| `[tcp]`、`[udp]` | `connect_timeout_ms` | 连接超时，默认 `3000` |
| `[udp]` | `idle_timeout_sec` | UDP 空闲会话回收时间，默认 `120` |
| `[detect]` | `enabled` / `interval_ms` | 是否检测及检测间隔 |
| `[detect]` | `min_port` / `max_port` | 检测的端口范围 |
| `[detect]` | `exclude_ports` | 不显示的端口，例如 `27036,27060` |
| `[steam]` | `enabled` | 是否启用 Steam / EOS P2P 接管，默认 `true`（TCP 未启用且未显式设置时自动关闭） |
| `[steam]` | `prompt_on_join` | 加入端在游戏发起 Steam / EOS P2P 连接时弹窗输入直连 IP / 域名和端口，默认 `true` |

## 配置放在哪里

- **手动安装的模组**：`slb_config.ini` 放在 `SteamLanBridge.dll` 旁边。
- **GUI 安装的模组**：`%LOCALAPPDATA%\SteamLanBridge\installs\<游戏>\slb_config.ini`，点击“编辑配置”修改。
- **BepInEx / MelonLoader / UE4SS 外壳**：`slb_config.ini` 放在外壳目录中 `SteamLanBridge.dll` 旁边；安装方法见 [docs/INTEGRATIONS.md](docs/INTEGRATIONS.md)。

## 注意

- 主机端口用于公网时，请用防火墙或云安全组限制来源；外部端口映射请开启认证和 TLS。公开链路建议叠加 VPN 或可信隧道。
- 模组会注入游戏进程。带反作弊的游戏可能阻止加载，请先确认游戏 EULA 与反作弊规则；仅用于你合法拥有的游戏和私人联机房间。
- 本项目与 Valve、Steam、FRP 官方均无关联。

## License

[MIT](LICENSE)
