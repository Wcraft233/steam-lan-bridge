using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
#if !TRANSPORT_TEST
using BepInEx;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
#endif

namespace SteamLanBridge.PunBridge
{
    // Each link belongs to one actor in one Photon room. Only the host relays snapshots.
    internal sealed class SnapshotRoom : IDisposable
    {
        private const int Header = 17, Tag = 32, MaxSize = 1200;
        private const byte Hello = 1, Waiting = 2, Ready = 3, Snapshot = 4, Probe = 5, Echo = 6;
        internal sealed class Link
        {
            internal void Observe(int seq, double now)
            {
                if (Received > 0 && seq - Received > 1) LossUntil = now + 3;
                Received = seq;
            }

            internal void ObserveEcho(int id, double now)
            {
                if (id != ProbeId || id <= 0) return;
                bool slow = now - LastProbe >= 0.15;
                if (slow && PreviousSlow) SlowUntil = now + 2.5;
                PreviousSlow = slow;
                ProbeId = 0;
            }

            internal byte[] Key;
            internal IPEndPoint Endpoint;
            internal double Seen = -100;
            internal int Sent, Received, ProbeId;
            internal double LastProbe = -2, LossUntil, SlowUntil;
            internal bool PreviousSlow;
        }
        private readonly Dictionary<int, Link> links = new Dictionary<int, Link>();
        private readonly UdpClient socket;
        private readonly int local, master;
        private bool Host { get { return local == master; } }
        private bool acknowledged;
        private int[] roster = new int[0];
        private double nextBeat;
        internal int Port { get { return ((IPEndPoint)socket.Client.LocalEndPoint).Port; } }

        internal SnapshotRoom(int actor, int host, int port)
        {
            local = actor;
            master = host;
            socket = new UdpClient(Host ? port : 0);
            socket.Client.Blocking = false;
        }

        internal void Pair(int actor, byte[] key, IPEndPoint endpoint)
        {
            if (key == null || key.Length != 32 || actor == local || (!Host && actor != master)) return;
            Link existing;
            if (links.TryGetValue(actor, out existing) && existing.Key.SequenceEqual(key)) return;
            links[actor] = new Link { Key = (byte[])key.Clone(), Endpoint = endpoint };
            acknowledged = false;
            nextBeat = 0;
        }

        internal bool Active(int[] actors, double now)
        {
            if (actors.Length < 2 || !actors.Contains(local) || !actors.Contains(master)) return false;
            if (!Host) return acknowledged && Live(master, now) && actors.Length == roster.Length &&
                actors.All(id => roster.Contains(id));
            foreach (int id in actors) if (id != local && !Live(id, now)) return false;
            return true;
        }

        private bool Live(int actor, double now)
        {
            Link link;
            return links.TryGetValue(actor, out link) && now - link.Seen < 3;
        }

        private bool Send(int to, byte kind, int source, byte[] data)
        {
            Link link = links[to];
            if (link.Endpoint == null || link.Sent == int.MaxValue) return false;
            byte[] frame = new byte[Header + data.Length + Tag];
            frame[0] = 83; frame[1] = 76; frame[2] = 80; frame[3] = 1;
            frame[4] = kind;
            BitConverter.GetBytes(local).CopyTo(frame, 5);
            BitConverter.GetBytes(source).CopyTo(frame, 9);
            BitConverter.GetBytes(++link.Sent).CopyTo(frame, 13);
            data.CopyTo(frame, Header);
            using (var mac = new HMACSHA256(link.Key))
                mac.ComputeHash(frame, 0, frame.Length - Tag).CopyTo(frame, frame.Length - Tag);
            return socket.Send(frame, frame.Length, link.Endpoint) == frame.Length;
        }

        internal int Warnings(double now)
        {
            int result = 0;
            foreach (var link in links.Values) {
                if (now < link.LossUntil) result |= 1;
                if (now < link.SlowUntil) result |= 2;
            }
            return result;
        }

        internal bool Publish(int[] actors, double now, byte[] data)
        {
            if (data.Length == 0 || data.Length > MaxSize - Header - Tag || !Active(actors, now)) return false;
            if (!Host) return Send(master, Snapshot, local, data);
            foreach (int id in actors) if (id != local && !Send(id, Snapshot, local, data)) return false;
            return true;
        }

