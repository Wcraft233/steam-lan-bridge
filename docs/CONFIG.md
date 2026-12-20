# 配置参考

配置文件是 UTF-8 的 INI 风格文本，默认从 DLL 同目录的 `slb_config.ini` 读取；`slb_launch.exe --config <path>` 会通过环境变量 `SLB_CONFIG` 覆盖路径。注释以 `;` 或 `#` 开头，可独占一行，也可放在值后的行尾（`#`/`;` 前需要有空白）。

配置只涉及**直连 IP/域名和端口**。需要在程序外做端口映射时，把映射后的地址填入加入端即可。

## `[bridge]`

| 键 | 允许值 | 默认 | 说明 |
|---|---|---|---|
| `role` | `host` / `join` | `host` | 决定直连地址显示方式和监听地址默认值；传输桥本身是对称的 |
| `log_level` | `debug` / `info` / `warn` / `error` | `info` | 日志级别 |
| `log_file` | 路径 | `slb.log` | 相对路径以配置文件所在目录为基准 |
| `status_file` | 路径 | `slb_status.txt` | 状态文件，包含直连地址、检测和转发统计 |

## `[tcp]` / `[udp]`

两个段使用同一组键。`listen` 是本机等待连接/数据的一端，`target` 是桥接目标。

| 键 | 默认 | 说明 |
|---|---|---|
| `enabled` | `false` | 是否启用该协议 |
| `listen_host` | host：`0.0.0.0`；join：`127.0.0.1` | 监听地址 |
| `listen_port` | 无，启用时必填 | 1–65535。主机：向朋友开放的直连端口；加入端：游戏连接的本地端口 |
| `target_host` | host：`127.0.0.1`；join：无，必填 | 直连 IPv4 或可解析为 A 记录的域名。主机通常填 `127.0.0.1`；加入端填对方的直连 IP/域名 |
| `target_port` | 无，启用时必填 | 1–65535。主机：游戏自身的本地端口；加入端：对方的直连端口 |
| `connect_timeout_ms` | `3000` | 100–60000；目标 TCP 连接/DNS 解析超时 |
| `idle_timeout_sec` | `120` | 1–86400；UDP 会话空闲回收时间（TCP 忽略） |

额外行为：

- **TCP**：每个接入的客户端连接对应一个到目标的连接，双向字节流转发。数据在 `tcp.bytes_forwarded` 中累计；`tcp.total_connections` 是累计接入数，`tcp.active_connections` 是当前数量。
- **UDP**：按来源 `IP:端口` 建立会话，每个会话有一个连接目标的临时 UDP 套接字；目标返回的数据按会话回送给来源。空闲会话会被回收。`udp.datagrams_forwarded` 是两个方向转发的数据报数量之和。
- 当前 UDP 最大会话数受 Windows `FD_SETSIZE` 限制（默认 64）；超限的新来源会被丢弃并记 debug 日志。

## `[detect]`

| 键 | 默认 | 说明 |
|---|---|---|
| `enabled` | `true` | 是否读取游戏进程的套接字表 |
| `interval_ms` | `1000` | 100–60000；状态刷新与检测间隔 |
| `min_port` | `1024` | 只报告此范围及以上的本地端口 |
| `max_port` | `65535` | 只报告此范围及以下的本地端口 |
| `exclude_ports` | 空 | 逗号分隔的端口列表，例如 `27036,27060`；模组自己的监听端口会自动排除 |

检测数据来自**当前进程**（即被注入的游戏进程）通过 `GetExtendedTcpTable` / `GetExtendedUdpTable` 读取的 IPv4 套接字统计；Steam 客户端进程里的流量不在其中。

## `[steam]`

| 键 | 默认 | 说明 |
|---|---|---|
| `enabled` | `true` | 启用实验性的 Steam / EOS P2P 接管（x64，涵盖 `ISteamNetworkingSockets` v011–v013、旧版 `ISteamNetworking` v006 和 EOS P2P）。主机端要求 `[tcp] enabled=true`；加入端启用 `prompt_on_join` 时可以不启用 TCP/UDP |
| `prompt_on_join` | `true` | 加入端在游戏发起 Steam / EOS P2P 连接时弹窗输入主机的直连 IP 或域名和端口；主机端可忽略 |

