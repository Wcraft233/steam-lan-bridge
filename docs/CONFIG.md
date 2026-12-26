# 配置和状态参考

[项目首页](../README.md) · [图形界面指南](GUI.md) · [架构与开发](ARCHITECTURE.md)

图形版用户通常只需要在游戏的联机弹窗中填写地址和端口。本文列出独立安装的 INI 规则、图形版自动写入的设置，以及排错时要查看的状态字段。

## 选择配置方式

| 项目 | 图形版管理的游戏 | 独立运行或手动安装的插件 |
| --- | --- | --- |
| 配置位置 | 数据根目录下的 `installs\runtime\<游戏ID>.ini` | 默认在原生 DLL 旁的 `slb_config.ini` |
| 谁维护配置 | 管理器在安装及通过 GUI 启动时准备，模组保存联机选择 | 用户选择 INI，模组也会保存弹窗中确认的设置 |
| 首次运行 | `host`，TCP `30001`，普通目标 `127.0.0.1:27015`，UDP 关闭 | 取决于所用示例和显式配置。单独省略 TCP、UDP 段时两者均关闭 |
| Steam / EOS | 管理器启用适配器和加入弹窗，适配器仅在 x64 上运行 | 由 `[steam]` 控制 |
| 界面 | Unity、Unreal 优先 `overlay`，其他引擎用 `popup` | 默认 `popup` |

图形版会重写部分参数。需要固定转发规则时，请使用独立配置。模组回写 INI 时会按已知字段重新生成内容，原注释和自定义字段可能丢失，重要模板请另存。

### 配置查找顺序

原生核心依次查找以下来源，优先使用第一个非空路径。选定文件后若读取或校验失败，启动会停止。

1. 当前游戏进程的环境变量 `SLB_CONFIG`。
2. `SteamLanBridge.dll` 同目录下有效的 `slb_auto.txt` 所指定的 `CONFIG=` 路径。
3. `SteamLanBridge.dll` 同目录的 `slb_config.ini`。

使用独立启动器时，`--game` 指定游戏 EXE，`--config` 指定此次启动使用的 INI，`--` 后是传给游戏的参数。启动器和原生 DLL 的位数都要与游戏一致。GUI 数据根目录由 `SLB_DATA_DIR` 指定，默认是 `%LOCALAPPDATA%\SteamLanBridge`。

## 示例一：普通 TCP 直连

适用于游戏本身允许输入 IP 和端口的场景。假设主机游戏正在本机 TCP `27015` 上监听，主机局域网 IP 为 `192.168.1.50`。两段配置分别保存到两台电脑。这里显式关闭 P2P 适配。

**主机端**将 `30001` 上收到的连接转发到本机游戏。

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
enabled=false
```

**加入端**将本机 `27015` 上的连接转发到主机的 `30001`。在加入端游戏里连接 `127.0.0.1:27015`。

```ini
[bridge]
role=join

[tcp]
enabled=true
listen_host=127.0.0.1
listen_port=27015
target_host=192.168.1.50
target_port=30001

[steam]
enabled=false
```

如果外部服务将 `play.example.com:41001` 映射到主机 TCP `30001`，仅把加入端的 `target_host` 和 `target_port` 改为该域名和 `41001`。详见 [外部端口映射](../examples/optional-frp/README.md)。

游戏需要 UDP 时，另外配置 `[udp]`。仓库提供的 [主机示例](../examples/slb_config.host.ini) 和 [加入示例](../examples/slb_config.join.ini) 同时启用 TCP、UDP，且保留 P2P 默认行为。请根据实际游戏端口、地址和连接方式调整。

## 示例二：只检测端口

适用于确认游戏进程打开了哪些 IPv4 套接字。检测不会自动选择转发端口。可直接使用 [检测示例](../examples/slb_config.detect-only.ini)。

```ini
[bridge]
role=host

[steam]
enabled=false

[detect]
enabled=true
interval_ms=1000
min_port=1024
max_port=65535
exclude_ports=27036,27060
```

分别在游戏主菜单、建房后和玩家加入后查看 `detected.*`。其他进程（包括独立的 Steam 客户端）打开的套接字不在此统计中。

## INI 语法

- 使用 UTF-8，允许文件开头带 BOM。段名和键名不区分大小写，同一键重复出现时最后一个值生效。
- 布尔值接受 `true/false`、`yes/no`、`on/off` 和 `1/0`。
- 行首或空白后的 `#`、`;` 可引出注释。包含这些字符的路径建议使用双引号，例如 `log_file="logs\game #1.log"`。
- 端口均为十进制整数，范围 `1–65535`。地址使用 IPv4 或可解析为 IPv4 的域名，不带协议前缀。地址和端口分别填写。

### `[bridge]`

| 键 | 默认值 | 含义 |
| --- | --- | --- |
| `role` | `host` | `host` 或 `join`。决定地址默认值、状态展示及适配器启动方式 |
| `log_level` | `info` | `debug`、`info`、`warn`、`error` |
| `log_file` | `slb.log` | 日志文件。相对路径以 INI 所在目录为基准 |
| `status_file` | `slb_status.txt` | 状态快照。相对路径规则同上 |

### `[tcp]` 和 `[udp]`

两段分别设置。`listen` 描述本机接收连接或数据的位置，`target` 描述转发目的地。下表为原生解析器在启用相应协议时采用的规则。

