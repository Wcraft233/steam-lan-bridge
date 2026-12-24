# 图形界面

`SteamLanBridge.Gui.exe` 是 Windows 10/11 x64 的桌面管理器。它负责找到游戏、识别游戏文件、安装和卸载直连桥模组；联机参数在抓取到联机请求时填写，并保存为程序管理的内部临时配置。

GUI 从发布包 `SteamLanBridge-Gui-win-x64.zip` 运行，自包含 .NET 运行环境。包内的 `payload/x64` 和 `payload/x86` 分别用于 x64、Win32 游戏。

## 主窗口

顶部一行从左到右为搜索框、**刷新**、**添加本地游戏**，不再显示额外的内部标题栏、列表表头或排序/分组下拉框。搜索框使用与界面一致的圆角边框和搜索图标。**刷新**启动时自动执行一次，也可手动重新扫描 Steam 游戏库；**添加本地游戏**选择一个 `.exe`，用于非 Steam 游戏或 Steam 自动选错主程序的情况。

界面逻辑尺寸和控件按初始版本的 75% 显示，文字按 87.5% 显示；窗口按当前 DPI 自动缩放，默认外框为 850×480 DIP（在 150% 缩放下约为 1275×720 像素）。中间列表使用加高的行距，每行在游戏名前显示本地 Steam 缓存中的小图标（没有 Steam 缓存图时回退到可执行文件图标），清除与边缘相连的近黑色背景；游戏名后依次显示彩色来源图标（Steam、导入，并预留 Epic、Uplay）和已识别的引擎图标，未识别引擎不占位。列表只保留游戏名一列，按“已安装、有更新、未安装”分组，按名称升序排列。顶部可以按名称、AppID、路径、引擎或加载器搜索。Steam 游戏名优先使用 `appcache/appinfo` 中按当前 Steam 语言保存的翻译；没有翻译时回退到清单里的名称。悬停游戏名显示完整名称和可执行文件路径；悬停来源或引擎图标显示对应名称；右键游戏显示“打开文件位置”，打开资源管理器并选中游戏 exe。右侧用 x64／x86 气泡显示架构，用真实 Unity、Unreal、Godot、Java 和 Electron（Chrome 图标）图标显示引擎，并为检出的反作弊组件显示对应厂商图标，悬浮可查看名称；同时显示完整路径、模组版本和可用操作；旧版或版本未知的安装提供升级按钮。界面图标使用随程序打包的 PNG 资源。列表采用柔和的交替行底色，选中行固定使用浅蓝背景和深蓝文字，主按钮使用蓝色背景与白色图标；检测到反作弊时，安装按钮使用深红色底色。详情气泡、次要文字和按钮反馈色保持统一。主窗口、详情面板和通知使用 PerMonitorV2，移动到不同 DPI 的显示器时会重排手写布局并重新生成对应尺寸的游戏图标。

## 联机时设置与临时配置

安装模组后会自动加载：检测到已安装的 BepInEx 5 / MelonLoader / UE4SS 时按对应插件形式安装；没有加载器时在游戏 exe 所在目录放置自动注入代理。直接从 Steam / 桌面启动即可加载；不再先弹出设置窗口，也不再提供“编辑配置”按钮或用户本地配置文件。

程序会在启动前准备该游戏的内部临时配置：第一次使用默认值，之后读取上次保存的值。转发参数改为在抓取到联机行为时设置：

- 游戏开始建房时（调用 `CreateListenSocketP2P` 或 Steam 大厅接口 `CreateLobby`），弹出“主机设置”，角色下拉默认“主机端”；填写主机对外监听端口（TCP）；保存后程序重新绑定监听端口并写回临时配置。目标地址默认 `127.0.0.1`。手动改选“加入端”时切换为地址和端口输入。
- 游戏调用 `ConnectP2P`、`SendP2PPacket` 或 `EOS_P2P_SendPacket` 尝试加入时，弹出“加入联机”，角色下拉默认“加入端”；两个输入框带入上次保存的地址和端口（首次为空），可改选“主机端”切换为监听端口输入。
- 主机已经创建房间后，邀请/握手的出站 P2P 流量会转发给真实 Steam，不再误弹加入窗口。加入端确认一次地址后，同一远端身份发起的后续连接沿用该地址，不再重复弹窗。

Steam / EOS P2P 接管与加入弹窗始终启用，没有关闭开关。P2P 接管只使用 TCP 隧道，默认配置关闭 UDP，界面不显示 UDP 选项。临时配置放在 SteamLanBridge 数据根目录的 `installs/runtime` 下，由程序管理，不需要手动编辑；日志和状态文件仍写在安装目录。

