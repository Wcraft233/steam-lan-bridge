# SteamLanBridge

把 Windows 上只支持 Steam / EOS 联机的游戏，变成可以通过局域网 IP 或自己的服务器联机：主机端提供 TCP 隧道端口，加入端在游戏发起联机时输入主机的 IP 或域名和端口。

## 能做什么

- **Steam / EOS P2P 接管（x64）**：保留平台登录、好友和大厅，把实际 P2P 数据改走自己的 TCP 隧道。
- **桌面 GUI**：扫描 Steam 游戏库、或者手动添加游戏，自动识别并管理模组安装情况。

## 下载

- 图形界面：[SteamLanBridge-Gui-win-x64.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-Gui-win-x64.zip)
- 其他构建包：[Releases](https://github.com/Wcraft233/steam-lan-bridge/releases)

## 怎么用

1. 解压并运行 `SteamLanBridge.Gui.exe`。界面默认跟随 Windows，可在右上角切换简体中文、繁體中文或 English。
2. 点击“刷新”扫描 Steam 游戏库，或点击“添加本地游戏”选择 exe。
3. 选择游戏并点击“安装模组”。如果游戏带有反作弊组件，详情页会显示对应的厂商图标，安装按钮会变成深红色；安装或升级前会弹出警告，需要等待 5 秒后才能确认继续。
4. 安装完成后可以直接从 Steam、桌面快捷方式或 GUI 的“启动游戏”启动。通过 Steam 扫描加入的游戏，GUI 会请求 Steam 启动；手动添加的游戏会直接启动 exe。
5. 游戏建房或加入时弹窗设置主机或加入端；保存后立即生效，并在下次启动时继续使用。
6. 模组加载成功后，会显示“SteamLanBridge 已加载”提示：Unity / Unreal 游戏内直接显示，其他引擎或回退模式下使用桌面置顶提示。

## 联机

### 主机端

游戏开始建房时弹出主机设置窗口，默认角色为“主机端”，监听端口默认 `30001`。主机在内网时，可以在主机上运行 FRP 等端口映射工具，把公网端口映射到这个 TCP 端口；FRP 只需要映射 TCP，加入端不需要运行 FRP。也可以使用云服务器端口转发、WireGuard 或 ZeroTier。

### 加入端

游戏尝试加入联机时弹出加入窗口，默认角色为“加入端”。填写主机的直连 IP 或域名以及端口，点击“确定”开始连接；主机需要已经创建房间。点击“取消”会结束本次连接尝试。上次使用的地址和端口会保留到下次启动。

Steam / EOS P2P 接管始终启用，支持 `ISteamNetworkingSockets` v011–v013、旧版 `ISteamNetworking` v006 和 EOS P2P。EOS 会自动识别 `EOSSDK-Win64-Shipping.dll`。详细说明见 [SNS 适配说明](docs/SNS_ADAPTER.md)、[EOS 适配说明](docs/EOS_ADAPTER.md) 和 [配置说明](docs/CONFIG.md)。

## 注意

- 反作弊组件有可能会阻止模组加载，或者带来账号风险。安装前的警告和 5 秒等待不能保证不会被拦截，请自行确认游戏规则；反作弊图标和警告只是提示，不代表游戏允许使用模组。
- 无加载器时，自动注入会在游戏 exe 所在目录放置 `version.dll` 和 `slb_auto.txt`。游戏更新或 Steam 校验可能删除这些文件，重新点击“安装模组”即可恢复；如果目录里已有其他 `version.dll`，安装会提示冲突。
- 检测到 BepInEx 5、MelonLoader 或 UE4SS 时，会自动按对应加载器的插件形式安装，不写入 `version.dll`。卸载只删除本程序安装的模组文件，不会安装或删除加载器本身。
- Unity / Unreal 游戏通常使用游戏内弹窗和加载提示，D3D11 / D3D12 / OpenGL / Vulkan 和独占全屏下也能显示。其他引擎或初始化失败时会回退到外部置顶弹窗，独占全屏下可能被遮挡。
- 主机端口用于公网时，请用防火墙或云安全组限制来源；外部端口映射请开启认证和 TLS。公开链路建议叠加 VPN 或可信隧道。
- 本项目与 Valve、Steam、Epic、FRP 官方均无关联。

## 文档

- [图形界面说明](docs/GUI.md)
- [配置说明](docs/CONFIG.md)
- [加载器与插件集成](docs/INTEGRATIONS.md)
- [SNS 适配说明](docs/SNS_ADAPTER.md)
- [EOS 适配说明](docs/EOS_ADAPTER.md)
- [架构说明](docs/ARCHITECTURE.md)

## License

[MIT](LICENSE)
