# 外部端口映射：FRP 示例

主机位于内网时，可在程序外用 FRP 把主机的直连端口发布到公网。映射完成后，
加入端把公网服务器的域名/IP 填进 `target_host`，把映射的 `remotePort` 填进
`target_port`。

这里的 `frpc-host.toml` 和 `frpc-host.ini` 是主机侧 FRP 客户端示例，二选一：

- `localPort` 对应主机 `slb_config.ini` 的 `[tcp]` 或 `[udp]` `listen_port`；
- `remotePort` 对应加入端 `slb_config.ini` 的 `[tcp]/[udp] target_port`；
- FRP 服务端的域名/IP 对应加入端的 `target_host`；
- FRP 客户端运行在主机上。

请先看 [FRP 官方文档](https://gofrp.org/) 配置并启动服务端 `frps`，并在公网服务器
防火墙放行 `7000`、`remotePort` 对应的 TCP/UDP 端口。把示例中的 token、域名和
端口替换成实际值。
