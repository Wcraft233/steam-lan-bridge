# 架构与开发

[项目首页](../README.md) · [配置和状态参考](CONFIG.md) · [Steam P2P](SNS_ADAPTER.md) · [EOS P2P](EOS_ADAPTER.md)

本文以 v0.23.0 为基准，面向维护桌面管理器、原生核心和发布流程的开发者。用户操作见 [图形界面指南](GUI.md)。

## 进程与职责

管理器和游戏进程通过磁盘文件交换配置与状态。原生核心在游戏进程内运行，管理器关闭后，已启动的转发和联机弹窗仍可工作。

```text
SteamLanBridge.Gui.exe
  ├─ 读取 Steam 本地清单、游戏元数据和 EXE 架构
  ├─ 安装匹配架构的模组和加载入口
  ├─ 写入游戏 INI、语言偏好和管理器状态
  └─ 读取 slb_status.txt，显示桌面活动通知

游戏进程
  └─ SteamLanBridge.dll
       ├─ BridgeRuntime          启动、状态刷新、配置回写
       ├─ TcpBridge / UdpBridge  普通转发与统计
       ├─ SteamSnsAdapter        Steam / EOS P2P 适配，仅 x64
       ├─ SocketDetector         当前进程的 IPv4 套接字统计
       └─ 覆盖层或桌面弹窗        联机输入与加载提示
```

| 源码位置 | 主要职责 |
| --- | --- |
| `gui/SteamLanBridge.Gui/` | .NET 8 WinForms 界面、扫描、安装、状态读取及本地化 |
| `integrations/`、`proxy/`、`tools/` | 加载器插件、图形版代理和独立启动器 |
| `src/dllmain.cpp`、`src/config.cpp`、`src/runtime.cpp` | 原生入口、配置解析及运行时编排 |
| `src/net.cpp`、`src/tcp_bridge.cpp`、`src/udp_bridge.cpp` | IPv4 地址解析、TCP 连接和 UDP 会话 |
| `src/steam_sns_adapter.cpp`、`src/*_compat.h` | 平台接口适配、连接状态和隧道消息 |
| `src/detector.cpp`、`src/log.cpp` | 端口观测及日志 |
| `src/overlay_ui.cpp`、`src/notify.cpp`、`src/dpi.cpp`、`src/ui_text.h` | 游戏内界面、原生通知、DPI 与三语文案 |
| `tests/`、`gui/SteamLanBridge.Gui.Tests/` | 原生测试、独立测试目标和 GUI 服务测试 |

## 启动与运行周期

1. **准备文件。** 管理器读取 PE 头，按游戏位数选择 `payload/x64` 或 `payload/x86`。优先使用已安装且匹配的加载器。不同入口的文件布局见 [加载器集成](INTEGRATIONS.md)。
2. **读取配置。** DLL 入口将初始化交给独立线程，依次检查 `SLB_CONFIG`、同目录 `slb_auto.txt` 中的配置指向和 `slb_config.ini`。解析失败时在 DLL 目录记录错误。
3. **启动服务。** `BridgeRuntime::Start` 读取 INI 同目录的语言偏好，初始化日志和 Winsock，按配置准备界面、适配器、TCP、UDP 和检测。状态线程启动后显示加载提示。
4. **处理变更。** 联机弹窗将确认的目标和监听端口交给运行时。状态线程保存上次加入目标。更换主机端口时，先尝试启动新的 TCP 监听器，成功后再停止旧监听器、更新检测排除项并回写配置。绑定失败则保留原端口。
5. **维持运行。** 游戏进程承载原生运行时。测试和启动错误路径可显式停止服务。正常游戏退出时由进程结束释放资源，避免在 DLL 卸载阶段等待后台线程。

## 三条数据路径

### 普通 TCP

`TcpBridge` 使用一个接收线程和每连接一个工作线程。工作线程解析 IPv4 目标、限时建连，再通过 `select` 观察两个方向的可读状态。连接超时不包含同步 DNS 解析所需时间。

一侧正常结束发送时，转发器向另一侧传递发送方向的关闭信号，继续读取反向数据。这样，等到收到 EOF 才返回结果的协议仍能完成响应。接收线程定期回收已结束的工作线程，停止时再等待剩余线程退出。

### 普通 UDP

`UdpBridge` 在单个事件循环中监听入口和各会话的上游套接字。新的来源 IP 与端口对应独立的上游 UDP 套接字。返回数据经原监听套接字送回对应来源。

会话记录最后活动时间，达到 `idle_timeout_sec` 后由循环回收。并发会话上限取内部默认值 60 与 `FD_SETSIZE - 2` 中的较小者。零字节数据报保留边界并增加报文计数。

### Steam / EOS P2P

```text
加入端的游戏接口
  → 加入端适配器
  → 直接连接弹窗目标，或通过加入端本地 TCP 转发器
  → 主机 TCP 监听端口
  → 主机回环地址上的适配器临时端口
  → 主机游戏的连接请求、接受流程和消息队列
```

适配器在 x64 上支持主机与加入者结构。主机 TCP 转发器指向本机临时端口，适配器区分隧道消息与普通连接，后者可回退到配置中的 TCP 目标。加入端使用弹窗时可以直接连接主机，因此本机转发器的计数无法覆盖所有适配器活动。

