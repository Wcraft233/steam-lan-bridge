# Architecture

## Scope of v0.1.1

SteamLanBridge is a generic **direct-IP transport bridge**. At its core it
provides the host → mod → direct IP/port → mod → join pipeline and
protocol/port reporting. FRP or any other port-mapping service is an optional
external deployment detail and is not part of the program.

This release does not implement SteamNetworkingSockets, Steam lobbies, EOS,
Photon or any other game backend. If a game has no way to address an IP/port
at all, a compatible SNS adapter (or a per-game redirect mod) is still
required; that adapter is a roadmap item, not part of this release.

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
  file. Friends can use that direct address on the same LAN. Making the
  listener reachable across the internet is the job of optional external
  tooling (public IP, port mapping, VPN); no such tooling is embedded here.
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

The worker is intentionally per-connection and blocking; a game LAN/co-op
session usually has a handful of connections, and this keeps error behaviour
easy to inspect. Inactive sockets do not block shutdown for more than the
configured send/connect timeout.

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

This mapping is what lets a host-side UDP relay serve multiple joiners without
merging their data into a single target socket.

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
independent target settings. No FRP-specific keys exist.

## Optional external port mapping

If the host cannot be reached directly, an external service may forward the
host's `listen_port` to a public `remotePort`. A joiner then treats that
public domain/IP and port as its direct `target_host`/`target_port`. The
examples under `examples/optional-frp/` are documentation for such an external
setup only; none of it is linked, invoked, bundled as a binary or configured
by the bridge.

## What a Steam SNS adapter would add

Pure Steam-P2P games call `ConnectP2P(SteamID)` and send messages through
`ISteamNetworkingSockets`; they never ask Windows to connect to a peer IP.
The planned adapter would need to:

- preserve real Steam login, ownership, lobbies and identity;
- intercept P2P listen/connect/send/receive calls (and synthesize the
  connection status callbacks the game expects);
- serialize P2P messages over the same configurable TCP/UDP bridge;
- handle game-specific initialization and anti-cheat compatibility.

That is a separate, much larger layer than the transport bridge here and
should be tested game-by-game. It is intentionally not claimed as done in
v0.1.1.

## Trust boundary

The bridge does not bypass purchase checks or unlock entitlements. It does
inject a DLL into the game, so it is visible to anti-cheat and may be blocked
by protected titles. The data path is not encrypted by the bridge itself;
users must secure any public/external tunnel themselves (TLS/token, VPN, etc.).
