# 加载器集成

[项目首页](https://github.com/Wcraft233/steam-lan-bridge) · [发布包](https://github.com/Wcraft233/steam-lan-bridge/releases/latest) · [配置和状态参考](https://github.com/Wcraft233/steam-lan-bridge/blob/main/docs/CONFIG.md)

本页也随独立插件包分发。插件负责在游戏启动时加载 `SteamLanBridge.dll`，转发、联机弹窗和状态记录由原生核心提供。加载器需要提前安装，插件包不含加载器本身。

> [!IMPORTANT]
> 先确认游戏允许使用第三方模组。安装和更新前退出游戏。同一游戏请选择图形版管理或手动安装其中一种方式，避免重复加载和文件归属冲突。

## 选择安装方式

**图形版管理。** 在管理器中选择游戏主程序，点击 **安装模组**。管理器依次检测 BepInEx 5、MelonLoader、UE4SS，命中后在对应目录安装插件。没有匹配项时，使用游戏 EXE 同目录的 `version.dll` 和 `slb_auto.txt`。若已有其他程序的同名文件，请先了解现有安装，避免覆盖。

**手动安装。** 已有兼容加载器且需要单独维护 INI 时，从发布页选择下表中的 ZIP。按游戏进程选择位数，`x86` 对应 Win32。Steam / EOS P2P 适配只支持 x64，Win32 版可用普通 TCP、UDP 转发和端口检测。

| 加载器 | 下载文件 | 解压位置 |
| --- | --- | --- |
| BepInEx 5，Unity Mono | `SteamLanBridge-BepInEx5-x64.zip` 或 `SteamLanBridge-BepInEx5-x86.zip` | 游戏根目录 |
| MelonLoader 0.7.x，Unity | `SteamLanBridge-MelonLoader-x64.zip` 或 `SteamLanBridge-MelonLoader-x86.zip` | 游戏根目录 |
| UE4SS，Unreal | `SteamLanBridge-UE4SS.zip`，仅 x64 | 当前 UE4SS 使用的 `Mods` 目录 |

## 核对目录结构

以下结构适用于手动安装。图形版会写入 `slb_auto.txt` 指向自己的运行配置，插件旁通常没有 `slb_config.ini`。

### BepInEx 5

```text
<游戏目录>\
└── BepInEx\plugins\SteamLanBridge\
    ├── SteamLanBridge.BepInEx5.dll
    ├── SteamLanBridge.dll
    └── slb_config.ini
```

管理器识别 `BepInEx\core\BepInEx.dll`，同时排除存在 `BepInEx.Core.dll` 的布局。此插件面向 BepInEx 5，未提供 BepInEx 6 IL2CPP 专用插件。

### MelonLoader

```text
<游戏目录>\
└── Mods\SteamLanBridge\
    ├── SteamLanBridge.MelonLoader.dll
    ├── SteamLanBridge.dll
    └── slb_config.ini
```

管理器检查 EXE 同目录的 `MelonLoader` 文件夹及其中的 `MelonLoader*.dll`。插件放在 `Mods` 下，注意不要在解压时多套一层 `Mods`。

### UE4SS

```text
<UE4SS 目录>\Mods\SteamLanBridge\
├── enabled.txt
├── SteamLanBridge.dll
├── slb_config.ini
└── Scripts\
    └── main.lua
```

常见位置为 `Binaries\Win64\ue4ss\Mods`，以当前游戏实际的 UE4SS 目录为准。管理器从 EXE 所在目录开始向上检查，最多检查四级。Lua 加载脚本需要 `package.loadlib`，如果当前环境未提供该函数，此插件无法加载。具体游戏兼容性需要实测。

## 配置与首次启动

1. **确认配置来源。** 图形版用户在游戏弹窗中填写联机设置。独立包附带的 `slb_config.ini` 是主机示例，默认启用 TCP 和 UDP。按需修改角色和端口，尤其要核对本机游戏目标端口。
2. **选择语言。** 图形版在右上角切换。独立安装可在 INI 旁放置 `ui-language.txt`，内容为 `auto`、`zh-Hans`、`zh-Hant` 或 `en`。下次启动生效。
3. **按原方式启动游戏。** 查看加载器日志中的 `SteamLanBridge` 或 `native core loaded`，再确认游戏中显示加载提示。
4. **核对运行状态。** 打开 `slb_status.txt`，检查 `config`、`pid`、`updated` 和 `tcp.bound_port`。加载器报告 DLL 已载入后，原生核心仍可能因配置或端口错误停止启动。

BepInEx 5 和 MelonLoader 插件发现同目录的 `slb_config.ini` 时会将该路径提供给原生核心。混用手动版和管理器时，旧 INI 可能使游戏读到意外设置。以状态文件的 `config` 为准。

## 更新与卸载

| 来源 | 更新 | 卸载 |
| --- | --- | --- |
| 图形版管理 | 使用新版管理器的 **升级到 <版本>** | 通过 **卸载模组** 清理管理器拥有的文件，保留加载器和联机设置 |
| 手动安装 | 退出游戏，备份 INI 和语言偏好，使用同一版本、对应架构的插件及原生 DLL | 仅移除本包放入专属目录的文件，保留个人配置和其他模组 |

若更新后不再加载，核对游戏进程位数、加载器版本和实际插件目录。若能看到加载器日志却没有状态文件，先查看原生 DLL 旁的 `slb.log`，再检查 INI 指定的日志路径。