隧道帧表示握手、接受、数据和关闭。现代 SNS 保留虚拟端口与消息边界，旧版 Steam 接口保留通道信息，EOS 还携带产品用户身份和套接字标识。平台继续处理登录和大厅。隧道本身不提供平台证书握手或端到端加密，部署时应限制可访问的对端。

## 配置、状态与观测

| 文件 | 写入方 | 读取方和生命周期 |
| --- | --- | --- |
| `state.json` | 管理器 | 保存游戏库、版本和安装路径，跨启动保留 |
| 游戏 INI | 管理器或独立安装用户，原生运行时回写联机选择 | 游戏启动时解析。图形版卸载后保留 |
| `ui-language.txt` | 管理器或独立安装用户 | 管理器和原生核心各自在启动时读取，管理器也可即时切换 |
| `slb_status.txt` | 原生状态线程 | GUI 周期读取，退出后可能保留最后一份快照 |
| `slb.log` | 原生日志模块 | 记录初始化、转发和连接异常，排查时结合时间戳和进程 ID |

原生运行时先写同目录临时文件，再替换配置或状态快照。GUI 以允许删除共享的方式读取状态文件，减少读写冲突。默认状态刷新周期为 1 秒，管理器约每 700 毫秒采样一次。两次采样之间的短连接可能没有桌面提示。

排查数据流时，区分三类证据。

- `detected.*` 来自当前进程的 IPv4 TCP / UDP 表，按端口范围和排除列表过滤。它反映套接字活动。
- `tcp.bytes_forwarded`、`udp.bytes_forwarded` 和 `udp.datagrams_forwarded` 是普通转发器累计量。比较连续快照可观察变化。
- `steam.adapter.connections` 是适配器当前已连接的会话数。应结合游戏内结果确认业务是否完成。

具体字段、默认值和 INI 示例见 [配置和状态参考](CONFIG.md)。

## 界面与本地化

WinForms 管理器使用 PerMonitorV2。原生桌面窗口使用线程级 DPI 感知。Unity 和 Unreal 的默认游戏内界面使用 Dear ImGui，支持 D3D11、D3D12、OpenGL 和 Vulkan，覆盖层不可用时可退回桌面弹窗。

修改文案时检查以下位置。

1. 桌面资源位于 `gui/SteamLanBridge.Gui/Locales/`，三个 JSON 文件以资源形式嵌入程序集。保持键名和格式参数集合一致。`I18n.cs` 负责偏好解析和语言回退。
2. 原生文案位于 `src/ui_text.h`。新增覆盖层文字时，同时检查 `LoadOverlayFonts` 的字形集合，避免繁体字缺失。中文字体不可用时，覆盖层回退到英语。
3. 语言偏好值为 `auto`、`zh-Hans`、`zh-Hant`、`en`。保留存储中的游戏标识和引擎识别结果，仅在展示时翻译。

## 本地构建与测试

在 Windows 上准备支持 C++20 的 MSVC、Windows SDK、CMake 3.24 或更高版本和 .NET 8 SDK。从仓库根目录运行以下 PowerShell 命令。首次构建托管项目需要还原 NuGet 依赖。

### 原生核心

```powershell
cmake -S . -B build-x64 -A x64
cmake --build build-x64 --config Release --parallel
ctest --test-dir build-x64 -C Release --output-on-failure

cmake -S . -B build-win32 -A Win32
cmake --build build-win32 --config Release --parallel
ctest --test-dir build-win32 -C Release --output-on-failure
```

两个架构使用独立构建目录。输出位于各自的 `bin/Release`，包括 `SteamLanBridge.dll`、`slb_launch.exe` 和 `version.dll`。默认启用 `SLB_BUILD_TESTS`。回环测试需要本机允许进程建立 TCP / UDP 连接。

### 管理器

```powershell
dotnet build gui/SteamLanBridge.Gui/SteamLanBridge.Gui.csproj -c Release
dotnet run --project gui/SteamLanBridge.Gui.Tests/SteamLanBridge.Gui.Tests.csproj -c Release
```

普通 GUI 构建不包含完整的多架构发布目录。测试安装功能时使用匹配版本的完整发布包。界面冒烟测试可用 `--smoke-ui` 启动，`SLB_DATA_DIR` 指定隔离数据目录，`SLB_GUI_TRACE` 和 `SLB_GUI_SCREENSHOT` 分别指定跟踪文件和截图路径。

## 持续集成与发布

[Build 工作流](https://github.com/Wcraft233/steam-lan-bridge/actions/workflows/build.yml) 对主分支、版本标签和拉取请求执行检查，也支持手动运行。

| 阶段 | 检查和产物 |
| --- | --- |
| x64 / Win32 | 编译、代理导出检查、CTest、独立测试目标的端到端冒烟测试，生成两个原生包 |
| GUI | 组装两种架构的文件，运行服务测试和启动测试，构建加载器插件，打包图形版及五个插件包 |
| 正式发布 | 仅 `v*` 标签触发。前置任务成功后上传八个 ZIP 及对应的 SHA-256 校验文件 |

发版前同步 `CMakeLists.txt`、GUI 项目、BepInEx 5 和 MelonLoader 两个项目及插件声明中的版本。发布后核对标签指向、附件名称和摘要。

自动化测试覆盖配置、语言、回环通信、检测、状态和管理器服务。真实 Steam / EOS 房间、第三方加载器组合和不同渲染后端的游戏内交互仍需单独验证。
