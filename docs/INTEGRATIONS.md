# 加载器集成

[项目首页](https://github.com/Wcraft233/steam-lan-bridge) · [发布包](https://github.com/Wcraft233/steam-lan-bridge/releases/latest) · [配置和状态参考](https://github.com/Wcraft233/steam-lan-bridge/blob/main/docs/CONFIG.md)

加载器插件在 Windows x64 和 Win32 游戏启动时加载 `SteamLanBridge.dll`。原生核心负责 Steam／EOS P2P 隧道、联机弹窗和状态记录。

[Photon PUN 2 房主直连](https://github.com/Wcraft233/steam-lan-bridge/blob/main/docs/PHOTON.md)使用图形版按本地游戏版本编译的 BepInEx 5 插件。

## 选择安装方式

**图形版**会依次识别 BepInEx 5、MelonLoader 和 UE4SS。选中游戏并点击 **安装模组** 后，管理器将插件写入对应目录，通过 `slb_auto.txt` 指向运行配置。

**手动安装**适合已配置加载器、希望自行维护 INI 的玩家。退出游戏，按游戏主程序的位数选择插件包，Win32 对应 `x86`。

| 加载器 | 下载文件 | 解压位置 |
| --- | --- | --- |
| BepInEx 5，Unity Mono | `SteamLanBridge-BepInEx5-x64.zip` 或 `SteamLanBridge-BepInEx5-x86.zip` | 游戏根目录 |
| MelonLoader 0.7.x，Unity | `SteamLanBridge-MelonLoader-x64.zip` 或 `SteamLanBridge-MelonLoader-x86.zip` | 游戏根目录 |
| UE4SS，Unreal Engine x64 | `SteamLanBridge-UE4SS.zip` | UE4SS 使用的 `Mods` 目录 |

## 核对手动安装目录

每个插件目录都包含 `SteamLanBridge.dll` 和 `slb_config.ini`，其余文件取决于加载器。

| 插件目录 | 加载入口 | 识别依据 |
| --- | --- | --- |
| `BepInEx\plugins\SteamLanBridge\` | `SteamLanBridge.BepInEx5.dll` | BepInEx 5 的 `BepInEx\core\BepInEx.dll` |
| `Mods\SteamLanBridge\` | `SteamLanBridge.MelonLoader.dll` | EXE 旁 `MelonLoader` 目录中的 `MelonLoader*.dll` |
| `ue4ss\Mods\SteamLanBridge\` | `enabled.txt` 和 `Scripts\main.lua` | 从游戏主程序目录向上查找 UE4SS，最多检查四级 |

UE4SS 常见位置是 `Binaries\Win64\ue4ss\Mods`。Lua 脚本使用 `package.loadlib` 加载原生核心。

## 首次启动

1. 手动安装包附带房主配置，默认监听 TCP `30001` 并启用加入弹窗。固定加入指定房间时，按[配置参考](https://github.com/Wcraft233/steam-lan-bridge/blob/main/docs/CONFIG.md)填写房主地址和端口。
2. 图形版在 **设置 → 通用 → 语言 / Language** 切换语言。手动安装可在 INI 旁写入 `ui-language.txt`，内容为 `auto`、`zh-Hans`、`zh-Hant` 或 `en`。
3. 启动游戏，在加载器日志中查找 `SteamLanBridge` 或 `native core loaded`，查看游戏内的加载提示。
4. 打开 `slb_status.txt`，核对 `config`、`pid`、`updated`。房主查看 `tunnel.listen`，双方通过 `steam.adapter.connections` 查看会话数。

## 更新和卸载

| 来源 | 更新 | 卸载 |
| --- | --- | --- |
| 图形版 | 在新版管理器中点击 **升级到 <版本>** | 点击 **卸载模组** |
| 手动安装 | 退出游戏，保留 INI 与语言偏好，替换插件和原生 DLL | 移除本包放入插件目录的文件，保留个人配置 |
