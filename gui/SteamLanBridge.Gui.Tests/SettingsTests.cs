#nullable enable
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SteamLanBridge.PunBridge;

namespace SteamLanBridge.Gui.Tests;

internal static partial class Program
{
    private static void TestSnapshots()
    {
        int[] actors = [1, 2, 3];
        using var host = new SnapshotRoom(1, 1, 0);
        using var a = new SnapshotRoom(2, 1, 0);
        using var b = new SnapshotRoom(3, 1, 0);
        var endpoint = new IPEndPoint(IPAddress.Loopback, host.Port);
        byte[] one = RandomNumberGenerator.GetBytes(32), two = RandomNumberGenerator.GetBytes(32);
        host.Pair(2, one, null);
        host.Pair(3, two, null);
        a.Pair(1, one, endpoint);
        b.Pair(1, one, endpoint);
        var log = new List<string>();
        void Poll(double now) {
            a.Poll(actors, now, (source, d) => log.Add($"2:{source}:{d[0]}"));
            b.Poll(actors, now, (source, d) => log.Add($"3:{source}:{d[0]}"));
            host.Poll(actors, now, (source, d) => log.Add($"1:{source}:{d[0]}"));
            Thread.Sleep(5);
        }
        for (int i = 0; i < 5; i++) Poll(i * .5);
        Check(!host.Active(actors, 2) && !a.Publish(actors, 2, [8]), "unpaired member must keep Photon");
        b.Pair(1, two, endpoint);
        for (int i = 5; i < 14; i++) Poll(i * .5);
        Check(host.Active(actors, 7) && a.Active(actors, 7) && b.Active(actors, 7), "all peers ready");
        Check(!host.Publish(actors, 7, new byte[1200]), "oversized snapshot");
        Check(host.Publish(actors, 7, [9]) && a.Publish(actors, 7, [7]), "direct send");
        for (int i = 0; i < 8; i++) Poll(7.1 + i * .05);
        Check(log.Order().SequenceEqual(new[] { "1:2:7", "2:1:9", "3:1:9", "3:2:7" }), "fan-out and sender identity");
        Check(!a.Active([1,2,3,4], 7.5) && !host.Active([1,2,3,4], 7.5) && !a.Publish(actors, 11, [7]) && !host.Active(actors, 11), "fallback");
    }

    private static void TestDiagnostics()
    {
        string root = NewTempDirectory();
        try {
            var game = new GameEntry { Id = "steam:3527290", SteamAppId = "3527290", ExecutablePath = "PEAK.exe",
                Bitness = GameBitness.X64, InstallDir = Path.Combine(root, "installed"), PhotonDirect = true,
                PhotonAddress = "192.168.10.20", PhotonPort = 38000, EngineName = "Unity", LoaderName = "BepInEx 5" };
            Directory.CreateDirectory(game.InstallDir);
            ModInstaller.PrepareRuntimeConfig(game);
            var regular = File.ReadAllBytes(game.ConfigPath);
            ModInstaller.PrepareRuntimeConfig(game, new LaunchOptions(Diagnostics: true));
            var config = BridgeConfigFile.Load(game.LaunchConfigPath);
            Check(!config.PhotonDirect && !config.SteamEnabled && config.DetectEnabled && config.DiagnosticMode &&
                config.UiMode == "popup" && config.DetectIntervalMs == 500, "diagnostics must take priority");
            File.WriteAllText(Path.Combine(game.InstallDir, "slb.log"),
                "SLB-DIAG BridgeRuntime.StatusLoop > SocketDetector.Poll > Steam=1 EOS=0 TCPListeners=1 TCPConnections=2 UDPBindings=1\nsecret 192.168.10.20");
            File.WriteAllText(Path.Combine(game.InstallDir, "slb_calls.log"),
                "2026-12-25 01:02:03.111 SLB-DIAG PUN > Photon.Realtime.LoadBalancingClient.OnEvent > EventReceived.201\nSLB-DIAG PUN > token=secret");
            string import = Path.Combine(root, "private.log"), output = Path.Combine(root, "trace.zip");
            File.WriteAllText(import, "at Steamworks.Client.Tick(secret) in secret.cs\npassword=secret");
            DiagnosticReport.Export(game, output, import);
            using (var zip = ZipFile.OpenRead(output)) {
                var entries = zip.Entries.Select(e => { using var reader = new StreamReader(e.Open()); return reader.ReadToEnd(); });
                string all = string.Join("\n", entries);
                Check(all.Contains("EventReceived.201") && all.Contains("Steamworks.Client.Tick") &&
                    all.Contains("SocketDetector.Poll") && !all.Contains("secret") && !all.Contains(game.PhotonAddress), "filtered export");
            }
            ModInstaller.PrepareRuntimeConfig(game, new LaunchOptions(SkipCompatibility: true));
            var generic = BridgeConfigFile.Load(game.LaunchConfigPath);
            Check(generic.SkipCompatibility && !generic.PhotonDirect && generic.SteamEnabled && generic.UiMode == "overlay"
                && generic.DetectIntervalMs == 1000 && !generic.DiagnosticMode, "skip the game profile");
            ModInstaller.PrepareRuntimeConfig(game, new LaunchOptions(true, true));
            var passive = BridgeConfigFile.Load(game.LaunchConfigPath);
            Check(passive.SkipCompatibility && passive.DiagnosticMode && !passive.SteamEnabled && !passive.PhotonDirect,
                "generic diagnostics");
            Check(regular.SequenceEqual(File.ReadAllBytes(game.ConfigPath)), "advanced launch changed saved settings");
            Check(Compatibility.IsPhoton(game), "PEAK match");
            ModInstaller.PrepareRuntimeConfig(game);
            Check(!File.Exists(game.LaunchConfigPath), "normal launch must cancel pending options");
            config = BridgeConfigFile.Load(game.ConfigPath);
            Check(config.PhotonDirect && !config.SteamEnabled && config.PhotonAddress == game.PhotonAddress && config.PhotonPort == 38000,
                "PEAK configuration");
            game.ExecutablePath = "Other.exe";
            game.SteamAppId = "12345";
            game.PhotonDirect = false;
            BridgeConfigFile.Save(game.ConfigPath, new BridgeSettings { ListenPort = 33001 });
            ModInstaller.PrepareRuntimeConfig(game, new LaunchOptions(Diagnostics: true));
            ModInstaller.PrepareRuntimeConfig(game);
            var restored = BridgeConfigFile.Load(game.ConfigPath);
            Check(restored.SteamEnabled && restored.ListenPort == 33001, "preserve host port through diagnostics");
        } finally { Directory.Delete(root, true); }
    }

