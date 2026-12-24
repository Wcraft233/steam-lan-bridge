# SteamLanBridge

把 Windows 上只支持 Steam / EOS 联机的游戏，变成可以通过局域网 IP 或自己的服务器联机：主机端提供 TCP 隧道端口，加入端在游戏发起联机时弹窗输入主机的 IP 或域名和端口。

## 能做什么

- **把平台联机变成 IP 直连**：Steam、EOS 的跨平台联机游戏都支持；跨公网时在主机外使用 FRP 等端口映射即可。
- **主机端隧道**：把游戏 P2P 数据搬到可分享的 TCP 端口，供朋友连接。
- **加入端弹窗**：游戏尝试加入联机时弹窗输入主机的直连 IP / 域名和端口。
- **Steam / EOS P2P 接管（x64）**：保留真实平台登录、好友和大厅，把实际 P2P 数据改走自己的 TCP 隧道。默认开启，不需要切换。
- **抓取到联机请求时设置参数**：游戏建房或尝试加入时才弹窗设置，不再在点击“启动游戏”时弹出。
- **桌面 GUI**：扫描 Steam 游戏库、添加本地游戏 exe、识别 x64 / Win32、基础引擎探测（Unity、Unreal、Godot、Electron、Java）、安装/卸载模组；列表从本地 Steam 缓存读取方形游戏图标，并按 Steam 当前语言显示游戏名翻译，支持搜索和按安装状态分组。
- **加载提示**：模组启动成功后由模组自身在游戏中显示“SteamLanBridge … 已加载”；联机开始转发后 GUI 显示“已接管联机转发”。

## 下载

- 图形界面：[SteamLanBridge-Gui-win-x64.zip](https://github.com/Wcraft233/steam-lan-bridge/releases/latest/download/SteamLanBridge-Gui-win-x64.zip)

## 怎么用

1. 解压并运行 `SteamLanBridge.Gui.exe`。
2. 点击“刷新”扫描 Steam 游戏库，或点击“添加本地游戏”选择 exe。
3. 选择游戏并点击“安装模组”。
4. 安装模组后已经启用自动加载：可以直接从 Steam、桌面快捷方式或 GUI 的“启动游戏”启动，不再需要经过 GUI。通过 Steam 扫描加入的游戏，GUI 的“启动游戏”会请求 Steam 启动；手动添加的游戏直接启动 exe。GUI 检测到 BepInEx 5 / MelonLoader / UE4SS 时会自动按对应加载器插件形式安装；没有加载器时使用 `version.dll` 自动注入。
5. 程序自动准备内部临时配置；第一次使用时使用默认值，之后读取上次保存的设置。
6. 游戏建房或加入时弹出设置窗口。保存后立即应用到本次联机，并写入内部临时配置供下次启动读取。
7. 模组启动成功后，由模组自身在桌面右上角显示“SteamLanBridge <版本> 已加载”，可用于确认模组确实加载；按任意键或点击关闭按钮关闭提示。

## 联机时设置

### 主机端

当游戏开始建房时（调用 `CreateListenSocketP2P` 或 Steam 大厅接口 `CreateLobby`），弹出“SteamLanBridge 主机设置”窗口：

- 填写主机对外监听端口（TCP），默认 `30001`，范围 `1–65535`。
- 角色下拉框默认选“主机端”；可以手动改为“加入端”。
- 保存后程序重新绑定 TCP 监听端口，并把新端口写回内部临时配置。
- 目标地址默认 `127.0.0.1`，目标端口默认 `27015`，用于普通直连回退。
- 不显示 UDP 设置；Steam / EOS P2P 接管只使用 TCP 隧道。

主机在内网时，在 **主机端** 运行 FRP，把公网端口映射到主机窗口里设置的监听端口。FRP 只需映射 TCP；加入端不需要运行 FRP。也可以使用云服务器端口转发、WireGuard 或 ZeroTier。

### 加入端

当游戏尝试通过 `ConnectP2P`、`SendP2PPacket` 或 `EOS_P2P_SendPacket` 发起联机时，弹出“SteamLanBridge 加入联机”窗口。角色下拉框默认选“加入端”，可以手动改为主机端。上次成功输入的地址和端口会写入内部临时配置，下次启动继续带入；第一次使用时两个输入框为空：

- 第一栏填主机的直连 IP 或域名；
- 第二栏填端口，范围 `1–65535`。

点击“确定”后开始连接；主机端需要是已创建房间的那一方。使用 FRP 时填映射后的公网域名/IP 和端口；点击“取消”会结束本次连接尝试。弹窗里改选主机端时，第一栏会切换为主机 TCP 监听端口，默认 `30001`。

主机已创建房间后，邀请或握手产生的出站 P2P 流量会继续走真实 Steam，不再弹出加入窗口。加入端确认地址后，同一对端的后续连接会复用已确认的地址，避免重复弹窗。

## 参数说明

| 参数 | 说明 |
|---|---|
| 主机监听端口 | 主机对外提供、给朋友或 FRP 连接的 TCP 端口，默认 `30001` |
| 目标地址 / 目标端口 | 主机默认 `127.0.0.1` / `27015`，用于普通直连回退 |
| 加入地址 / 端口 | 加入时弹窗输入；初始为空，支持域名 |
| TCP 连接超时 | 默认 3000 毫秒 |

Steam / EOS P2P 接管始终启用：支持 `ISteamNetworkingSockets` v011–v013、旧版 `ISteamNetworking` v006 和 EOS P2P。EOS 会自动识别 `EOSSDK-Win64-Shipping.dll`；只用 EOS 登录、实际数据不走 EOS P2P 的游戏不会被接管。详细说明见 [docs/SNS_ADAPTER.md](docs/SNS_ADAPTER.md) 和 [docs/EOS_ADAPTER.md](docs/EOS_ADAPTER.md)。

## 注意

- 无加载器时自动注入会在游戏 exe 所在目录放置 `version.dll` 和 `slb_auto.txt`（指向本程序的 DLL、内部临时配置和游戏 exe 文件名）。代理只会在 `EXE=` 指定的游戏进程里加载模组，避免 Unity 的 `UnityCrashHandler*.exe` 等项目辅助进程重复启动网络服务。游戏更新或 Steam 校验可能删除这些文件，重新点“安装模组”即可恢复；如果目录里已有别的 `version.dll`，安装会提示冲突。
- 检测到 BepInEx 5、MelonLoader 或 UE4SS 时，会改用对应加载器的插件目录安装（例如 `BepInEx/plugins/SteamLanBridge`、`Mods/SteamLanBridge`、`ue4ss/Mods/SteamLanBridge`），不写 `version.dll`。卸载只删除本程序的插件目录；不会安装或删除加载器本身。
- Unity / Unreal 游戏在 D3D11 / D3D12 / OpenGL / Vulkan 下使用游戏内 ImGui 覆盖层绘制主机/加入弹窗和加载提示，真正的独占全屏也能显示（内嵌弹窗不依赖加载器）。其他引擎或初始化失败时回退到外部置顶弹窗；外部加载提示在独占全屏下可能被遮住，排查时请改用无边框或窗口全屏。
- 主机端口用于公网时，请用防火墙或云安全组限制来源；外部端口映射请开启认证和 TLS。公开链路建议叠加 VPN 或可信隧道。
- 模组会注入游戏进程。带反作弊的游戏可能阻止加载，请先确认游戏 EULA 与反作弊规则；仅用于你合法拥有的游戏和私人联机房间。
- 本项目与 Valve、Steam、Epic、FRP 官方均无关联。

## License

[MIT](LICENSE)
