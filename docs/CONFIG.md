# 配置和状态参考

[项目首页](../README.md) · [图形界面指南](GUI.md) · [Steam P2P](SNS_ADAPTER.md) · [EOS P2P](EOS_ADAPTER.md)

## 找到生效的配置

图形版在安装模组和通过管理器启动时准备 `%LOCALAPPDATA%\SteamLanBridge\installs\runtime\<游戏ID>.ini`。默认以 `host` 启动，同时提供加入地址弹窗。手动安装可将下面的示例保存为 `slb_config.ini`。

原生核心依次读取游戏进程的 `SLB_CONFIG`、DLL 同目录 `slb_auto.txt` 的 `CONFIG=` 路径和 DLL 同目录的 `slb_config.ini`。使用独立启动器时，`--game` 指定游戏 EXE，`--config` 指定 INI，`--` 后填写游戏参数。`slb_status.txt` 中的 `config` 记录实际路径。

## 选择运行方式

### 房主

[房主示例](../examples/slb_config.host.ini)在所有本机 IPv4 接口上监听 TCP `30001`。房主可在游戏弹窗中更改端口，绑定成功后程序保存新值。

```ini
[bridge]
role=host

[tcp]
enabled=true
listen_host=0.0.0.0
listen_port=30001

[steam]
enabled=true
prompt_on_join=true
```

### 加入端

[加入示例](../examples/slb_config.join.ini)在游戏发起 P2P 会话时询问地址和端口。上次确认的地址用于预填。

```ini
[bridge]
role=join

[steam]
enabled=true
prompt_on_join=true
```

固定加入同一房主时，使用以下配置。将示例地址和端口替换为房主提供的值。

```ini
[bridge]
role=join

[steam]
enabled=true
prompt_on_join=false
last_join_host=play.example.com
last_join_port=41001
```

### 端口检测

[检测示例](../examples/slb_config.detect-only.ini)每秒读取一次游戏进程的 IPv4 套接字表，将 TCP 监听端口和 UDP 绑定端口写入状态文件。

```ini
[steam]
enabled=false

[detect]
enabled=true
interval_ms=1000
min_port=1024
max_port=65535
```

## INI 字段

使用 UTF-8。段名和键名忽略大小写，重复键取最后一个值。布尔值支持 `true/false`、`yes/no`、`on/off` 和 `1/0`。行首或空白后的 `#` 和 `;` 引出注释，带这些字符的路径使用双引号，如 `log_file="logs\game #1.log"`。

端口取值为 `1–65535`。地址与端口分开填写，域名需能解析到 IPv4。

| 节 | 键 | 默认值与用途 |
| --- | --- | --- |
| `bridge` | `role` | `host` 启动房主监听，`join` 发起出站连接 |
| `bridge` | `log_level` | 默认 `info`，可选 `debug`、`warn`、`error` |
| `bridge` | `log_file`、`status_file` | 默认 `slb.log`、`slb_status.txt`，相对路径以 INI 目录为基准 |
| `tcp` | `enabled` | 默认 `false`，房主设置为 `true` |
| `tcp` | `listen_host`、`listen_port` | 房主监听地址默认 `0.0.0.0`，端口必填 |
| `steam` | `enabled` | Steam 和 EOS 共用。加入端或开启监听的房主默认启用，其余配置默认关闭 |
| `steam` | `prompt_on_join` | 默认 `true`，加入时显示地址弹窗 |
| `steam` | `last_join_host`、`last_join_port` | 默认留空，记录上次确认的地址和端口。固定加入时两项必填 |
| `detect` | `enabled`、`interval_ms` | 默认开启，间隔 `1000` 毫秒，范围 `100–60000` |
| `detect` | `min_port`、`max_port` | 默认检测 `1024–65535`，含两端 |
| `detect` | `exclude_ports` | 用逗号分隔的端口列表。房主的隧道监听端口自动排除 |
| `diagnostics` | `enabled` | 默认关闭。开启时启用检测、暂停联机桥接及覆盖层 |
| `photon` | `direct`、`address`、`port` | [PUN 2 插件](PHOTON.md)读取。默认关闭，房主地址留空，UDP 端口默认 `30001`。管理器可读取旧 `[peak]` 设置 |
| `photon` | `pair_event` | 默认 `191`，全员使用相同的未占用事件编号，范围 `1–199` |
| `ui` | `mode` | 默认 `popup` 使用桌面弹窗，`overlay` 优先显示游戏内界面 |

语言偏好写入 INI 同目录的 `ui-language.txt`。可填 `auto`、`zh-Hans`、`zh-Hant` 或 `en`。同目录下的游戏配置共用语言偏好。

`ui-hotkey.txt` 保存同目录游戏共用的联机设置快捷键。默认 `F8`，可在管理器的 **设置 → 通用** 中点击录入。组合键按 `Ctrl+Alt+Shift+主键` 的顺序保存，例如 `Ctrl+Shift+G`。`None` 表示禁用，旧值 `off` 仍可读取。游戏启动时读取。

## 读取运行状态

在管理器中点击 **打开安装目录**，查看 `slb_status.txt`。先核对 `pid` 和 `updated`，再查看隧道地址和会话数。

| 字段 | 含义 |
| --- | --- |
| 首行、`updated`、`pid`、`config` | 模组版本、更新时间、进程 ID 和配置路径 |
| `bridge.mode`、`role` | 原生运行模式为 `p2p`、`detect` 或 `diagnostic`，角色取自启动配置 |
| `steam.adapter` | `host`、`join` 或 `disabled` |
| `steam.adapter.connections` | 已建立的 Steam 和 EOS P2P 会话总数 |
| `tunnel.listen` | 房主实际绑定的地址和端口 |
| `tunnel.address` | 房主可分享的候选地址。绑定 `0.0.0.0` 时程序选取本机 IPv4 |
| `detection.enabled`、`detected.summary` | 检测开关和当前进程的协议概况 |
| `detected.tcp`、`detected.tcp_listeners`、`detected.tcp_other_connections` | TCP 活动、监听端口和其他 TCP 条目数 |
| `detected.udp`、`detected.udp_ports` | UDP 活动和绑定端口 |

图形版以 `host` 初始化后也能加入其他房间。核对当前连接时查看 `steam.adapter.connections`，再按时间戳对照两端的 `slb.log`。