    private sealed class Feed : HttpMessageHandler
    {
        public const string Archive = "SteamLanBridge-Gui-win-x64.zip";
        public byte[] Content = [];
        public string Hash = "";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            Check(uri.Scheme == "https" && uri.AbsolutePath.Contains("/Wcraft233/steam-lan-bridge/"), "update source");
            byte[] data = uri.Host switch {
                "api.github.com" => JsonSerializer.SerializeToUtf8Bytes(new {
                    tag_name = "v99.0.0", draft = false, prerelease = false, assets = new[] {
                        new { name = Archive, digest = "sha256:" + Hash }, new { name = Archive + ".sha256", digest = "" } }
                }),
                "raw.githubusercontent.com" => JsonSerializer.SerializeToUtf8Bytes(new {
                    revision = 20, games = Compatibility.Current.Games
                }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                "github.com" when uri.AbsolutePath.EndsWith(".sha256") => Encoding.ASCII.GetBytes(Hash + "  " + Archive),
                "github.com" when uri.AbsolutePath.EndsWith(Archive) => Content,
                _ => throw new InvalidOperationException("unexpected URL")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        }
    }

    private static async Task TestUpdates()
    {
        new UpdateProxy("custom", "socks5://127.0.0.1:1234").Save();
        using var handler = UpdateProxy.Load().Handler();
        Check(handler.UseProxy && handler.Proxy != null, "custom proxy");
        using var direct = new UpdateProxy("direct").Handler();
        Check(!direct.UseProxy, "direct");
        try { new UpdateProxy("custom", "https://user:pass@example.org").Save(); throw new Exception("credentials saved"); }
        catch (InvalidDataException) { }
        var feed = new Feed();
        using var updates = new Updates(feed);
        var manifest = await updates.Manifest(default);
        Check(Compatibility.Apply(manifest) && !Compatibility.Apply(manifest), "profile revision");
        try { Compatibility.Apply(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(manifest).Replace("500", "1")));
              throw new Exception("invalid profile accepted"); }
        catch (InvalidDataException) { }
        Check(Compatibility.Current.Revision == 20, "last good revision");
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true)) {
            zip.CreateEntry("SteamLanBridge.Gui.exe");
            zip.CreateEntry("Assets/Icons/close.png");
            foreach (var arch in new[] { "x86", "x64" })
                foreach (var file in new[] { "SteamLanBridge.dll", "slb_launch.exe", "version.dll",
                    "loaders/SteamLanBridge.BepInEx5.dll", "loaders/SteamLanBridge.MelonLoader.dll" })
                    zip.CreateEntry($"payload/{arch}/{file}");
        }
        feed.Content = bytes.ToArray();
        feed.Hash = Convert.ToHexString(SHA256.HashData(feed.Content));
        var release = await updates.Check(default);
        string exe = await updates.Install(release, AppPaths.Root, default);
        Check(File.Exists(exe) && exe.Contains("v99.0.0"), "verified update");
        feed.Content[0] ^= 1;
        try { await updates.Install(release, AppPaths.Root, default); throw new Exception("bad hash accepted"); }
        catch (InvalidDataException) { }
    }
}
