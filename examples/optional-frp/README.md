# 用 FRP 映射房主的隧道端口

房主在游戏所在电脑上运行 FRP 客户端，将 Steam／EOS 隧道的 TCP 端口映射到 FRP 服务器。

1. 按 [FRP 文档](https://gofrp.org/) 配置服务端 `frps`。
2. 在 [TOML 配置](frpc-host.toml) 或 [INI 配置](frpc-host.ini) 中填写服务器地址、服务端口和令牌。
3. 将 `localPort` 设为房主的 `tcp.listen_port`，将 `remotePort` 设为服务器分配的外部端口。
4. 运行 `frpc.exe -c frpc-host.toml`。使用 INI 时将文件名改为 `frpc-host.ini`。
5. 加入端在游戏联机弹窗中分别填写服务器域名和外部端口。

例如，房主的 `tunnel.listen` 为 `0.0.0.0:30001`，服务器使用 `play.example.com:41001`，则 `localPort` 填 `30001`，`remotePort` 填 `41001`。加入端填写 `play.example.com` 和 `41001`。
