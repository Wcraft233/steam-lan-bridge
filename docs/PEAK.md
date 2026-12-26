# PEAK 房主直连

[项目首页](../README.md) · [Photon PUN 2 使用指南](PHOTON.md) · [管理器设置](GUI.md)

[PEAK 官方问答](https://landfall.se/peak-faq)介绍了游戏使用的 Photon 服务。PEAK 通过通用 PUN 2 插件实现实验性房主直连，保留原大厅和房间。

1. 安装 BepInEx 5，在管理器中选中 `PEAK.exe`（Steam AppID `3527290`），安装或升级模组。使用 v0.24.0 安装失败的玩家可用 v0.24.1 或更高版本重新安装。
2. 在游戏列表中右键点击游戏，选择 **游戏设置**，勾选 **Photon PUN 2 房主直连**。房主留空地址，好友填写房主 IPv4 地址或域名。
3. 所有玩家确认 UDP 端口和配对事件编号一致。默认值分别为 `30001` 和 `191`。保存后重启游戏，使用原大厅或邀请加入房间。
4. 在 `BepInEx\LogOutput.log` 中查看 `Photon PUN snapshots: host UDP`。出现该记录表示全员已配对。RPC、可靠消息和不符合条件的同步仍由 Photon 处理。

PEAK 的内置兼容方案使用桌面弹窗，网络诊断采样间隔为 500 毫秒。可在 **高级启动模式** 中启用单次诊断并导出调用栈。详细的数据路径及兼容范围见[通用指南](PHOTON.md)。
