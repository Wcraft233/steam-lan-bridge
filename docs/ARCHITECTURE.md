# 架构与开发

[项目首页](../README.md) · [配置和状态参考](CONFIG.md) · [Steam 和 EOS 联机排查](TUNNELS.md)

## 进程和组件

管理器通过文件与游戏进程交换配置和状态。原生核心在游戏进程中运行，管理器退出后已建立的会话继续工作。

| 位置 | 职责 |
| --- | --- |
| `gui/SteamLanBridge.Gui/` | .NET 8 WinForms 管理器，负责扫描、安装、状态通知、语言、更新与诊断导出 |
| `compatibility/v2/games.json` | 按 AppID 或 EXE 匹配游戏，提供适用性、版本范围、角色触发条件、采样周期和界面模式 |
| `integrations/PhotonPun/PhotonPun.cs` | [Photon PUN 2](PHOTON.md) 的事件观察、房间配对、快照转发和心跳检测 |
| `integrations/`、`proxy/`、`tools/` | 加载器插件、默认加载入口和独立启动器 |
| `src/dllmain.cpp`、`src/config.cpp`、`src/runtime.cpp` | 初始化、解析 INI、管理适配器和状态线程 |
| `src/steam_sns_adapter.cpp`、`src/*_compat.h` | Steam 和 EOS 会话、隧道监听与消息帧 |
| `src/net.cpp` | IPv4 解析、限时建连和发送 |
| `src/detector.cpp`、`src/log.cpp` | 当前进程的套接字观测与日志 |
| `src/overlay_ui.cpp`、`src/notify.cpp`、`src/dpi.cpp`、`src/ui_text.h` | 游戏内界面、桌面弹窗、缩放和三语文案 |
| `tests/`、`gui/SteamLanBridge.Gui.Tests/` | 原生测试、冒烟测试和 GUI 服务测试 |

## 隧道生命周期

1. 管理器读取游戏 EXE 的 PE 头。x64 游戏使用 `payload/x64`，Win32 游戏使用 `payload/x86`。各加载入口见[加载器集成](INTEGRATIONS.md)。
2. `BridgeRuntime::Start` 读取配置和语言偏好，初始化日志、Winsock 和界面。按配置启动 `SteamSnsAdapter` 和 `SocketDetector`。
3. 房主适配器直接绑定 `tcp.listen_host` 和 `tcp.listen_port`。加入端使用弹窗确认的地址或固定房主地址建立 TCP 连接。
4. 房主读取隧道首帧，检查标识、消息类型和长度。握手超时或帧格式不符时关闭连接。有效请求交给对应的 Steam 或 EOS 会话处理。
5. 游戏接受会话后，适配器在隧道帧和游戏消息之间转换。`steam.adapter.connections` 统计已进入连接状态的会话。
6. 房主更改端口时，适配器先绑定新端口，再停止旧监听。状态线程更新端口检测的排除项并写回 INI。绑定失败时继续使用原端口。

## 配置与状态

**高级启动模式**使用与常规 INI 同目录的 `.slb-launch` 文件。管理器先以原子写入方式生成单次配置，BepInEx 5 在加载原生核心前读取快照。原生核心独占读取该文件并在关闭句柄时移除它，五分钟后未使用的配置失效。单次配置不回写到常规 INI。安装方式保存在游戏条目的 `LoaderName` 中，切换时仅迁移当前安装拥有的入口文件。

| 文件 | 写入方 | 读取方式 |
| --- | --- | --- |
| `state.json` | 管理器 | 启动时恢复游戏库、版本和安装路径 |
| `settings.json` | 管理器 | 启动时读取配色、更新策略和全局启动选项 |
| `updates.json`、`games.json` | 管理器 | 程序更新代理、最近一次有效的兼容性清单 |
| 游戏 INI | 管理器或手动安装用户，运行时回写联机选择 | 游戏启动时读取 |
| `ui-language.txt` | 管理器或手动安装用户 | 管理器即时切换，原生核心在启动时读取 |
| `slb_status.txt` | 状态线程 | 管理器约每 700 毫秒读取一次，按 PID 和会话数显示通知 |
| `slb.log` | 原生日志模块 | 按时间戳核对接口初始化、监听和建连过程 |
| `diagnostics/<游戏ID>/<启动时间>/` | 管理器与诊断监测进程 | 启动时保存 `profile.json`，游戏退出后生成 `calls.log`、`analysis.txt` 和有收发证据的候选方案 |

