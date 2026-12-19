# Architecture

## Scope of v0.2.0

SteamLanBridge is a **direct-IP transport bridge**. The host exposes a local
game port, and the join side connects through a configured IP/domain and port.
The bridge also reports protocol and port activity.

The program works with IP/port endpoints. When the host is behind NAT, an
operator can place an external port-mapping service, such as FRP, in front of
the host listener.

The game needs a way to connect to an IP/port or a local listener. Games whose
only entry point is Steam's `ConnectP2P(SteamID)` API need a
SteamNetworkingSockets adapter; this is planned for a later version.

## Process model

`slb_launch.exe` creates the game suspended, loads `SteamLanBridge.dll` into it
through the standard `LoadLibraryW` remote-thread technique, then resumes the
game's main thread. The DLL spawns a bootstrap thread in `DllMain` because
configuration, Winsock and thread creation must not block the loader lock.

The bootstrap thread:

1. Resolves the config from `SLB_CONFIG` or `<dll-dir>\slb_config.ini`.
2. Parses and validates the INI.
3. Initializes the logger.
4. Starts the enabled TCP/UDP listeners and the status/detection thread.
5. Keeps the runtime alive for the rest of the game process lifetime.

Alternatively, a compatible mod loader can load `SteamLanBridge.dll` directly
and set `SLB_CONFIG` as an environment variable.

## Direct-address model

The bridge is symmetric; `role=host` and `role=join` change how the local
direct address is presented and which defaults are used.

- **Host**: a game-facing target, normally `127.0.0.1:<game-port>`, is exposed
  on `listen_host:listen_port`. When the listener uses `0.0.0.0`, the runtime
  resolves the machine's preferred local IPv4 and writes
  `direct.tcp=<lan-ip>:<listen-port>` (and likewise for UDP) in the status
  file. Friends can use that direct address on the same LAN. For connections
  across the internet, the operator provides a public IP, port mapping or VPN
  that reaches the host listener.
- **Join**: `target_host:target_port` is the peer's direct address (IP or
  domain). The join listener exposes the service on `127.0.0.1:listen_port`
  for the local game and dials the resolved `direct.tcp`/`direct.udp` address.

`DetectLocalIPv4` is only used for host display. It picks a non-loopback IPv4
from the local hostname resolution, preferring RFC 1918 addresses. On
multi-homed machines the displayed address may be one of several valid LAN
addresses; the real tunnel/route is whatever the operator configures.

## TCP relay

`TcpBridge` owns one listening socket and one accept thread. Every accepted
client is handed to a worker thread that:

1. Resolves the target (IPv4 / A record) and connects with a timeout.
2. Uses `select` with a 200 ms wake-up to watch both sockets.
3. Copies bytes in both directions, counting them for status.
4. Closes both sockets when either direction ends or shutdown is requested.

Each connection has a blocking worker; a game LAN/co-op session usually has a
handful of connections, and this keeps error behaviour easy to inspect.
Shutdown waits at most the configured send/connect timeout.

## UDP relay

`UdpBridge` runs a single `select` loop over the listening socket and a set of
upstream sockets. A datagram from a previously unseen `IP:port` creates a
session:

```text
local/game peer ──► bridge listener ──► connected UDP socket ──► target
local/game peer ◄── bridge listener ◄── connected UDP socket ◄── target
```

Sessions are keyed by the upstream socket and store the peer endpoint and last
activity. Replies are sent back to the peer through the listener socket.
Sessions idle longer than `idle_timeout_sec` are closed. The number of
sessions is capped by the configured limit and Windows `FD_SETSIZE`.

This mapping lets a host-side UDP relay serve multiple joiners while keeping
their data in separate target sockets.

## Detection and status

`SocketDetector` inspects the current process's IPv4 TCP/UDP tables through
IP Helper (`GetExtendedTcpTable`, `GetExtendedUdpTable`). It collects:

- TCP listening local ports;
- the count of non-listening TCP connections;
- bound UDP local ports.

Only ports in `[min_port, max_port]`, excluding `exclude_ports` and the
bridge's own listening ports, are reported. Values are heuristics: incidental
game sockets may appear. Real forwarded bytes (`tcp.bytes_forwarded`,
`udp.bytes_forwarded`) and `forwarded.active_protocols` are the definitive
confirmation that traffic is going through the bridge.

The status thread writes the text snapshot every `interval_ms` to
`status_file`, including the `direct.tcp` / `direct.udp` display lines. The
logger writes to `log_file` with timestamps and levels; it also mirrors to the
debugger via `OutputDebugStringW`.

## Configuration

The INI is parsed into `BridgeConfig` and validated before any listener is
started. Host defaults `listen_host` to `0.0.0.0` and `target_host` to
`127.0.0.1`; join defaults `listen_host` to `127.0.0.1` and requires
`target_host`. TCP and UDP each have an enabled switch, independent ports and
independent target settings.

## Optional external port mapping

If the host cannot be reached directly, an external service may forward the
host's `listen_port` to a public `remotePort`. A joiner then treats that
public domain/IP and port as its direct `target_host`/`target_port`. The
examples under `examples/optional-frp/` show how a public `remotePort` maps to
the host `listen_port`, and how the join side uses the public address as its
direct target.

## What a Steam SNS adapter would add

Pure Steam-P2P games call `ConnectP2P(SteamID)` and send messages through
`ISteamNetworkingSockets`; they never ask Windows to connect to a peer IP.
The planned adapter would need to:

- preserve real Steam login, ownership, lobbies and identity;
- intercept P2P listen/connect/send/receive calls (and synthesize the
  connection status callbacks the game expects);
- serialize P2P messages over the same configurable TCP/UDP bridge;
- handle game-specific initialization and anti-cheat compatibility.

This adapter is a separate layer and needs game-by-game testing. v0.2.0 covers
the direct-IP transport bridge and adds a Windows desktop manager for Steam
library scanning, game bitness and engine display, and per-game install/uninstall.

## Trust boundary

The bridge uses the real Steam client and does not bypass purchase checks or
unlock entitlements. It injects a DLL into the game, so anti-cheat systems can
detect or block it; check the game EULA and anti-cheat policy before use, and
limit use to games you own and private sessions. The bridge forwards data
as-is; secure public links with TLS/token, a VPN or another trusted tunnel.