        internal void Poll(int[] actors, double now, Action<int, byte[]> deliver)
        {
            if (!Host && (actors.Length != roster.Length || actors.Any(id => !roster.Contains(id)))) {
                roster = (int[])actors.Clone();
                acknowledged = false;
            }
            foreach (int id in links.Keys.Where(id => !actors.Contains(id)).ToArray()) links.Remove(id);
            for (int i = 0; i < 96 && socket.Client.Poll(0, SelectMode.SelectRead); i++)
            {
                IPEndPoint sender = null;
                byte[] frame = socket.Receive(ref sender);
                if (frame.Length < Header + Tag || frame.Length > MaxSize ||
                    frame[0] != 83 || frame[1] != 76 || frame[2] != 80 || frame[3] != 1) continue;
                int peer = BitConverter.ToInt32(frame, 5);
                int origin = BitConverter.ToInt32(frame, 9);
                int seq = BitConverter.ToInt32(frame, 13);
                byte kind = frame[4];
                Link link;
                if (!links.TryGetValue(peer, out link) || seq <= link.Received ||
                    (Host && origin != peer) || origin == local || !actors.Contains(origin) ||
                    (link.Endpoint != null && !sender.Equals(link.Endpoint) && !(Host && kind == Hello))) continue;
                int size = frame.Length - Tag;
                byte[] tag;
                using (var mac = new HMACSHA256(link.Key)) tag = mac.ComputeHash(frame, 0, size);
                int difference = 0;
                for (int j = 0; j < Tag; j++) difference |= tag[j] ^ frame[size + j];
                if (difference != 0) continue;
                // Only authenticated frames participate. Late frames are already discarded by this transport.
                link.Observe(seq, now);
                if ((kind == Probe || kind == Echo) && size == Header + 4 && origin == peer && Live(peer, now)) {
                    int id = BitConverter.ToInt32(frame, Header);
                    if (kind == Probe) Send(peer, Echo, local, BitConverter.GetBytes(id));
                    else link.ObserveEcho(id, now);
                    continue;
                }
                if (size == Header)
                {
                    if (Host && kind == Hello) link.Endpoint = sender;
                    else if (!Host && (kind == Waiting || kind == Ready)) acknowledged = kind == Ready;
                    else continue;
                    link.Seen = now;
                }
                else if (kind == Snapshot && link.Endpoint != null && Live(peer, now))
                {
                    var data = new byte[size - Header];
                    Buffer.BlockCopy(frame, Header, data, 0, data.Length);
                    if (Host)
                        foreach (int id in actors)
                            if (id != local && id != peer && Live(id, now)) Send(id, Snapshot, peer, data);
                    deliver(origin, data);
                }
            }
            if (now < nextBeat) return;
            nextBeat = now + 0.5;
            bool ready = Active(actors, now);
            foreach (var pair in links) {
                Link link = pair.Value;
                if (link.Endpoint == null) continue;
                Send(pair.Key, Host ? (ready ? Ready : Waiting) : Hello, local, new byte[0]);
                if (ready && now - link.LastProbe >= 1) {
                    link.LastProbe = now;
                    link.ProbeId = link.Sent;
                    Send(pair.Key, Probe, local, BitConverter.GetBytes(link.ProbeId));
                }
            }
        }

        public void Dispose() { socket.Close(); links.Clear(); }
    }

#if !TRANSPORT_TEST
    [BepInPlugin("com.wcraft.steamlanbridge.photonpun", "SteamLanBridge Photon PUN", BepInEx5.Plugin.PluginVersion)]
    [BepInDependency(BepInEx5.Plugin.PluginGuid)]
    public sealed class PhotonPlugin : BaseUnityPlugin
    {
        private const byte SerializeEvent = 201;
        private byte pairEvent = 191;
        private const string Flag = "slb.pun.1";
        private static PhotonPlugin instance;
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private LoadBalancingClient client;
        private Room room;
        private int local, master, port;
        private string address;
        private System.Threading.Tasks.Task<IPAddress[]> lookup;
        private byte[] key;
        private double nextOffer, nextTrace, nextReport;
        private SnapshotRoom transport;
        private bool diagnostic, active, disabled;
        private Harmony harmony;
        private readonly Protocol18 codec = new Protocol18();