运行时先写同目录临时文件，再替换 INI 或状态快照。默认状态刷新周期为 1 秒。`detected.*` 来自当前进程的 IPv4 套接字表，`tunnel.*` 来自房主监听设置。字段说明见[配置参考](CONFIG.md)。

管理器在游戏启动前记录两个日志文件的字节偏移。`DiagnosticReport` 筛选本次新增的事件，`DiagnosticAnalysis` 按方法全名匹配接口，在每条调用链内去重计数，并记录首次命中的行号。扩充识别规则时需要核对收发方向、所属接口和实际适配器，同时验证仅加载模块或调用大厅接口的记录不会生成候选方案。

## 维护兼容性清单

编辑 [compatibility/v2/games.json](https://github.com/Wcraft233/steam-lan-bridge/blob/main/compatibility/v2/games.json)，在 `games` 数组中添加或修改条目，并递增顶层 `revision`。每个 AppID 只能出现一次。

只标记适用性时，填写 AppID、名称、主程序文件名和 `suitability` 即可。已有适配方案的游戏可同时保留 `transport`、`loader`、`entryPoints`、`ui` 和 `intervalMs`。

```json
{
  "appId": "123456",
  "name": "示例游戏",
  "executable": "Example.exe",
  "suitability": { "status": "incompatible", "reasonKey": "ownServers" }
}
```

| 字段 | 填写方式 |
| --- | --- |
| `status` | `worksWell` 运行良好、`limited` 部分支持、`experimental` 实验性、`untested` 尚未测试、`incompatible` 不兼容、`custom` 自定义 |
| `text` | 仅 `custom` 必填，最多 80 个字符。自定义文字按原文显示 |
| `reasonKey` | 程序预设的原因模板，`ownServers` 表示使用自有服务器，`unsupportedProtocol` 表示协议暂未支持 |
| `reason` | 自定义原因，最多 500 个字符。与 `reasonKey` 二选一 |

`incompatible` 必须给出原因。安装警告根据状态标识触发，所有预设随界面语言切换。自定义示例为 `{"status":"custom","text":"仅支持双人合作","reason":"三人模式使用另一套联机协议"}`。

### 版本范围与能力检查

`minVersion` 和 `maxVersion` 分别限制管理器和模组可使用方案的最低、最高版本。使用不带 `v` 前缀的三段版本号，两端均包含，可省略任意一项。首次安装或升级按即将安装的模组版本评估，运行时同时检查管理器与实际安装版本。

从 v0.26.9 起，版本超出范围、无法识别的方案字段或角色事件会使该条目标记为不兼容，其他有效条目仍可使用。导入时会提示原因。版本格式错误、上下限颠倒和重复 AppID 会使整份清单校验失败。

### Steam 与 EOS 角色触发条件

`entryPoints` 用于记录目标方法。`roleTriggers` 控制原生适配器对既有事件的处理。省略整个对象时沿用通用逻辑。使用时填写 `host`、`join`、`reset` 三个数组，名称区分大小写，同一数组内不可重复，`host` 与 `reset` 不可重叠。包含该能力的方案应设置 `minVersion` 为 `0.26.9` 或更高版本。

| 数组 | 事件 | 行为 |
| --- | --- | --- |
| `host` | `Steam.CreateLobby`、`Steam.CreateListenSocketP2P` | 请求主机端口配置，确认后进入房主状态 |
| `host` | `Steam.AcceptConnection`、`Steam.AcceptP2PSessionWithUser`、`EOS.AcceptConnection` | 成功接受直连客机后确认房主身份，沿用当前监听端口 |
| `join` | `Steam.ConnectP2P`、`Steam.SendP2PPacket`、`EOS.SendPacket` | 未处于房主状态时，命中的新出站连接可以进入加入流程。至少选一项，未选中的新出站请求交回原接口 |
| `reset` | `Steam.CloseListenSocket`、`Steam.CreateLobby`、`Steam.CreateListenSocketP2P` | 清除房主状态和上次地址的自动复用。关闭监听时只在最后一个虚拟监听关闭后生效 |

默认 TCP 监听与角色判断独立。若游戏会在选择房间前启动本地服务器，应从 `host` 排除预建大厅与初始监听，选择实际接受连接的事件。主机仍可通过联机快捷键手动设定端口。切换已有触发点只需发布清单，新增观察接口需要在适配器和清单校验中共同实现。

## 贡献翻译

WinForms 使用 PerMonitorV2。原生桌面窗口使用线程级 DPI 感知。Unity 和 Unreal 默认优先使用 Dear ImGui 覆盖层，支持 D3D11、D3D12、OpenGL 和 Vulkan。

1. 在仓库根目录的 [locales](https://github.com/Wcraft233/steam-lan-bridge/tree/main/locales) 中编辑对应的 UTF-8 JSON 文件。新增语言时，复制 `en.json`，按语言标签命名，例如 `fr.json` 或 `pt-BR.json`，将 `LanguageName` 写为该语言的自称。
2. 翻译字符串值，保留键名、换行符和 `{0}`、`{1}` 等占位符。以 `Game.` 开头的键用于游戏内弹窗和覆盖层，其余键用于管理器。适用性及原因模板的翻译也在这里。
3. 运行下方的无界面测试，确认各语言键名和占位符一致。提交 Pull Request 时说明语言和改动范围。

管理器构建时自动收录语言文件。图形版同时附带 `locales` 目录，可在本地编辑已有翻译并重启管理器预览，缺失或格式错误的条目回退到内置文案。CMake 在配置阶段从相同的 JSON 文件提取游戏内文案。更新游戏内翻译后需重新构建并升级模组。

## 构建与测试

在 Windows 上安装支持 C++20 的 MSVC、Windows SDK、CMake 3.24 或更高版本和 .NET 8 SDK。在仓库根目录运行以下命令。

```powershell
cmake -S . -B build-x64 -A x64
cmake --build build-x64 --config Release --parallel
ctest --test-dir build-x64 -C Release --output-on-failure
cmake -S . -B build-x86 -A Win32
cmake --build build-x86 --config Release --parallel
ctest --test-dir build-x86 -C Release --output-on-failure
dotnet build gui/SteamLanBridge.Gui -c Release
dotnet run --project gui/SteamLanBridge.Gui.Tests -c Release
```

原生输出在 `build-x64/bin/Release` 和 `build-x86/bin/Release`，包含 `SteamLanBridge.dll`、`slb_launch.exe` 和 `version.dll`。默认启用 `SLB_BUILD_TESTS`。回环测试覆盖普通请求拒绝、端口切换和绑定失败后保留原监听。

验证设置、游戏库、方案导入、诊断输出、Photon 转发和更新流程时，运行 `dotnet run --project gui/SteamLanBridge.Gui.Tests -c Release -- --settings-only`。该命令使用临时数据目录，无需打开窗口。

GUI 服务测试使用本地模拟的发布清单和 ZIP 检查更新流程，验证诊断导出，并用三个 UDP 回环端点检查 Photon PUN 配对、转发和心跳超时。

管理器支持 `--smoke-ui`。用 `SLB_DATA_DIR` 隔离测试数据，`SLB_GUI_TRACE` 指定跟踪文件，`SLB_GUI_SCREENSHOT` 指定截图路径。

两种架构的接口布局由 `src/steam_sns_compat.h` 和 `src/eos_p2p_compat.h` 校验。双进程测试用模拟玩家和实际回环连接验证 Steam SNS、旧版 Steam、EOS 的双向收发。

```powershell
./tests/tunnel_roundtrip.ps1 -HostExe build-x86/bin/Release/slb_tunnel_peer.exe -JoinExe build-x64/bin/Release/slb_tunnel_peer.exe
./tests/tunnel_roundtrip.ps1 -HostExe build-x64/bin/Release/slb_tunnel_peer.exe -JoinExe build-x86/bin/Release/slb_tunnel_peer.exe
```

## 持续集成与发布

[构建工作流](https://github.com/Wcraft233/steam-lan-bridge/blob/main/.github/workflows/build.yml)在主分支推送、拉取请求、手动运行和版本标签推送时执行。

| 阶段 | 检查和产物 |
| --- | --- |
| 原生核心 | x64 与 Win32 编译、代理导出检查、CTest、测试进程中的隧道与端口检测，生成原生包 |
| 管理器 | 运行服务测试和启动测试，运行跨架构测试，组装 x64、x86 文件与加载器插件 |
| 发布 | `v*` 标签触发，上传图形版、原生包、BepInEx 5、MelonLoader 和 UE4SS 共八个 ZIP 及各自的 SHA-256 文件 |

发版前同步 `CMakeLists.txt`、GUI 项目、BepInEx 5 和 MelonLoader 的项目及插件声明版本。发布后核对标签、附件和摘要。
