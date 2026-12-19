# 可选：外部直连端口映射（FRP 示例）

FRP 不包含在 `SteamLanBridge.dll` 或 `slb_launch.exe` 里，也不是程序的依赖。
程序只识别 **直连 IP/域名 + 端口**：

- 主机模组在 `listen_host:listen_port` 上显示直连地址；
- 加入端在 `target_host / target_port` 里填这个直连地址。

如果主机没有能被朋友直接访问的公网 IP，可以在程序之外使用 FRP 等 TCP/UDP
端口映射，把主机的直连监听端口发布出去，然后把映射后的公网域名和端口当作
“直连 IP 和端口”填入加入端模组。

这里的 `frpc-host.toml` 和 `frpc-host.ini` 是主机侧 FRP 客户端示例：

- `localPort` 对应主机 `slb_config.ini` 的 `[tcp]/[udp] listen_port`；
- `remotePort` 对应加入端 `slb_config.ini` 的 `[tcp]/[udp] target_port`；
- FRP 服务端的域名/IP 对应加入端的 `target_host`；
- 加入端不需要运行 FRP 客户端。

请先看 [FRP 官方文档](https://gofrp.org/) 配置并启动服务端 `frps`，并在公网服务器
防火墙放行 `7000`、`remotePort` 对应的 TCP/UDP 端口。默认示例中的 token、
域名和端口只是占位符。
