# SteamLanBridge

[![Build](https://github.com/Wcraft233/steam-lan-bridge/actions/workflows/build.yml/badge.svg)](https://github.com/Wcraft233/steam-lan-bridge/actions/workflows/build.yml)

Windows 游戏的 TCP/UDP 直连联机 Mod：主机端把游戏端口开放为一个可直连的 IP:端口，加入端填入对方的直连 IP/域名和端口。

主机可被朋友直接访问时，加入端填主机的 IP 和端口。主机位于内网时，可先在程序外用 [FRP 等工具](examples/optional-frp) 映射端口，再把映射后的域名和端口填入加入端。

桌面 GUI 可扫描 Steam 游戏或手动添加 exe，读取 PE 头判断 x86/x64，按位数安装模组，并管理启动、配置和卸载。引擎列提供 Unity、Unreal Engine、Godot 的基础探测，探测接口为后续引擎适配预留。

可选的 Steam P2P 接管会在真实 Steam 完成登录后替换 `ISteamNetworkingSockets` 的数据面，让只提供 Steam 大厅入口的游戏也走直连桥（x64 实验性）。Unity 和 Unreal 工程提供 [BepInEx 5、MelonLoader 0.7 / UE4SS 外壳](docs/INTEGRATIONS.md)。

## 功能

- 桌面 GUI：扫描 Steam 游戏库、手动添加可执行文件、位数识别、引擎基础探测、安装/卸载模组。
- GUI 内编辑角色、TCP/UDP 端口、直连地址和 Steam P2P 接管开关；桥开始转发时在屏幕右上角显示临时提示。
- 在游戏进程中加载 `SteamLanBridge.dll`。
- **TCP 与 UDP 独立配置**：分别设置直连监听端口、目标地址与目标端口。
- **直连地址显示**：主机状态文件输出 `direct.tcp` / `direct.udp`，例如 `192.168.1.50:30001`；加入端把填写的域名与端口解析后写入同名字段。
- **协议检测**：轮询游戏进程的 IPv4 套接字表，把 TCP 监听端口、连接情况、UDP 绑定端口和桥接流量写入状态文件及日志。
- **主机 / 加入端对称模型**：
  - 主机：`本机直连端口 -> 127.0.0.1:游戏端口`
  - 加入端：`127.0.0.1:游戏期望端口 -> 对方直连 IP/域名:端口`
- 用 `slb_launch.exe` 把 DLL 注入游戏；也可在启动前设置 `SLB_CONFIG`，由 Mod Loader 加载 DLL。
- 实验性 Steam SNS 接管：保留真实 Steam 登录、好友和大厅，把 `ConnectP2P`、消息、轮询组和连接状态回调转到同一条直连桥。详见 [docs/SNS_ADAPTER.md](docs/SNS_ADAPTER.md)。
- BepInEx 5、MelonLoader 0.7.3（Unity x64/x86）和 UE4SS（Unreal x64）加载外壳。详见 [docs/INTEGRATIONS.md](docs/INTEGRATIONS.md)。

## 链路

```text
主机 PC（房主）                                          加入端 PC
┌────────────────────┐                                  ┌────────────────────┐
│ 游戏（主机/服务端）  │                                  │ 游戏（客户端）      │
│ 127.0.0.1:27015    │                                  │ 连接 127.0.0.1:    │
└─────────┬──────────┘                                  │      27015          │
          │ TCP / UDP                                   └─────────┬──────────┘
          ▼                                                       ▼
┌────────────────────┐   直连 IP:30001/TCP, 30002/UDP    ┌────────────────────┐
│ SteamLanBridge     │ ◄──────────────────────────────── │ SteamLanBridge     │
│ host 模式          │     （同 LAN 或公网直连地址）       │ join 模式          │
└────────────────────┘                                  └────────────────────┘
```

主机没有公网直连地址时，可先在程序外用 FRP、云服务器端口转发或 VPN 等工具映射端口，再把映射后的地址填进加入端。

## 图形界面（推荐）

从 [Releases](https://github.com/Wcraft233/steam-lan-bridge/releases) 下载 `SteamLanBridge-Gui-win-x64.zip`，解压后运行 `SteamLanBridge.Gui.exe`。压缩包自带 x64 和 x86 两套模组文件。

1. 程序启动后自动扫描 Steam 库；可随时点击“扫描 Steam 游戏”刷新，或点击“添加游戏…”选择不在 Steam 库中的 exe。
2. 在左侧列表选择游戏，右侧显示位数、引擎和状态。要操作未出现在列表里的游戏，使用“添加游戏…”。
3. 点击“安装模组”，程序按游戏位数选择 x64 或 x86 模组文件，连同启动器和默认配置复制到 `%LOCALAPPDATA%\SteamLanBridge\installs\<游戏>`。
4. 点击“编辑配置”，在窗口中填写角色、启用的 TCP/UDP 协议、监听端口、目标直连 IP/域名与端口、超时和 Steam P2P 接管开关，保存后写入 `slb_config.ini`。
5. 点击“启动游戏”通过模组启动。桥检测到连接并开始转发时，屏幕右上角显示约 4 秒的“已接管联机转发”提示，可点击关闭；独占全屏下可能被游戏遮住，建议使用窗口化或无边框窗口。
6. 已安装的游戏可点击“卸载模组”，删除安装目录中的模组、配置和状态文件；游戏本体不受影响。

详细说明见 [docs/GUI.md](docs/GUI.md)。

## 手动配置

### 1. 下载对应位数的发布包

到 [Releases](https://github.com/Wcraft233/steam-lan-bridge/releases) 下载与游戏位数一致的包：

- `SteamLanBridge-x64.zip`
- `SteamLanBridge-Win32.zip`

`slb_launch.exe`、`SteamLanBridge.dll` 与游戏必须位数一致。把这两个文件放到同一个目录，例如 `C:\SLB\x64\`，再把示例配置复制为同目录的 `slb_config.ini`。

### 2. 主机端：开放直连端口

复制 [examples/slb_config.host.ini](examples/slb_config.host.ini) 为 `slb_config.ini`，按游戏实际端口修改：

```ini
[bridge]
role=host

[tcp]
enabled=true
listen_host=0.0.0.0
listen_port=30001          ; 模组向朋友开放的直连端口
target_host=127.0.0.1
target_port=27015          ; 游戏在本机监听的 TCP 端口

[udp]
enabled=true
listen_host=0.0.0.0
listen_port=30002          ; 模组向朋友开放的直连端口
target_host=127.0.0.1
target_port=27015          ; 游戏在本机监听的 UDP 端口
```

> 只有游戏实际使用的协议才需要启用。未知时先把两个 `enabled=false`，使用 [examples/slb_config.detect-only.ini](examples/slb_config.detect-only.ini) 跑一遍，再看状态文件里的检测结果。

先登录 Steam，再启动游戏：

```powershell
.\slb_launch.exe --game "D:\SteamLibrary\steamapps\common\MyGame\Game.exe"
```

也可以使用 `--config "C:\SLB\host.ini"` 把配置放在其他目录。启动后查看同目录的 `slb_status.txt` 和 `slb.log`：

```text
bridge.mode=direct-connect
role=host
tcp.listen=0.0.0.0:30001
tcp.target=127.0.0.1:27015
udp.listen=0.0.0.0:30002
udp.target=127.0.0.1:27015
direct.tcp=192.168.1.50:30001
direct.udp=192.168.1.50:30002
detected.tcp=yes
detected.tcp_listeners=27015
detected.udp=yes
detected.udp_ports=27015
detected.summary=TCP:yes UDP:yes
forwarded.active_protocols=(no traffic yet)
```

状态文件里的 `direct.tcp` / `direct.udp` 是这台主机的直连地址。同 LAN 的朋友直接填写；跨公网时，填写主机的公网地址或外部映射后的地址。

这表示当前游戏进程拥有对应 TCP/UDP 套接字；之后 `forwarded.active_protocols` 会在真实转发后显示 `TCP`、`UDP`，可与 `tcp.bytes_forwarded` / `udp.bytes_forwarded` 相互核对。

### 3. 加入端：填写直连 IP/域名和端口

复制 [examples/slb_config.join.ini](examples/slb_config.join.ini) 为 `slb_config.ini`，把 `target_host` 改成对方的直连 IP 或域名，`target_port` 改成对方的直连端口：

```ini
[bridge]
role=join

[tcp]
enabled=true
listen_host=127.0.0.1
listen_port=27015          ; 本机游戏连接的端口
target_host=192.168.1.50    ; 对方的直连 IP 或域名
target_port=30001           ; 对方的 TCP 直连端口

[udp]
enabled=true
listen_host=127.0.0.1
listen_port=27015          ; 本机游戏连接的端口
target_host=192.168.1.50    ; 对方的直连 IP 或域名
target_port=30002           ; 对方的 UDP 直连端口
```

加入端也通过 `slb_launch.exe` 启动游戏。游戏里连接 `127.0.0.1:27015`；在游戏的直连 IP/局域网联机界面里也填 `127.0.0.1:27015`。

加入端状态文件会显示它实际使用的直连地址：

```text
role=join
direct.tcp=192.168.1.50:30001
direct.udp=192.168.1.50:30002
```

同局域网时 `target_host` 填主机的 `direct.tcp` 里的 IP；跨公网时填主机公网 IP，或你在程序外做端口映射后得到的公网域名/IP。

### 4. 主机在内网时：外部端口映射

主机无法被朋友直接访问时，可在程序外用 FRP 等工具把 `listen_port` 映射到公网：

- 主机运行外部 `frpc`，把公网 `remotePort` 转发到主机的 `listen_port`；
- 加入端把公网服务器的域名/IP 填进 `target_host`，把 `remotePort` 填进 `target_port`；
- FRP 客户端只运行在主机上，加入端填写映射后的域名/IP 和端口。

FRP 示例在 [examples/optional-frp](examples/optional-frp)：

- [frpc-host.toml](examples/optional-frp/frpc-host.toml)（FRP v0.52+）
- [frpc-host.ini](examples/optional-frp/frpc-host.ini)（旧版）
- [说明](examples/optional-frp/README.md)

也可以使用 nginx stream、云服务器端口转发或 WireGuard/ZeroTier 虚拟 LAN。加入端填写一个直连 IP/域名和端口即可。

## 配置参考

完整字段、默认值和校验规则见 [docs/CONFIG.md](docs/CONFIG.md)。最短配置骨架：

```ini
[bridge]
role=host                         ; host 或 join
log_level=info                    ; debug / info / warn / error

[tcp]
enabled=true
listen_host=0.0.0.0               ; join 默认 127.0.0.1，host 默认 0.0.0.0
listen_port=30001
target_host=127.0.0.1             ; join 必须填写直连 IP 或域名
target_port=27015
connect_timeout_ms=3000

[udp]
enabled=true
listen_port=30002
target_host=127.0.0.1
target_port=27015
idle_timeout_sec=120

[detect]
enabled=true
interval_ms=1000
min_port=1024
max_port=65535
# exclude_ports=27036,27060
```

说明：

- 注释以 `;` 或 `#` 开头；也可以放在值后面的行尾，但 `#`/`;` 前必须有空白。
- 主机端默认 `target_host=127.0.0.1`；加入端必须显式填写 `target_host` 和 `target_port`。
- 支持 IPv4 地址和带 A 记录的域名。
- 只为 `enabled=true` 的协议创建监听并计入转发统计。
- `detect.exclude_ports` 用来屏蔽已知管理端口；模组自己的监听端口会自动从检测结果中排除。
- 状态文件每一项的说明见 [docs/CONFIG.md](docs/CONFIG.md#状态与日志字段)。

## TCP/UDP 协议检测

`detect.enabled=true` 时，状态线程每秒（可配置）读取**当前游戏进程**的 IPv4 套接字表：

- TCP：监听中的本地端口进入 `detected.tcp_listeners`；非监听 TCP 连接数量进入 `detected.tcp_other_connections`。
- UDP：当前进程绑定的本地 UDP 端口进入 `detected.udp_ports`。

检测结果可提示游戏打开了哪些 TCP/UDP 端口。套接字表也可能包含遥测、更新、语音等附属连接；如果游戏通过 Steam 客户端进程通信，这部分流量不在当前进程的表中。判断桥是否实际承载流量，以 `forwarded.active_protocols` 和 TCP/UDP 的字节、数据报计数为准。

## 安全与合规

- 主机端口用于公网时，用系统防火墙或云安全组限制来源；加入端默认监听 `127.0.0.1`。使用外部端口映射时，为映射服务开启认证和 TLS。
- 桥接层按原样转发数据；公网链路请叠加 TLS、VPN 或可信专线。
- 项目使用真实 Steam 客户端，只转发网络流量，不改写 Steam API 或游戏文件；它仍会向游戏进程注入 DLL。请只用于你合法拥有的游戏和私人联机房间，并在使用前确认游戏 EULA 与反作弊规则。
- 本项目与 Valve、Steam、FRP 官方均无关联。

## 构建与测试

规范和验证全部由 GitHub Actions 完成（见 [.github/workflows/build.yml](.github/workflows/build.yml)）：

- Windows runner 上构建 `x64` 和 `Win32` 两个架构；
- 运行 `slb_tests`：配置解析、TCP 回显转发、UDP 回显转发、TCP/UDP 套接字检测；
- 运行 **注入端到端冒烟测试**：`slb_launch.exe` 启动并注入真实子进程，DLL 自动检测该进程的 TCP/UDP 端口，经注入后的桥完成 TCP echo 和 UDP echo，并验证直连地址显示、状态与字节计数；
- 运行 GUI 服务测试：PE 位数读取、引擎探测、Steam 库扫描、安装/卸载目录安全管理与状态读写；发布自包含的 Windows x64 图形界面；
- 构建 BepInEx 5、MelonLoader 外壳和 UE4SS 脚本包，随 Release 一起发布；
- 打包运行文件与示例文件，上传 artifacts；推送 `v*` tag 时自动创建 GitHub Release。

当前版本：`v0.3.0`。提交和标签触发的构建与测试都在 GitHub Actions 上完成；本地开发环境为 Windows、.NET 8 SDK、Visual Studio 和 CMake 3.24+。

## 后续工作

- Steam SNS 适配器的更多真实游戏兼容性测试，以及 `ISteamNetworkingMessages`、BepInEx 6 IL2CPP 外壳。
- GUI 内管理 BepInEx / UE4SS 外壳安装，以及直接查看运行日志。

详细模块划分见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)。

## License

[MIT](LICENSE)