        private void Awake()
        {
            if (BepInEx5.Plugin.IsOn("compatibility", "skip")) { enabled = false; return; }
            diagnostic = BepInEx5.Plugin.IsOn("diagnostics", "enabled");
            if (diagnostic) return; // Observers are registered by Update without installing a send handler.
            if (!BepInEx5.Plugin.IsOn("photon", "direct")) { enabled = false; return; }
            address = BepInEx5.Plugin.Setting("photon", "address");
            string eventCode = BepInEx5.Plugin.Setting("photon", "pair_event");
            if (eventCode.Length != 0 && (!byte.TryParse(eventCode, out pairEvent) || pairEvent == 0 || pairEvent >= 200))
            { enabled = false; return; }
            if (!int.TryParse(BepInEx5.Plugin.Setting("photon", "port"), out port) || port < 1 || port > 65535)
            { enabled = false; return; }
            harmony = new Harmony("com.wcraft.steamlanbridge.photonpun");
            harmony.Patch(AccessTools.Method(typeof(LoadBalancingClient), "OpRaiseEvent",
                new Type[] { typeof(byte), typeof(object), typeof(RaiseEventOptions), typeof(SendOptions) }),
                prefix: new HarmonyMethod(typeof(PhotonPlugin), "RouteSnapshot"));
            instance = this;
        }

        private void OnDestroy()
        {
            instance = null;
            if (harmony != null) harmony.UnpatchSelf();
            Subscribe(null);
            ResetRoom();
        }

        private void Subscribe(LoadBalancingClient next)
        {
            if (client == next) return;
            if (client != null) { client.EventReceived -= Received; client.StateChanged -= State; }
            client = next;
            if (next != null) { client.EventReceived += Received; client.StateChanged += State; }
        }

        private void State(ClientState before, ClientState after)
        {
            if (diagnostic) Trace("StateChanged." + after);
            else if (after != ClientState.Joined) ResetRoom();
        }

        private static void Trace(string name)
        {
            var frames = new System.Diagnostics.StackTrace(1, false).GetFrames();
            if (frames == null) return;
            var names = frames.Select(f => f.GetMethod()).Where(m => m != null && m.DeclaringType != null)
                .Select(m => m.DeclaringType.FullName + "." + m.Name)
                .Where(n => n.StartsWith("Photon.") || n.StartsWith("ExitGames.")).Take(14).Reverse();
            BepInEx5.Plugin.Trace("PUN > " + string.Join(" > ", names.Concat(new[] { name }).ToArray()));
        }

        private void Received(EventData ev)
        {
            double now = clock.Elapsed.TotalSeconds;
            if (diagnostic) {
                if (now >= nextTrace) { nextTrace = now + 0.25; Trace("EventReceived." + ev.Code); }
                return;
            }
            if (ev.Code != pairEvent || !Current() || master != local ||
                !room.Players.ContainsKey(ev.Sender) || ev.Sender == local) return;
            var offer = ev.CustomData as object[];
            if (offer != null && offer.Length == 2 && Flag.Equals(offer[0]))
                transport.Pair(ev.Sender, offer[1] as byte[], null);
        }

        private bool Current()
        {
            return transport != null && client == PhotonNetwork.NetworkingClient && PhotonNetwork.InRoom &&
                PhotonNetwork.CurrentRoom == room && PhotonNetwork.MasterClient != null &&
                PhotonNetwork.MasterClient.ActorNumber == master && PhotonNetwork.LocalPlayer.ActorNumber == local;
        }

        private void ResetRoom()
        {
            if (transport != null) transport.Dispose();
            lookup = null;
            room = null; transport = null; active = false; key = null; nextOffer = 0; disabled = false;
        }

        private void Enter(Room next, int host)
        {
            ResetRoom();
            room = next;
            if (room == null) return;
            master = host;
            local = PhotonNetwork.LocalPlayer.ActorNumber;
            if (master == local) {
                if (address.Length != 0) return;
                transport = new SnapshotRoom(local, master, port);
                PhotonNetwork.LocalPlayer.SetCustomProperties(new ExitGames.Client.Photon.Hashtable { { Flag, pairEvent } });
            } else {
                if (address.Length == 0) return;
                lookup = Dns.GetHostAddressesAsync(address);
            }
        }