## 联机提示

模组启动成功后，由模组自身在游戏进程里显示“SteamLanBridge <版本> 已加载”的提示，不再依赖 GUI；提示需要按任意键或点击关闭按钮关闭。GUI 每 700 毫秒读取已安装游戏的 `slb_status.txt`；当某游戏出现活动的 TCP 连接或 UDP 会话，并且该状态对应的进程仍在运行时，GUI 显示“已接管联机转发”：

> **已接管联机转发**  
> `<游戏名>` 正在通过直连桥传输（TCP 1 个连接）。

提示约 4.2 秒后自动消失，点击提示或右上角“×”可立即关闭。它不会抢占焦点。由于是独立顶层窗口，在窗口化或无边框全屏下可见；独占全屏可能遮住它。Host 通过 FRP 收到入站连接、Join 调用的适配器连入本机桥，或弹窗模式下 Join 的 Steam 接管连接建立时，都会触发该提示。

Unity / Unreal 游戏（`ui.mode=overlay`）在 D3D11 / D3D12 Present、OpenGL `wglSwapBuffers` 或 Vulkan `vkQueuePresentKHR` 上绘制 ImGui 覆盖层：主机/加入设置弹窗和模组加载提示都画在游戏画面里，独占全屏下也可见；覆盖层接管鼠标键盘输入，弹出时游戏输入暂停。其他引擎（`ui.mode=popup`）或初始化失败时回退到外部置顶弹窗；这种情况下独占全屏可能遮住窗口。

覆盖层按游戏窗口当前 DPI 缩放样式、输入框、按钮和通知边距，DPI 变化时按新像素尺寸重建字体及渲染后端字体纹理。原生回退弹窗和通知使用线程级 PerMonitorV2，不修改游戏进程的全局 DPI 感知设置，并响应 `WM_DPICHANGED` 重排控件和缩放字体。

## 扫描 Steam

程序按以下顺序定位 Steam：

1. 当前用户的 `HKCU\Software\Valve\Steam` 注册表项；
2. `HKLM\SOFTWARE\WOW6432Node\Valve\Steam`，再尝试 `HKLM\SOFTWARE\Valve\Steam`；
3. 默认安装目录 `Program Files (x86)\Steam`、`Program Files\Steam`。

随后读取 `steamapps\libraryfolders.vdf` 中的库目录，遍历各库的 `steamapps\appmanifest_*.acf`。Steamworks Shared 公共文件对应的应用（AppID `228980`、清单 `Steamworks Shared`）不会作为游戏加入列表。游戏的可执行文件通过名称相似度、顶层目录、`Shipping` 命名、文件大小等规则从游戏目录中挑选，并排除常见运行库、反作弊和安装器文件。部分游戏有多个主程序，或主程序名称与游戏名差异较大；遇到这种情况，用“添加游戏…”直接选择正确的 exe。

扫描只读取清单、目录和 PE 头，不启动游戏，也不修改游戏目录。

## x64 / Win32 识别

右侧架构气泡及其悬浮提示来自所选 exe 的 PE COFF Machine 字段：

- `Win32`：0x014C；
- `x64`：0x8664；
- `ARM64`：0xAA64；
- 读取失败或其它值显示“未知”。

安装模组要求版本为 x64 或 Win32；ARM64 游戏会保留在列表里，但安装按钮不可用。

## 引擎识别

引擎信息来自基础探测，结果为“未识别”时不影响安装：

- 同目录有 `UnityPlayer.dll`：显示 `Unity`，同时有 `GameAssembly.dll` 时显示 `Unity IL2CPP`；
- 可执行文件名包含 `-Win64-Shipping` / `-Win32-Shipping`，或向上几层存在 `Engine\Binaries`：显示 `Unreal Engine`；
- exe 同目录有 `.pck` 文件或 `.godot` 目录，版本信息包含 Godot，或程序头尾包含 `Godot Engine` 标记：显示 `Godot`，支持内嵌 PCK 的导出游戏。

后续引擎适配通过 `IEngineProbe` 接口加入 `EngineDetector`，无需修改列表、安装或卸载逻辑。识别结果显示在引擎图标的悬浮提示中，尚未根据引擎自动套用专属参数。

## 反作弊提示

安装或升级模组前，程序会按游戏目录中的文件或目录名称查找反作弊组件：EasyAntiCheat、BattlEye、Riot Vanguard、nProtect GameGuard、XIGNCODE3、PunkBuster、AntiCheatExpert。EasyAntiCheat、BattlEye 和 Riot Vanguard 使用各自的厂商图标，其余使用通用反作弊盾牌图标。详情页在引擎信息旁显示反作弊图标和名称。

