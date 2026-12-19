# 图形界面

`SteamLanBridge.Gui.exe` 是 Windows 10/11 x64 的桌面管理器。它负责找到游戏、识别游戏文件、安装和卸载直连桥模组；联机参数保存在每个游戏的 `slb_config.ini` 中。

GUI 从发布包 `SteamLanBridge-Gui-win-x64.zip` 运行，自包含 .NET 运行环境。包内的 `payload/x64` 和 `payload/x86` 分别用于 x64、x86 游戏。

## 主窗口

顶部有两个按钮：

- **扫描 Steam 游戏**：启动时自动执行一次，也可手动刷新。
- **添加游戏…**：选择一个 `.exe`，用于非 Steam 游戏或 Steam 自动选错主程序的情况。

中间列表每行显示游戏名、位数、引擎、安装状态和可执行文件路径。底部显示最近一次操作结果及游戏库数量。右侧显示所选游戏的位数、引擎、路径和可用操作。

## 扫描 Steam

程序按以下顺序定位 Steam：

1. 当前用户的 `HKCU\Software\Valve\Steam` 注册表项；
2. `HKLM\SOFTWARE\WOW6432Node\Valve\Steam`，再尝试 `HKLM\SOFTWARE\Valve\Steam`；
3. 默认安装目录 `Program Files (x86)\Steam`、`Program Files\Steam`。

随后读取 `steamapps\libraryfolders.vdf` 中的库目录，遍历各库的 `steamapps\appmanifest_*.acf`。游戏的可执行文件通过名称相似度、顶层目录、`Shipping` 命名、文件大小等规则从游戏目录中挑选，并排除常见运行库、反作弊和安装器文件。部分游戏有多个主程序，或主程序名称与游戏名差异较大；遇到这种情况，用“添加游戏…”直接选择正确的 exe。

扫描只读取清单、目录和 PE 头，不启动游戏，也不修改游戏目录。

## 位数识别

“位数”来自所选 exe 的 PE COFF Machine 字段：

- `x86`：0x014C；
- `x64`：0x8664；
- `ARM64`：0xAA64；
- 读取失败或其它值显示“未知”。

安装模组要求位数为 x86 或 x64；ARM64 游戏会保留在列表里，但安装按钮不可用。

## 引擎识别

引擎列现在做基础探测，结果为“未识别”时不影响安装：

- 同目录有 `UnityPlayer.dll`：显示 `Unity`，同时有 `GameAssembly.dll` 时显示 `Unity IL2CPP`；
- 可执行文件名包含 `-Win64-Shipping` / `-Win32-Shipping`，或向上几层存在 `Engine\Binaries`：显示 `Unreal Engine`；
- exe 同目录有 `.pck` 文件：显示 `Godot`。

后续引擎适配通过 `IEngineProbe` 接口加入 `EngineDetector`，无需修改列表、安装或卸载逻辑。当前界面只显示识别结果，尚未根据引擎自动套用专属参数。

## 安装与卸载

安装目录按游戏分开：

```text
%LOCALAPPDATA%\SteamLanBridge\
├── state.json
└── installs\
    ├── steam_<AppID>\
    │   ├── SteamLanBridge.dll
    │   ├── slb_launch.exe
    │   └── slb_config.ini
    └── manual_<hash>\
        └── ...
```

- `state.json` 保存游戏库和安装状态。
- 安装时按游戏位数复制 `payload/x64` 或 `payload/x86` 中的 DLL 和启动器，并生成默认的主机端配置。配置中的 `target_port=27015`、`listen_port=30001/30002` 是示例值，启动前使用“编辑配置”改成游戏实际端口。
- 安装完成后，“启动游戏”调用安装目录中的 `slb_launch.exe`，把游戏路径和 `slb_config.ini` 传入。日志 `slb.log` 与状态 `slb_status.txt` 写在同目录。
- “打开安装目录”用于查看日志、状态和配置文件。
- “卸载模组”只会删除 `%LOCALAPPDATA%\SteamLanBridge\installs\` 下由本程序管理的安装目录，并清除安装记录。游戏本体目录和存档不受影响。若游戏正在使用 DLL，请先退出游戏再卸载。
- 设置环境变量 `SLB_DATA_DIR` 可以把 `state.json` 和 `installs` 放到其他目录；默认值为 `%LOCALAPPDATA%\SteamLanBridge`。

## 已知范围

- 界面为中文，支持 Windows 10/11 x64；可管理 x86 和 x64 游戏。
- 安装的模组是 IP:端口级直连桥。Steam SNS 适配器见 README 的后续工作。
- 配置文件需用系统默认编辑器修改；在 GUI 内直接填写参数的界面尚未实现。
- 扫描和安装依赖本机 Steam 文件与本地磁盘，不联网下载游戏或模组。

## 测试

`gui/SteamLanBridge.Gui.Tests` 在 GitHub Actions 中运行，不依赖真实 Steam 安装：

- PE 头 x86/x64/ARM64/无效文件识别；
- Unity、Unreal、Godot 探测与未知结果；
- VDF 库目录和 ACF 清单解析、主 exe 选择；
- 安装文件生成、默认配置、卸载和越界路径拒绝；
- 状态 JSON 读写。
