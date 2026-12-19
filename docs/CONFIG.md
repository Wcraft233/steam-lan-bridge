# 配置参考

配置文件是 UTF-8 的 INI 风格文本，默认从 DLL 同目录的 `slb_config.ini` 读取；`slb_launch.exe --config <path>` 会通过环境变量 `SLB_CONFIG` 覆盖路径。注释以 `;` 或 `#` 开头，可独占一行，也可放在值后的行尾（`#`/`;` 前需要有空白）。

## `[bridge]`

| 键 | 允许值 | 默认 | 说明 |
|---|---|---|---|
| `role` | `host` / `join` | `host` | 决定监听地址的默认值和日志角色；传输桥本身是对称的 |
| `log_level` | `debug` / `info` / `warn` / `error` | `info` | 日志级别 |
| `log_file` | 路径 | `slb.log` | 相对路径以配置文件所在目录为基准 |
| `status_file` | 路径 | `slb_status.txt` | 状态文件，包含检测和转发统计 |

## `[tcp]` / `[udp]`

两个段使用同一组键。`listen` 是本机等待连接/数据的一端，`target` 是桥接目标。

| 键 | 默认 | 说明 |
|---|---|---|
| `enabled` | `false` | 是否启用该协议 |
| `listen_host` | host：`0.0.0.0`；join：`127.0.0.1` | 监听地址 |
| `listen_port` | 无，启用时必填 | 1–65535；FRP 的 `localPort` 应指向这里（主机），或游戏应连接这里（加入端） |
| `target_host` | host：`127.0.0.1`；join：无，必填 | 目标 IPv4 或可解析为 A 记录的域名；主机通常填 `127.0.0.1`，加入端填 FRP 公网域名 |
| `target_port` | 无，启用时必填 | 1–65535；主机填游戏本地端口，加入端填 FRP `remotePort` |
| `connect_timeout_ms` | `3000` | 100–60000；目标 TCP 连接或 DNS 解析的超时 |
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

检测结果是在**当前进程**（即被注入的游戏进程）内调用 `GetExtendedTcpTable` / `GetExtendedUdpTable` 得到的 IPv4 套接字统计。它看不到 Steam 客户端进程里的流量，也不是抓包器。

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

如果状态文件显示 `detected.tcp=yes`、`detected.udp=no`，可以只启用 `[tcp]`，关闭 `[udp]`，FRP 也只配置一个 TCP proxy。TCP 与 UDP 的本地监听端口可以不同，目标端口也可以不同。