检测到反作弊时，“安装模组”按钮使用深红色底色。点击安装或升级会先弹出警告窗口，其中“我已了解风险，继续安装”按钮至少等待 5 秒后才能点击；取消或关闭窗口不会执行安装。

## 安装与卸载

安装目录按游戏分开：

```text
%LOCALAPPDATA%\SteamLanBridge\
├── state.json
└── installs\
    ├── runtime\
    │   └── steam_<AppID>.ini
    ├── steam_<AppID>\
    │   ├── SteamLanBridge.dll
    │   ├── slb_launch.exe
    │   └── version.dll
    └── manual_<hash>\
        └── ...
```

- `state.json` 保存游戏库和安装状态。
- 安装时按游戏版本复制 `payload/x64` 或 `payload/x86`（Win32）中的 DLL 和启动器，不再写入 `slb_config.ini`。检测到加载器时从 `payload/<arch>/loaders` 安装对应插件，并把原生 DLL 和 `slb_auto.txt` 放入插件目录；没有加载器时复制 `version.dll` 自动注入代理。
- 安装或点击“启动游戏”时会准备 `installs\runtime\<游戏ID>.ini`（首次用默认值，之后读取上次设置）。无加载器时自动注入会把同名 `version.dll` 和 `slb_auto.txt` 放到游戏 exe 所在目录；`slb_auto.txt` 记录 `EXE=` 游戏可执行文件名，代理只在该进程里设置 `SLB_CONFIG` 并加载安装目录里的 `SteamLanBridge.dll`，忽略 `UnityCrashHandler*.exe` 等辅助进程。加载器模式下，原生 DLL 的 `DllMain` 会从同目录的 `slb_auto.txt` 读取配置路径。
- 安装已完成时可直接从 Steam / 桌面启动。由 Steam 扫描加入的游戏，在 GUI 中点击“启动游戏”会请求 Steam 通过 `steam://rungameid/<AppID>` 启动；通过“添加游戏”加入的游戏仍直接启动 exe。只有加载器模式和自动注入都不可用时才回退到 `slb_launch.exe` 注入。之后抓取到建房/加入请求时弹窗修改参数并写回临时配置。日志 `slb.log` 与状态 `slb_status.txt` 仍写在安装目录。
- “打开安装目录”用于查看日志和状态文件。
- “卸载模组”会删除 `%LOCALAPPDATA%\SteamLanBridge\installs\` 下由本程序管理的安装目录，以及游戏目录里由本程序写入的 `version.dll`、`slb_auto.txt` 或加载器插件目录，并清除安装记录；不会删除加载器本身。临时配置保留，重新安装同一游戏后会读取上次设置。游戏本体和存档不受影响。若游戏正在使用 DLL，请先退出游戏再卸载。
- 设置环境变量 `SLB_DATA_DIR` 可以把 `state.json` 和 `installs` 放到其他目录；默认值为 `%LOCALAPPDATA%\SteamLanBridge`。

## 已知范围

- 界面为中文，支持 Windows 10/11 x64；可管理 Win32 和 x64 游戏。
- Steam / EOS P2P 接管在 x64 游戏中始终启用，没有关闭开关；旧版 Steam / EOS 接口见 [SNS_ADAPTER.md](SNS_ADAPTER.md) 和 [EOS_ADAPTER.md](EOS_ADAPTER.md)。
- GUI 管理直连桥、配置、日志和 Steam 扫描；BepInEx 5 / MelonLoader / UE4SS 外壳见 [INTEGRATIONS.md](INTEGRATIONS.md)。
- 扫描和安装依赖本机 Steam 文件与本地磁盘，不联网下载游戏或模组。

## 测试

`gui/SteamLanBridge.Gui.Tests` 在 GitHub Actions 中运行，不依赖真实 Steam 安装：

- PE 头 x86/x64/ARM64/无效文件识别；
- Unity、Unreal、Godot 探测与未知结果；
- VDF 库目录和 ACF 清单解析、主 exe 选择、Steam 图标发现；
- 分片 appinfo 的本地翻译读取，以及游戏搜索和按安装状态分组；
- 75% 界面缩放、96–192 DPI 换算、舍入和缩放图标尺寸；
- 模组版本记录、升级可用性判断和状态持久化；
- 安装文件生成、默认配置、卸载和越界路径拒绝；
- 状态 JSON 读写；
- 配置编辑的 INI 读写与校验、桥状态解析。
