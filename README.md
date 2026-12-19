# SteamLanBridge

把 Windows 上只支持 Steam 联机的游戏，变成可以通过局域网 IP 直连的游戏；跨公网时，在主机外使用 FRP 等端口映射，加入端填入映射后的域名/IP 和端口即可联机。

## 能做什么

- **把 Steam 联机变成 IP 直连**：原本只能在游戏里走 Steam 联机的 Windows 游戏，可以通过局域网 `IP:端口` 直连；配合 FRP 等外部端口映射即可跨公网联机。
- **主机端直连**：把本机游戏监听的端口开放为 `本机 IP:端口`，供朋友直接连接。
- **加入端连接**：在本机监听游戏需要的端口，转发到对方填写的直连 IP/域名和端口。
- **TCP / UDP 独立配置**：两种协议分别启用、分别设置端口和地址。
- **自动检测**：查看游戏进程使用的 TCP 监听端口、UDP 绑定端口和实际转发情况。
- **桌面 GUI**：扫描 Steam 游戏库或手动添加 exe，识别 x86 / x64，基础识别 Unity、Unreal Engine、Godot，按位数安装模组，支持启动游戏、编辑配置和卸载模组。
- **联机提示**：直连桥开始转发时，GUI 在屏幕右上角显示约 4 秒的“已接管联机转发”提示。
- **Steam P2P 接管**：保留真实 Steam 登录、好友和大厅；在游戏建立 Steam P2P 联机时，把数据连接改走已经配好的直连桥。适用于只提供 Steam 大厅入口的游戏（x64，实验性）。
- **多种加载方式**：`slb_launch.exe` 启动器；BepInEx 5、MelonLoader 0.7.3、UE4SS 加载外壳。

## 下载

以下链接直接下载最新 Release 中的对应文件。

### 图形界面

- [SteamLanBridge-Gui-win-x64.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-Gui-win-x64.zip)：图形界面，内含 x64 和 x86 两套模组文件。

### 手动安装

- [SteamLanBridge-x64.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-x64.zip)：用于 64 位游戏。
- [SteamLanBridge-Win32.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-Win32.zip)：用于 32 位游戏。

### 引擎外壳（可选）

- [SteamLanBridge-BepInEx5-x64.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-BepInEx5-x64.zip) / [x86 版](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-BepInEx5-x86.zip)：BepInEx 5 外壳。
- [SteamLanBridge-MelonLoader-x64.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-MelonLoader-x64.zip) / [x86 版](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-MelonLoader-x86.zip)：MelonLoader 0.7.3 外壳。
- [SteamLanBridge-UE4SS.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-UE4SS.zip)：UE4SS x64 外壳。

## 手动安装与配置

### 1. 准备文件

下载与游戏位数一致的 `SteamLanBridge-x64.zip` 或 `SteamLanBridge-Win32.zip`，解压到单独目录，例如 `C:\SLB\x64\`。目录中至少有 `slb_launch.exe` 和 `SteamLanBridge.dll`。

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

## Steam P2P 接管怎么配

在主机端和加入端的配置文件里都加入：

```ini
[steam]
enabled=true
```

要求 `[tcp] enabled=true`。在 GUI 的“编辑配置”里勾选“接管 Steam P2P（保留 Steam 登录与大厅，x64）”效果相同。

- 主机端继续按主机端配置：`listen_port` 是对外直连端口；启用接管后，TCP 目标端口由模组内部使用。
- 加入端继续填写对方的直连地址：`target_host`、`target_port` 仍是主机的直连地址。
- 只支持 x64 Steamworks 游戏、主机作为服务端 / 加入端调用 `ConnectP2P` 的模式。详细说明见 [docs/SNS_ADAPTER.md](docs/SNS_ADAPTER.md)。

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
| `[steam]` | `enabled` | 是否启用 Steam P2P 接管 |

## 配置放在哪里

- **手动安装的模组**：`slb_config.ini` 放在 `SteamLanBridge.dll` 旁边。
- **GUI 安装的模组**：`%LOCALAPPDATA%\SteamLanBridge\installs\<游戏>\slb_config.ini`，点击“编辑配置”修改。
- **BepInEx / MelonLoader / UE4SS 外壳**：`slb_config.ini` 放在外壳目录中 `SteamLanBridge.dll` 旁边；安装方法见 [docs/INTEGRATIONS.md](docs/INTEGRATIONS.md)。

## 图形界面怎么用

解压 `SteamLanBridge-Gui-win-x64.zip`，运行 `SteamLanBridge.Gui.exe`。

1. 程序自动扫描 Steam 游戏；点击“扫描 Steam 游戏”可刷新，点击“添加游戏…”可手动选择游戏 exe。
2. 选择列表里的游戏，右侧显示位数、引擎和安装状态。
3. 点击“安装模组”。程序按位数复制 x64 / x86 模组文件、启动器和默认配置到 `%LOCALAPPDATA%\SteamLanBridge\installs\<游戏>`。
4. 点击“编辑配置”，填写本机角色、TCP / UDP 开关、监听端口、目标直连地址和端口，保存。
5. 点击“启动游戏”。
6. 不再使用时点击“卸载模组”。它删除安装目录中的模组、配置和状态文件，游戏本体不受影响。

“编辑配置”窗口填写的内容：

| 项目 | 主机端怎么填 | 加入端怎么填 |
|---|---|---|
| 本机角色 | 主机端 | 加入端 |
| TCP / UDP | 游戏实际使用的协议 | 与主机保持一致 |
| 监听地址 | 默认 `0.0.0.0` | 默认 `127.0.0.1` |
| 监听端口 | 对外给朋友连接的端口 | 游戏在本机连接的端口 |
| 目标地址 | 默认 `127.0.0.1` | 对方的直连 IP 或域名 |
| 目标端口 | 游戏在本机监听的端口 | 对方的直连端口 |
| Steam P2P 接管 | 需要时勾选 | 需要时勾选，并启用 TCP |

详细说明见 [docs/GUI.md](docs/GUI.md) 和 [docs/CONFIG.md](docs/CONFIG.md)。

## 注意

- 主机端口用于公网时，请用防火墙或云安全组限制来源；外部端口映射请开启认证和 TLS。公开链路建议叠加 VPN 或可信隧道。
- 模组会注入游戏进程。带反作弊的游戏可能阻止加载，请先确认游戏 EULA 与反作弊规则；仅用于你合法拥有的游戏和私人联机房间。
- 本项目与 Valve、Steam、FRP 官方均无关联。

## License

[MIT](LICENSE)