| 键 | 默认值 | 含义或限制 |
| --- | --- | --- |
| `enabled` | `false` | 是否启动该协议的转发器 |
| `listen_host` | 主机 `0.0.0.0`，加入端 `127.0.0.1` | 本机绑定地址。`0.0.0.0` 表示所有本机 IPv4 接口 |
| `listen_port` | 启用时必填 | 本机监听端口 |
| `target_host` | 主机 `127.0.0.1`，加入端必填 | 普通转发目标地址 |
| `target_port` | 启用时必填 | 普通转发目标端口 |
| `connect_timeout_ms` | `3000` | `100–60000` 毫秒，仅用于 TCP 建连，不含域名解析时间 |
| `idle_timeout_sec` | `120` | `1–86400` 秒，仅用于 UDP 空闲会话回收 |

UDP 按来源 IP 和端口区分会话，默认最多 60 个，同时受 Windows `FD_SETSIZE` 限制。达到上限时丢弃新来源的数据报。零字节数据报也会转发并计数。

### `[steam]`

[Steam P2P](SNS_ADAPTER.md) 和 [EOS P2P](EOS_ADAPTER.md) 共用这一段。配置键名沿用 `steam`。

| 键 | 默认值 | 含义 |
| --- | --- | --- |
| `enabled` | `true`，有条件回退 | 在 x64 游戏中启用 P2P 适配 |
| `prompt_on_join` | `true` | 加入时询问地址和端口，适配器直接连接填写的目标 |
| `last_join_host` | 空 | 上次确认的加入地址，用于预填弹窗 |
| `last_join_port` | 空 | 上次确认的加入端口，非空时须为合法端口 |

**组合规则**

- 主机启用适配器时需要 TCP。普通 TCP 连接仍可回退到配置的目标。
- `role=join` 且 `enabled=true`、`prompt_on_join=true` 时可省略本地转发器。关闭加入弹窗后需要启用 TCP，适配器通过本机 TCP 监听端口连接。
- 若没有启用 TCP 且不满足上述弹窗条件，省略 `steam.enabled` 会自动关闭适配器，显式设为 `true` 则校验失败。
- TCP、UDP、检测和可用的加入弹窗至少要保留一项。Win32 不运行 P2P 适配器，请为其配置普通转发或检测。

### `[detect]`

| 键 | 默认值 | 含义或限制 |
| --- | --- | --- |
| `enabled` | `true` | 读取当前游戏进程的 IPv4 套接字表 |
| `interval_ms` | `1000` | `100–60000` 毫秒。关闭检测后，状态线程仍约每秒刷新一次 |
| `min_port`、`max_port` | `1024`、`65535` | 包含两端的本地端口范围，最小值不得大于最大值 |
| `exclude_ports` | 空 | 逗号分隔的端口列表。转发器自身的监听端口会自动排除 |

### `[ui]` 和语言偏好

`mode=popup` 使用桌面弹窗。`mode=overlay` 优先在游戏中显示，覆盖层不可用时可回退到桌面弹窗。

语言保存在 INI 同目录的 `ui-language.txt`。文件只写一个 UTF-8 值，`auto` 跟随系统，`zh-Hans` 为简体中文，`zh-Hant` 为繁体中文，`en` 为英语。缺失或无法识别时跟随系统。同目录的配置共用语言偏好。

## 读懂状态和日志

图形版使用 **打开安装目录** 查看文件。独立安装按 `[bridge]` 中的路径查找。配置解析失败时，优先检查原生 DLL 旁的 `slb.log`。

先用 `pid` 和 `updated` 确认快照来自当前游戏，再看连接数和两次快照之间的计数变化。

| 字段 | 说明 |
| --- | --- |
| 首行、`updated`、`pid`、`config` | 版本、更新时间、进程 ID、实际配置路径 |
| `bridge.mode`、`role` | 模式为 `direct-connect`。角色反映启动配置，GUI 中本次加入操作也可能显示 `host` |
| `steam.adapter` | `host`、`join`、`disabled` 或 `unsupported` |
| `steam.adapter.connections` | 适配器当前处于已连接状态的连接数，包含支持的 Steam 和 EOS 会话 |
| `tcp.enabled`、`udp.enabled` | 普通转发器是否运行 |
| `tcp.listen`、`udp.listen`、`tcp.bound_port`、`udp.bound_port` | 实际监听地址与绑定端口 |
| `tcp.target`、`udp.target` | 转发器的实际目标。P2P 主机的 TCP 目标可能是内部回环端口 |
| `direct.tcp`、`direct.udp` | 主机显示候选直连地址，加入端显示转发目标。未启动对应转发器时可缺省 |
| `tcp.active_connections`、`tcp.total_connections` | 当前和累计接入的 TCP 连接数 |
| `udp.active_sessions`、`udp.datagrams_forwarded` | 当前 UDP 会话数和双向累计数据报数 |
| `tcp.bytes_forwarded`、`udp.bytes_forwarded` | 对应转发器双向累计字节数 |
| `detection.enabled`、`detected.tcp`、`detected.udp`、`detected.summary` | 检测开关及当前进程协议观测结果 |
| `detected.tcp_listeners`、`detected.tcp_other_connections`、`detected.udp_ports` | TCP 监听端口、非监听 TCP 条目数、UDP 绑定端口 |
| `forwarded.active_protocols` | 转发器累计字节数大于零的协议，无字节时显示 `(no traffic yet)` |

**判断流量时注意两种情况。** 弹窗直连可绕过加入端的本地 TCP 转发器，此时应查看 `steam.adapter.connections` 和游戏内结果。UDP 空包只增加数据报数，字节数不变。检测到某种协议或看到历史累计值，都不足以证明当前对局仍在通信。