主机端启用后，运行时会先启动一个仅监听本机回环地址的临时隧道端口，并把 TCP 桥的目标改到该端口；普通直连由适配器回退到 `tcp.target_host` / `tcp.target_port`（通常为 `127.0.0.1` 和游戏原本的端口）。加入端启用弹窗后，适配器直接拨打弹窗里填写的 IP / 域名和端口，不需要本地 TCP 桥；不启用弹窗时仍通过本机的 `tcp.listen_port` 和 `target_host:target_port`。详见 [SNS_ADAPTER.md](SNS_ADAPTER.md)。

## 状态与日志字段

`slb_status.txt` 主要由以下几类字段组成：

| 字段 | 含义 |
|---|---|
| `bridge.mode=direct-connect` | 固定标识：直连桥模式 |
| `role` | `host` 或 `join` |
| `steam.adapter` | `disabled`、`host` 或 `join` |
| `steam.adapter.connections` | 当前被拦截的 SNS 连接数（启用接管时输出） |
| `tcp.enabled` / `udp.enabled` | 该协议是否启用 |
| `tcp.listen` / `udp.listen` | 模组实际绑定的本地地址 |
| `tcp.target` / `udp.target` | 解析后的目标 IP 地址（`target_host` 的解析结果） |
| `tcp.bound_port` / `udp.bound_port` | 实际绑定的端口 |
| `direct.tcp` / `direct.udp` | 状态文件中显示的直连地址：主机为本地直连 IP 加端口；加入端为填写的对方地址解析结果 |
| `tcp.active_connections` / `tcp.total_connections` | 当前/累计 TCP 连接数 |
| `udp.active_sessions` | 当前 UDP 会话数 |
| `tcp.bytes_forwarded` / `udp.bytes_forwarded` | 经桥转发的字节总数（双向合计） |
| `udp.datagrams_forwarded` | 经桥转发的 UDP 数据报总数（双向合计） |
| `detected.tcp` / `detected.udp` | 游戏进程套接字表中是否看到对应协议 |
| `detected.tcp_listeners` | 当前进程监听中的 TCP 本地端口 |
| `detected.tcp_other_connections` | 当前进程非监听 TCP 连接条数 |
| `detected.udp_ports` | 当前进程绑定的 UDP 本地端口 |
| `detected.summary` | TCP/UDP 是否被检测到 |
| `forwarded.active_protocols` | 真实有字节转发过的协议（比套接字表更可信） |

`slb.log` 记录启动、配置错误、桥就绪、直连地址、检测和转发关闭时的统计；`log_level=debug` 时会为每个 TCP 连接/UDP 会话记录更详细的信息。

## 路径与环境变量

- 配置中相对的 `log_file` / `status_file` 相对配置文件目录。
- `SLB_CONFIG`：配置文件的绝对或相对路径；未设置时读取 DLL 同目录的 `slb_config.ini`。
- `slb_launch.exe --game <path>`：要启动并注入的游戏可执行文件，必须是绝对或相对存在的路径。
- `--config <path>`：仅影响本次启动的游戏进程；launcher 负责设置并恢复 `SLB_CONFIG`。
- `--` 之后的参数原样传给游戏。

## 示例：只检测

把两个协议都设为 `enabled=false`，保留 `[detect] enabled=true`，即可只生成状态信息：

```ini
[bridge]
role=host
[tcp]
enabled=false
[udp]
enabled=false
[detect]
enabled=true
```

## 示例：只转发 TCP

如果状态文件显示 `detected.tcp=yes`、`detected.udp=no`，可以只启用 `[tcp]`，关闭 `[udp]`。TCP 与 UDP 的监听端口和目标端口都可以分别配置。

## 示例：同 LAN 直连

主机用 `role=host`，`listen_port=30001`，`target_port=27015`。主机状态文件显示：

```text
direct.tcp=192.168.1.50:30001
```

加入端填入 `target_host=192.168.1.50`、`target_port=30001`，游戏连接 `127.0.0.1:27015` 即可。

## 可选的外部端口映射

主机只拥有内网地址时，可在程序外用 FRP 等工具把主机的 `listen_port` 映射到公网。加入端填写**映射后的出口域名/IP 和端口**。示例见 [examples/optional-frp](../examples/optional-frp/README.md)。
