# SteamLanBridge

[![Build](https://github.com/Wcraft233/steam-lan-bridge/actions/workflows/build.yml/badge.svg)](https://github.com/Wcraft233/steam-lan-bridge/actions/workflows/build.yml)

面向 Windows 游戏的通用 **TCP/UDP 直连联机 Mod**：主机端把游戏端口开放成一个可直连的 IP:端口，加入端填入对方的直连 IP/域名和端口，像局域网一样联机。

> **程序本身只做直连 IP 桥接，不包含、不依赖也不集成 FRP。** FRP 等端口映射工具只放在 [examples/optional-frp](examples/optional-frp) 作为可选的外部示例：主机没有可被朋友直接访问的公网地址时，可以在程序外把直连端口映射出去，再把映射后的地址当“直连 IP”填给模组。

## 它做什么

- 在游戏进程中加载 `SteamLanBridge.dll`。
- **TCP 与 UDP 独立配置**：分别设置直连监听端口、目标地址与目标端口。
- **直连地址显示**：
  - 主机状态文件输出 `direct.tcp` / `direct.udp`，例如 `192.168.1.50:30001` 或 `127.0.0.1:30001`；
  - 加入端把用户填写的域名与端口解析成 `IP:端口`，输出 `direct.tcp` / `direct.udp`。
- **协议检测**：轮询游戏进程的 IPv4 套接字表，把 TCP 监听端口、连接情况、UDP 绑定端口和桥接流量写入状态文件及日志。
- **主机 / 加入端对称模型**：
  - 主机：`本机直连端口 -> 127.0.0.1:游戏端口`
  - 加入端：`127.0.0.1:游戏期望端口 -> 对方直连 IP/域名:端口`
- 自带 `slb_launch.exe`，无需特定引擎的 Mod Loader 即可把 DLL 注入游戏；也支持通过环境变量 `SLB_CONFIG` 指定配置。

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

直连地址不通时，可以在程序外使用任何 TCP/UDP 端口映射（FRP、云服务器端口转发、VPN 等），再把映射后的出口地址填进加入端。**这些工具不属于程序的一部分。**

## 快速开始

### 1. 下载正确位数

到 [Releases](https://github.com/Wcraft233/steam-lan-bridge/releases) 下载与游戏位数一致的包：

- `SteamLanBridge-x64.zip`
- `SteamLanBridge-Win32.zip`

`slb_launch.exe`、`SteamLanBridge.dll` 与游戏必须位数一致。把三个文件（`slb_launch.exe`、`SteamLanBridge.dll`、`slb_config.ini`）放到同一个目录，例如 `C:\SLB\x64\`。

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

启动游戏（Steam 先登录好）：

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

`direct.tcp` / `direct.udp` 就是程序显示给主机看的本机直连地址：同 LAN 的朋友填这个 IP 和端口即可。如果跨公网且没有公网 IP，可以在程序外做端口映射，把映射后的地址当作直连地址使用。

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

加入端也通过 `slb_launch.exe` 启动游戏。游戏里连接 `127.0.0.1:27015`（如果游戏有自己的“直连 IP/局域网端口”界面，就填这个地址）。

加入端状态文件会显示它实际使用的直连地址：

```text
role=join
direct.tcp=192.168.1.50:30001
direct.udp=192.168.1.50:30002
```

同局域网时 `target_host` 填主机的 `direct.tcp` 里的 IP；跨公网时填主机公网 IP，或你在程序外做端口映射后得到的公网域名/IP。

### 4. 可选：程序外的直连端口映射

只有在主机**无法被朋友直接访问**时才需要。FRP 只是外部示例，**不随程序运行、不写入程序配置，也不是依赖**：

- 主机运行外部 `frpc`，把公网 `remotePort` 转发到主机的 `listen_port`；
- 加入端把公网服务器的域名/IP 填进 `target_host`，把 `remotePort` 填进 `target_port`；
- 加入端不需要运行 FRP 客户端。

示例文件在 [examples/optional-frp](examples/optional-frp)：

- [frpc-host.toml](examples/optional-frp/frpc-host.toml)（FRP v0.52+）
- [frpc-host.ini](examples/optional-frp/frpc-host.ini)（旧版）
- [说明](examples/optional-frp/README.md)

也可以使用 nginx stream、云服务器安全组的端口转发、WireGuard/ZeroTier 虚拟 LAN 等任何外部方案。程序只认直连 IP/域名和端口。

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
- 当前仅解析 IPv4 地址和 IPv4 A 记录；IPv6-only 域名不支持。
- 未启用某个协议时，它就不会监听、不会转发，也不会出现在活动字节计数中。
- `detect.exclude_ports` 用来屏蔽已知管理端口；模组自己的监听端口会自动从检测结果中排除。
- 状态文件每一项的说明见 [docs/CONFIG.md](docs/CONFIG.md#状态与日志字段)。

## 它是怎么“智能判断 TCP/UDP”的

`detect.enabled=true` 时，状态线程每秒（可配置）读取**当前游戏进程**的 IPv4 套接字表：

- TCP：监听中的本地端口进入 `detected.tcp_listeners`；非监听 TCP 连接数量进入 `detected.tcp_other_connections`。
- UDP：当前进程绑定的本地 UDP 端口进入 `detected.udp_ports`。

这能帮助你判断游戏在打开哪些 TCP/UDP 端口。不过它是**启发式信息**而不是抓包结论：游戏可能同时打开遥测/更新/语音等杂项套接字；如果游戏把 Steam P2P 完全交给 Steam 客户端进程，本进程的套接字表也看不到那部分流量。最可靠的活动协议证据是 `forwarded.active_protocols` 以及 TCP/UDP 的字节/Datagram 计数——只有真的经桥转发的流量才会让它们增长。

## 安全与合规

- 直连主机端口暴露到公网时，请使用系统防火墙/云安全组限制来源；加入端默认只监听 `127.0.0.1`。若使用外部端口映射，记得给映射服务开启认证与 TLS。
- 桥接层不额外加密数据；公网使用时应由外部隧道（TLS、VPN 或可信专线）提供保护。
- 这个项目不绕过游戏的购买/所有权验证，不包含 Goldberg/ReFix 类 API 模拟，也不修改游戏文件；它仍然会注入游戏进程。**有反作弊保护的游戏不要使用**，并请自行确认游戏 EULA 是否允许。
- 只用于你合法拥有的游戏与私人联机房间，不要用于官方匹配、排位或任何会影响其他玩家的环境。
- 本项目与 Valve、Steam、FRP 官方均无关联。

## 构建与测试

规范和验证全部由 GitHub Actions 完成（见 [.github/workflows/build.yml](.github/workflows/build.yml)）：

- Windows runner 上构建 `x64` 和 `Win32` 两个架构；
- 运行 `slb_tests`：配置解析、TCP 回显转发、UDP 回显转发、TCP/UDP 套接字检测；
- 运行 **注入端到端冒烟测试**：`slb_launch.exe` 启动并注入真实子进程，DLL 自动检测该进程的 TCP/UDP 端口，经注入后的桥完成 TCP echo 和 UDP echo，并验证直连地址显示、状态与字节计数；
- 打包运行文件与示例文件，上传 artifacts；推送 `v*` tag 时自动创建 GitHub Release。

当前流水线与版本：`v0.1.1`。本地编译不是交付前提；若要自行开发，需要 Windows + Visual Studio（或更新版本）+ CMake 3.24+。

## 后续路线

- **Steam SNS 适配器**：在真实 Steam 登录/大厅保留的前提下接管 `ConnectP2P` 等 P2P 数据面，让纯 Steam 按钮联机的游戏也走这条桥（这是最难、也最需要特定游戏实测的部分）。
- 针对 Unity、Unreal 等引擎的现成 BepInEx / MelonLoader / UE4SS 外壳。
- 可选的内置图形配置界面，显示直连 IP 并让加入端直接填写域名和端口。
- IPv6、更多协议、会话限额细分与连接并发优化。

详细模块划分见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)。

## License

[MIT](LICENSE)
