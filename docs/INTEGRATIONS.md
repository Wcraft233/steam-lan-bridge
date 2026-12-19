# 模组加载器外壳

发布包附带现成的加载外壳，用于不想通过 `slb_launch.exe` 注入的游戏。外壳只负责在游戏启动时加载 `SteamLanBridge.dll`，桥接、检测和 Steam SNS 接管逻辑都在同一个原生核心中。

## BepInEx 5（Unity Mono）

根据游戏选择 `SteamLanBridge-BepInEx5-x64.zip` 或 `SteamLanBridge-BepInEx5-x86.zip`（Win32 版），解压到游戏根目录。目录结构应为：

```text
<游戏目录>\
└── BepInEx\
    └── plugins\
        └── SteamLanBridge\
            ├── SteamLanBridge.BepInEx5.dll
            ├── SteamLanBridge.dll
            └── slb_config.ini
```

游戏需要已安装 BepInEx 5（x64 游戏用 x64 版，Win32 游戏用 Win32 版）。启动游戏后，BepInEx 控制台会显示 `SteamLanBridge native core loaded`。插件会设置 `SLB_CONFIG` 为同目录的 `slb_config.ini`，再调用 `LoadLibraryW` 启动原生核心。

## MelonLoader（Unity）

根据游戏选择 `SteamLanBridge-MelonLoader-x64.zip` 或 `SteamLanBridge-MelonLoader-x86.zip`（Win32 版），解压到游戏根目录。目录结构：

```text
<游戏目录>\
└── Mods\
    └── SteamLanBridge\
        ├── SteamLanBridge.MelonLoader.dll
        ├── SteamLanBridge.dll
        └── slb_config.ini
```

需要已安装 MelonLoader 0.7.x（x64 或 Win32 与游戏一致）。模组在 `OnInitializeMelon` 中加载原生核心；MelonLoader 日志会出现 `SteamLanBridge native core loaded`。

## UE4SS（Unreal，Lua 加载）

下载 `SteamLanBridge-UE4SS.zip`，解压到游戏使用的 UE4SS `Mods` 目录，例如：

```text
<游戏目录>\Binaries\Win64\ue4ss\Mods\SteamLanBridge\
├── enabled.txt
├── SteamLanBridge.dll
├── slb_config.ini
└── Scripts\main.lua
```

`Scripts/main.lua` 调用 `package.loadlib(..., "luaopen_slb")`。原生 DLL 导出 `luaopen_slb`，DllMain 启动核心。这里提供的是 x64 版本，需要 UE4SS 的 Lua 环境保留 `package.loadlib`。如果 UE4SS 版本移除了该函数，可改用 `slb_launch.exe` 启动游戏。该外壳在 CI 中只验证打包和 DLL 导出，未在具体 Unreal 游戏中验证；首次使用请查看 `slb.log`。

## 配置

外壳附带的 `slb_config.ini` 是主机端示例。可直接编辑该文件，也可以复制到 SteamLanBridge GUI 安装后的配置目录按 GUI 的格式修改。要启用 Steam P2P 接管，在配置中加入：

```ini
[steam]
enabled=true
```

启用后仍由真实 Steam 处理登录、好友和大厅；`ISteamNetworkingSockets` 的 `ConnectP2P` 数据面被转到直连桥。详见 [SNS_ADAPTER.md](SNS_ADAPTER.md)。

## 当前范围

- 已提供 BepInEx 5、MelonLoader 0.7.x 的 Unity 外壳和 UE4SS 的 Unreal Lua 外壳；BepInEx 6 IL2CPP 仍可使用 `slb_launch.exe` 或后续添加专用入口。
- 使用外壳前请确认游戏允许加载第三方 DLL；带反作弊的游戏可能拒绝启动或封禁。
