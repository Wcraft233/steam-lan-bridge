# Photon PUN 2 房主直连

[项目首页](../README.md) · [管理器设置](GUI.md) · [配置参考](CONFIG.md)

SteamLanBridge 为使用 Unity Mono、Photon PUN 2 和 BepInEx 5 的 Windows 游戏提供实验性房主直连。大厅、邀请、房间及成员身份由游戏原有服务管理。房主使用自己的游戏进程转发实时状态，玩家无需另行部署 Photon Server。

## PEAK

[PEAK](https://landfall.se/peak-faq) 使用 Photon 提供房间服务。在管理器中选择 `PEAK.exe`（Steam AppID `3527290`），按下方步骤配置。内置方案使用 BepInEx 5、桌面弹窗和 500 毫秒的诊断采样间隔。

## 识别游戏

选择实际运行游戏的 EXE。管理器先查兼容性清单，再检查同目录下的 `<游戏名>_Data\Managed`，核对 `PhotonUnityNetworking.dll`、`PhotonRealtime.dll` 和 `Photon3Unity3D.dll` 的程序集名称和 PUN 类型。清单外匹配的游戏也会在详情页显示绿色兼容图标。

支持 Win32 和 x64 的 Unity Mono 布局。IL2CPP、Photon Fusion、Quantum 和单独的 Realtime SDK 使用不同的运行时或同步接口。游戏即使携带 PUN 程序集，也可能采用自定义同步事件。自动识别只说明具备适配条件。

## 建立连接

1. 所有玩家使用相同版本的游戏和模组。安装 BepInEx 5，在管理器中选中游戏，安装或升级模组。
2. 在游戏列表中右键点击游戏，选择 **游戏设置**，勾选 **Photon PUN 2 房主直连**。每款游戏单独保存设置。清单外游戏在首次启用直连或 PUN 诊断时编译插件。
3. 房主将地址留空，选择 UDP 端口，例如 `30001`。好友填写能访问房主的 IPv4 地址或域名。全员填写相同端口。局域网可用房主的内网地址，跨网时使用可达的虚拟局域网地址或映射到房主的同号 UDP 端口。
4. 全员选择相同的配对事件编号，范围为 `1–199`。默认值为 `191`。如果游戏或其他模组已使用它，请改为未占用的编号。保存设置，重启游戏。由地址留空的玩家创建房间，其他人通过原大厅或邀请加入。
5. 查看 `BepInEx\LogOutput.log`。出现 `Photon PUN snapshots: host UDP` 表示全员已配对并收到心跳。切回 `Photon PUN snapshots: Photon` 时，同步继续由 Photon 处理。

## 数据路径

| 数据 | 路径 |
| --- | --- |
| 登录、大厅、邀请、房间、房主身份及成员变化 | 原游戏和 Photon 服务 |
| 配对 | 房主声明插件可用，客户端通过定向的可靠加密 Photon 事件（默认 191）发送本次房间的配对密钥 |
| 非可靠状态快照 | PUN 事件 201，默认通道、发给其他所有玩家、无缓存且未要求加密，序列化后最多 1151 字节 |
| RPC、可靠同步、定向或分组事件、其他消息 | 原 Photon 路径 |

每条 UDP 链路使用独立密钥、消息序号和 HMAC-SHA256 校验，快照内容以明文传输。房主向其他玩家转发时保留原发送者的房间编号。玩家每半秒交换一次心跳。成员未就绪、心跳超时约 3 秒或连接出错时，发送端继续使用 Photon。房主变更后按新房主和本地地址设置重新判断。

## 适配和诊断

管理器用 Windows .NET Framework 编译器和游戏目录中的 Photon、Unity、BepInEx 程序集编译内置插件，写入 `BepInEx\plugins\SteamLanBridge\SteamLanBridge.PhotonPun.dll`。游戏升级后若出现程序集兼容性错误，退出游戏并重新安装模组。

在 **高级启动模式** 中选择 BepInEx 5，点击 **启动诊断模式**，进入游戏复现问题。若同时勾选 **不使用兼容性解决方案**，仅记录通用诊断信息。插件通过 `StateChanged` 和 `EventReceived` 观察状态和事件，最多每 250 毫秒记录一次接收事件的调用栈。退出游戏后，在自动打开的目录中查看 `calls.log`。需要分享记录时，可[导出诊断日志](GUI.md#诊断和测试方案)。有关事件分组和接收者，参见 [Photon PUN 事件文档](https://doc.photonengine.com/pun/current/gameplay/rpcsandraiseevent)。
