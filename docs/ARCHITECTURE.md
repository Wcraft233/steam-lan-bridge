# Architecture

## Scope of v0.22.5

SteamLanBridge is a **direct-IP transport bridge**. The host exposes a local
game port, and the join side connects through a configured IP/domain and port.
The bridge also reports protocol and port activity.

The program works with IP/port endpoints. When the host is behind NAT, an
operator can place an external port-mapping service, such as FRP, in front of
the host listener.

The game can also be a Steam-P2P title whose only entry point is Steam's
`ConnectP2P(SteamID)` API. Enabling `[steam] enabled=true` adds an experimental
x64 adapter that keeps the real Steam login/lobby and routes SNS P2P traffic
through the TCP bridge (see `SNS_ADAPTER.md`).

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
3. Copies bytes in both directions and counts each successful send for status.
4. Forwards a clean EOF with `shutdown(SD_SEND)` and continues relaying the
   opposite direction. Both sockets close when both directions end, a relay
   error occurs, or shutdown is requested.

The accept thread joins completed workers during normal operation. Shutdown
joins the remaining workers. DNS resolution is synchronous and can outlast
the TCP connect timeout.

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
Empty datagrams are forwarded in both directions and count as one datagram
with zero payload bytes. The loop checks for idle sessions periodically and
closes sessions idle for at least `idle_timeout_sec`. The number of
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
`status_file`, including the `direct.tcp` / `direct.udp` display lines.
It writes a sibling temporary file and replaces the snapshot after the write
completes. The GUI opens snapshots with delete sharing so replacement can
proceed while it reads the previous snapshot. The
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

## Steam SNS adapter

`SteamSnsAdapter` is an optional layer owned by the bridge runtime. When
enabled, the host binds an ephemeral loopback tunnel server and the TCP bridge
targets it automatically. The join adapter dials the local join listener when
the game calls `ConnectP2P`. After the real interface appears, the adapter
patches selected `ISteamNetworkingSockets` vtable slots, queues synthetic
connection-status callbacks captured from `SteamAPI_RegisterCallback`, and
serializes SNS messages over a small TCP frame protocol. Poll groups,
user-data, connection info, sending/receiving and status queries are handled.
The same adapter patches legacy `ISteamNetworking` v006 packet methods, queues
`P2PSessionRequest_t` callbacks on the host, and carries legacy packets in a
channel-tagged frame. A join using the address prompt can run without a local
TCP bridge. The host recognizer falls back to the original TCP target for
ordinary non-tunnel connections.
The adapter also hooks the EOS P2P C exports (`EOS_P2P_SendPacket`, receive,
accept, close, connection request/established notifications and
`EOS_Platform_Tick`) once `EOSSDK-Win64-Shipping.dll` is loaded. EOS
ProductUserId strings and SocketId/channel metadata travel with the tunnel;
the host supplies synthetic connection request and established callbacks so
the game can accept the peer through its normal EOS code.
The design covers the host-server / join-client topology on x64 only. See
`SNS_ADAPTER.md` for the limitations and validation status.

## GUI

The .NET 8 WinForms manager scans Steam libraries and manifests, lets the
user add arbitrary executables, reads PE machine fields, runs basic engine
probes, installs per-game payloads, edits the bridge settings, launches the
game and uninstalls only its managed directory. It samples `slb_status.txt`
every 700 ms and shows a non-activating temporary toast when a managed game
first has an active tunnel connection. BepInEx 5 and UE4SS packages provide
alternative native loading paths; see `INTEGRATIONS.md`.

## Trust boundary

The bridge uses the real Steam client and does not bypass purchase checks or
unlock entitlements. It injects a DLL into the game, so anti-cheat systems can
detect or block it; check the game EULA and anti-cheat policy before use, and
limit use to games you own and private sessions. The bridge forwards data
as-is; secure public links with TLS/token, a VPN or another trusted tunnel.