        private void Fallback(Exception error)
        {
            lookup = null;
            disabled = true;
            if (transport != null) transport.Dispose();
            transport = null;
            Logger.LogWarning("Using Photon for this room: " + error.GetType().Name);
        }

        private void Update()
        {
            Subscribe(PhotonNetwork.NetworkingClient);
            if (diagnostic || client == null) return;
            try {
                Room next = PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode ? PhotonNetwork.CurrentRoom : null;
                int host = next == null || PhotonNetwork.MasterClient == null ? 0 : PhotonNetwork.MasterClient.ActorNumber;
                if (next != room || (next != null && host != master)) Enter(host == 0 ? null : next, host);
                if (lookup != null && lookup.IsCompleted) {
                    IPAddress ip = lookup.GetAwaiter().GetResult().First(a => a.AddressFamily == AddressFamily.InterNetwork);
                    lookup = null;
                    transport = new SnapshotRoom(local, master, port);
                    key = new byte[32];
                    using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(key);
                    transport.Pair(master, key, new IPEndPoint(ip, port));
                }
                if (disabled || !Current()) return;
                double now = clock.Elapsed.TotalSeconds;
                int[] actors = room.Players.Keys.ToArray();
                if (local != master && !pairEvent.Equals(PhotonNetwork.MasterClient.CustomProperties[Flag])) {
                    active = false;
                    return;
                }
                if (local != master && !active && now >= nextOffer) {
                    nextOffer = now + 4;
                    PhotonNetwork.RaiseEvent(pairEvent, new object[] { Flag, key },
                        new RaiseEventOptions { TargetActors = new[] { master } },
                        new SendOptions { Reliability = true, Encrypt = true });
                }
                if (!PhotonNetwork.IsMessageQueueRunning) return;
                transport.Poll(actors, now, Deliver);
                if (!Current()) return;
                bool ready = transport.Active(actors, now);
                if (now >= nextReport) {
                    nextReport = now + 0.5;
                    BepInEx5.Plugin.ReportNetwork(ready ? transport.Warnings(now) : 0);
                }
                if (active != ready) {
                    active = ready;
                    Logger.LogInfo(ready ? "Photon PUN snapshots: host UDP" : "Photon PUN snapshots: Photon");
                }
            }
            catch (Exception ex) { Fallback(ex); }
        }

        // PUN 201 is the unreliable, uncached serialization stream. RPCs and reliable deltas stay on PUN.
        private static bool RouteSnapshot(LoadBalancingClient __instance, byte __0, object __1,
            RaiseEventOptions __2, SendOptions __3, ref bool __result)
        {
            var plugin = instance;
            if (__0 != SerializeEvent || plugin == null || plugin.client != __instance || !plugin.active ||
                __3.Reliability || __3.Encrypt || __3.Channel != 0 || __2 == null ||
                __2.Receivers != ReceiverGroup.Others || __2.InterestGroup != 0 || __2.TargetActors != null ||
                (__2.Flags != null && __2.Flags.WebhookFlags != 0) ||
                __2.CachingOption != EventCaching.DoNotCache || !PhotonNetwork.IsMessageQueueRunning || !plugin.Current()) return true;
            try {
                if (!(__1 is object[]) && !(__1 is ExitGames.Client.Photon.Hashtable)) return true;
                if (!plugin.transport.Publish(plugin.room.Players.Keys.ToArray(), plugin.clock.Elapsed.TotalSeconds,
                    plugin.codec.Serialize(__1))) return true;
                __result = true;
                return false;
            }
            catch (Exception ex) { plugin.Fallback(ex); return true; }
        }

        private void Deliver(int actor, byte[] bytes)
        {
            if (!Current() || !room.Players.ContainsKey(actor)) return;
            object payload = codec.Deserialize(bytes);
            if (!(payload is object[]) && !(payload is ExitGames.Client.Photon.Hashtable)) return;
            var ev = new EventData { Code = SerializeEvent };
            ev.Parameters[ParameterCode.ActorNr] = actor;
            ev.Parameters[ParameterCode.Data] = payload;
            client.OnEvent(ev);
        }
    }
#endif
}
