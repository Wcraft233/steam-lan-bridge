# PEAK 房主直连

[项目首页](../README.md) · [管理器设置](GUI.md) · [配置参考](CONFIG.md)

[PEAK 官方问答](https://landfall.se/peak-faq)介绍了游戏使用的 Photon 服务。SteamLanBridge 0.24.0 为 Windows x64 版 PEAK 提供实验性适配。大厅、邀请、房间及成员身份由游戏原有服务管理。房主使用自己的游戏进程转发实时状态，玩家无需另行部署 Photon Server。

## 建立连接

1. 全员使用相同版本的 PEAK 和 BepInEx 5。管理器中选择 `PEAK.exe`（Steam AppID `3527290`），安装或升级模组。
2. 打开 **设置 → 游戏设置**，勾选 **PEAK 房主直连**。
3. 房主将地址留空，选择 UDP 端口，例如 `30001`。好友填写能访问房主的 IPv4 地址或域名。全员填写相同端口。局域网可用房主的内网地址，跨网时使用可达的虚拟局域网地址或映射到房主的同号 UDP 端口。
4. 保存设置，重启游戏。由地址留空的玩家创建房间，其他人通过原大厅或邀请加入。
5. 查看 `BepInEx\LogOutput.log`。出现 `PEAK snapshots: host UDP` 表示全员已配对并收到心跳。切回 `PEAK snapshots: Photon` 时，同步继续由 Photon 处理。

## 数据路径

| 数据 | 路径 |
| --- | --- |
| 登录、大厅、邀请、房间、房主身份及成员变化 | 原游戏和 Photon 服务 |
| 配对 | 房主声明插件可用，客户端通过定向的可靠加密 Photon 事件 191 发送本次房间的配对密钥 |
| 非可靠状态快照 | PUN 事件 201，默认通道、发给其他所有玩家、无缓存且未要求加密，序列化后最多 1151 字节 |
| RPC、可靠同步、定向或分组事件、其他消息 | 原 Photon 路径 |

每条 UDP 链路使用独立密钥、消息序号和 HMAC-SHA256 校验，快照内容以明文传输。房主向其他玩家转发时保留原发送者的房间编号。玩家每半秒交换一次心跳。成员未就绪、心跳超时约 3 秒或连接出错时，发送端继续使用 Photon。房主变更后按新房主和本地地址设置重新判断。

## 适配和诊断

安装时管理器用 Windows .NET Framework 编译器和游戏目录中的 Photon、Unity、BepInEx 程序集编译内置插件，写入 `BepInEx\plugins\SteamLanBridge\SteamLanBridge.Peak.dll`。游戏升级后若出现程序集兼容性错误，退出游戏并重新安装模组。

排查时在详情页点击 **高级启动模式**，选择 BepInEx 5 并勾选 **诊断模式**，启动游戏后复现问题。若同时勾选 **本次启动不使用兼容性解决方案**，仅记录通用诊断信息。插件通过 `StateChanged` 和 `EventReceived` 观察状态和事件，最多每 250 毫秒记录一次接收事件的调用栈。点击 **导出诊断日志** 获取方法名、事件编号和网络活动摘要。有关事件分组和接收者，参见 [Photon PUN 事件文档](https://doc.photonengine.com/pun/current/gameplay/rpcsandraiseevent)。

当前验证覆盖本机游戏程序集编译、Photon 快照编解码、事件分派及三人回环转发。真实多人对局的同步覆盖率和延迟仍待验证。
