# SteamLanBridge

[![Build](https://github.com/Wcraft233/steam-lan-bridge/actions/workflows/build.yml/badge.svg)](https://github.com/Wcraft233/steam-lan-bridge/actions/workflows/build.yml)

面向 Windows 游戏的通用 **TCP/UDP 联机桥接 Mod**：主机端把游戏端口交给模组，经 FRP 等 TCP/UDP 隧道到达加入端，再加入端交还给游戏。

> **v0.1 的边界要先说清楚**  
> 这个版本实现的是 **IP:端口级传输桥**，不是 `SteamNetworkingSockets` 模拟器。它不会绕过游戏的原生服务器校验，也不会自动把 SteamID 变成域名。  
> 适合：游戏本身能够连接指定的 `IP:端口`、本机端口或局域网服务，只是没有好用的远程联机方式。  
> 不适合直接套用：游戏只提供 Steam 大厅按钮，内部直接 `ConnectP2P(SteamID)`，完全没有直连 IP 或局域网入口。后者还需要一个 **Steam SNS 适配器/游戏专用跳转补丁**；本仓库把它列为后续工作，不在 v0.1 里假装已经完成。

## 它做什么

- 在游戏进程中加载 `SteamLanBridge.dll`。
- **TCP 与 UDP 独立配置**：分别设置本地监听端口、目标地址与目标端口。
- **协议检测**：轮询游戏进程的 IPv4 套接字表，把 TCP 监听端口、连接情况、UDP 绑定端口和桥接流量写入状态文件及日志。
- **主机 / 加入端对称模型**：
  - 主机：`本机公网透传端口 -> 127.0.0.1:游戏端口`
  - 加入端：`127.0.0.1:游戏期望端口 -> FRP 服务器域名:远端端口`
- 自带 `slb_launch.exe`，无需特定引擎的 Mod Loader 即可把 DLL 注入游戏；也支持通过环境变量 `SLB_CONFIG` 指定配置。

## 链路

```text
主机 PC                                                  加入端 PC
┌────────────────────┐                                  ┌────────────────────┐
│ 游戏（主机/服务端）  │                                  │ 游戏（客户端）      │
│ 127.0.0.1:27015    │                                  │ 连接 127.0.0.1:    │
└─────────┬──────────┘                                  │      27015          │
          │ TCP / UDP                                   └─────────┬──────────┘
          ▼                                                       ▼
┌────────────────────┐                                  ┌────────────────────┐
│ SteamLanBridge     │  30001/TCP, 30002/UDP            │ SteamLanBridge     │
│ host 模式          │                                  │ join 模式          │
└─────────┬──────────┘                                  └─────────┬──────────┘
          │ frpc 本地转发                                         │ 直连公网
          ▼                                                       ▼
      frpc（主机） ─────────── frps（公网，域名:端口） ◄────────────┘
```

FRP 只是默认示例；任何能把主机的 TCP/UDP 本地端口映射到公网的服务都可以放在中间（例如 nginx stream、云服务器端口转发等）。

## 快速开始

### 1. 下载正确位数

到 [Releases](https://github.com/Wcraft233/steam-lan-bridge/releases) 下载与游戏位数一致的包：

- `SteamLanBridge-x64.zip`
- `SteamLanBridge-Win32.zip`

`slb_launch.exe`、`SteamLanBridge.dll` 与游戏必须位数一致。把三个文件（`slb_launch.exe`、`SteamLanBridge.dll`、`slb_config.ini`）放到同一个目录，例如 `C:\SLB\x64\`。

### 2. 主机端配置

复制 [examples/slb_config.host.ini](examples/slb_config.host.ini) 为 `slb_config.ini`，按游戏实际端口修改：

```ini
[bridge]
role=host

[tcp]
enabled=true
listen_host=0.0.0.0
listen_port=30001          ; FRP 的 localPort 指向这里
target_host=127.0.0.1
target_port=27015          ; 游戏在本机监听的 TCP 端口

[udp]
enabled=true
listen_host=0.0.0.0
listen_port=30002          ; FRP 的 localPort 指向这里
target_host=127.0.0.1
target_port=27015          ; 游戏在本机监听的 UDP 端口
```

> 只有游戏实际使用的协议才需要启用。未知时先让两个 `enabled=false`，使用 [examples/slb_config.detect-only.ini](examples/slb_config.detect-only.ini) 跑一遍，再看状态文件里的检测结果。

启动游戏（Steam 先登录好）：

```powershell
.\slb_launch.exe --game "D:\SteamLibrary\steamapps\common\MyGame\Game.exe"
```

也可以使用 `--config "C:\SLB\host.ini"` 把配置放在其他目录。启动后查看同目录的 `slb_status.txt` 和 `slb.log`：

```text
tcp.enabled=true
tcp.listen=0.0.0.0:30001
tcp.target=127.0.0.1:27015
udp.enabled=true
udp.listen=0.0.0.0:30002
udp.target=127.0.0.1:27015
detected.tcp=yes
detected.tcp_listeners=27015
detected.udp=yes
detected.udp_ports=27015
detected.summary=TCP:yes UDP:yes
forwarded.active_protocols=(no traffic yet)
```

这表示当前游戏进程拥有对应 TCP/UDP 套接字；之后 `forwarded.active_protocols` 会在真实转发后显示 `TCP`、`UDP`，可与 `tcp.bytes_forwarded` / `udp.bytes_forwarded` 相互核对。

### 3. 主机用 FRP 把模组端口暴露到公网

参考 [examples/frpc-host.toml](examples/frpc-host.toml)（FRP v0.52+）或 [examples/frpc-host.ini](examples/frpc-host.ini)（旧版），在主机上配置 `frpc`：

```toml
serverAddr = "frp.example.com"
serverPort = 7000
auth.method = "token"
auth.token = "换成一串足够长的随机值"
transport.tls.enable = true

[[proxies]]
name = "slb-tcp"
type = "tcp"
localIP = "127.0.0.1"
localPort = 30001
remotePort = 30001

[[proxies]]
name = "slb-udp"
type = "udp"
localIP = "127.0.0.1"
localPort = 30002
remotePort = 30002
```

确保：

- 公网服务器上 `frps` 已运行并开放 `7000`、`30001/tcp`、`30002/udp`（以及所选协议对应的端口）；
- `frpc` 和 `frps` 使用相同的 token；
- 主机防火墙允许 `frpc` 连接服务器；**不需要**把模组的 `30001/30002` 裸露到公网，只让 FRP 在主机本机访问它们即可。

### 4. 加入端配置

复制 [examples/slb_config.join.ini](examples/slb_config.join.ini) 为 `slb_config.ini`，填入 FRP 的公网域名/端口：

```ini
[bridge]
role=join

[tcp]
enabled=true
listen_host=127.0.0.1
listen_port=27015          ; 游戏在这台电脑上连接的端口
target_host=frp.example.com ; FRP 公网服务器的域名或 IP
target_port=30001           ; 主机 frpc 里配置的 TCP remotePort

[udp]
enabled=true
listen_host=127.0.0.1
listen_port=27015          ; 游戏在这台电脑上连接的端口
target_host=frp.example.com
target_port=30002           ; 主机 frpc 里配置的 UDP remotePort
```

加入端也通过 `slb_launch.exe` 启动游戏。游戏里连接 `127.0.0.1:27015`（如果游戏有自己的“直连 IP/局域网端口”界面，就填这个地址）。加入端**不需要**安装或运行 FRP 客户端。

同局域网测试可以完全不用 FRP：加入端 `target_host` 填主机局域网 IP，`target_port` 填主机模组的 `listen_port` 即可。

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
target_host=127.0.0.1             ; join 必须填写域名或 IP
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
- 主机端默认 `target_host=127.0.0.1`；加入端必须显式填写 `target_host`。
- 当前仅解析 IPv4 地址和 IPv4 A 记录；IPv6-only 域名不支持。
- 未启用某个协议时，它就不会监听、不会转发，也不会出现在活动字节计数中。
- `detect.exclude_ports` 用来屏蔽已知管理端口；模组自己的监听端口会自动从检测结果中排除。

## 它是怎么“智能判断 TCP/UDP”的

`detect.enabled=true` 时，状态线程每秒（可配置）读取**当前游戏进程**的 IPv4 套接字表：

- TCP：监听中的本地端口进入 `detected.tcp_listeners`；非监听 TCP 连接数量进入 `detected.tcp_other_connections`。
- UDP：当前进程绑定的本地 UDP 端口进入 `detected.udp_ports`。

这能帮助你判断游戏在打开哪些 TCP/UDP 端口。不过它是**启发式信息**而不是抓包结论：游戏可能同时打开遥测/更新/语音等杂项套接字；如果游戏把 Steam P2P 完全交给 Steam 客户端进程，本进程的套接字表也看不到那部分流量。最可靠的活动协议证据是 `forwarded.active_protocols` 以及 TCP/UDP 的字节/Datagram 计数——只有真的经桥转发的流量才会让它们增长。

## 安全与合规

- **不要把这些端口直接暴露到公网**。主机应只让 FRP 在公网监听，加入端监听地址保持 `127.0.0.1`。FRP 本身也要开启 token 和 TLS。
- 桥接层不额外加密数据；加密和认证由 FRP/VPN 等外层提供。
- 这个项目不绕过游戏的购买/所有权验证，不包含 Goldberg/ReFix 类 API 模拟，也不修改游戏文件；它仍然会注入游戏进程。**有反作弊保护的游戏不要使用**，并请自行确认游戏 EULA 是否允许。
- 只用于你合法拥有的游戏与私人联机房间，不要用于官方匹配、排位或任何会影响其他玩家的环境。
- 本项目与 Valve、Steam、FRP 官方均无关联。

## 构建与测试

规范和验证全部由 GitHub Actions 完成（见 [.github/workflows/build.yml](.github/workflows/build.yml)）：

- Windows runner 上构建 `x64` 和 `Win32` 两个架构；
- 运行 `slb_tests`：配置解析、TCP 回显转发、UDP 回显转发、TCP/UDP 套接字检测；
- 运行 **注入端到端冒烟测试**：`slb_launch.exe` 启动并注入真实子进程，DLL 自动检测该进程的 TCP/UDP 端口，再经注入后的桥完成 TCP echo 和 UDP echo，并验证状态与字节计数；
- 打包运行文件与示例文件，上传 artifacts；推送 `v*` tag 时自动创建 GitHub Release。

当前流水线与版本：`v0.1.0`。本地编译不是交付前提；若要自行开发，需要 Windows + Visual Studio 2022 + CMake 3.24+。

## 后续路线

- **Steam SNS 适配器**：在真实 Steam 登录/大厅保留的前提下接管 `ConnectP2P` 等 P2P 数据面，让纯 Steam 按钮联机的游戏也走这条桥（这是最难、也最需要特定游戏实测的部分）。
- 针对 Unity、Unreal 等引擎的现成 BepInEx / MelonLoader / UE4SS 外壳。
- 可选的内置图形配置界面与点击式 FRP 配置导出。
- IPv6、更多协议、会话限额细分与连接并发优化。

详细模块划分见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)。

## License

[MIT](LICENSE)
