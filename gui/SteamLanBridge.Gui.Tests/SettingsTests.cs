#nullable enable
using System.Diagnostics;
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
    private static void TestSuitability()
    {
        var catalog = Compatibility.Current;
        var game = new GameEntry { SteamAppId = "1676840", Name = "For The King II", ExecutablePath = "For The King II.exe" };
        var entry = catalog.Lookup(game)!;
        Check(entry is { HasSolution: false, Suitability.Incompatible: true } && catalog.Match(game) == null,
            "rating alone must not enable a transport");
        Check(catalog.InstallWarning(game)?.ReasonKey == "ownServers", "server-hosted warning");
        Check(catalog.Lookup(new GameEntry { ExecutablePath = "for the king ii.EXE" }) == entry, "manual EXE");
        Check(catalog.InstallWarning(new GameEntry { SteamAppId = "527230", ExecutablePath = game.ExecutablePath }) == null,
            "different Steam AppID must not match");
        var peak = new GameEntry { SteamAppId = "3527290", ExecutablePath = "PEAK.exe" };
        Check(catalog.Match(peak)?.Transport == "PhotonPUN" && catalog.InstallWarning(peak) == null,
            "experimental profile should not warn");
        string path = Path.Combine(AppPaths.Root, "test-language.txt");
        string previous = I18n.Preference;
        try {
            foreach (var (language, warning, reason) in new[] {
                ("en", "Incompatible", "own servers"),
                ("zh-Hans", "不兼容", "自有服务器"),
                ("zh-Hant", "不相容", "自有伺服器")
            }) {
                I18n.Save(path, language);
                Check(entry.Label == warning && entry.ListLabel.Contains(warning) && entry.Description.Contains(reason),
                    "template localization " + language);
                Check(!I18n.Format("IncompatibleWarning", "Title", entry.Description).Contains("{1}"), "warning text");
            }
        } finally { I18n.Save(path, previous); }

        GameProfile Parse(GameSuitability rating)
        {
            var fixture = entry with { Suitability = rating };
            return Compatibility.Parse(JsonSerializer.SerializeToUtf8Bytes(new Compatibility(3, [fixture]))).Games.Single();
        }
        foreach (var key in new[] { "worksWell", "limited", "experimental", "untested" })
            Check(!Parse(new(key)).Suitability!.Incompatible, key);
        var custom = Parse(new("custom", "Local matches only", "Custom explanation"));
        Check(custom.Label == "Local matches only" && custom.Description == "Custom explanation", "custom display");
        var imported = Parse(new("incompatible", Reason: "Test reason"));
        Check(catalog.InstallWarning(peak, imported)?.Explanation == "Test reason", "imported warning");
        Check(catalog.InstallWarning(game, custom)?.ReasonKey == "ownServers", "catalog warning remains active");
        foreach (var invalid in new[] {
            new GameSuitability("custom"), new GameSuitability("custom", "bad\ntext"),
            new GameSuitability("incompatible"), new GameSuitability("unrecognized"),
            new GameSuitability("incompatible", ReasonKey: "bad-key"),
            new GameSuitability("incompatible", ReasonKey: "ownServers", Reason: "conflicting")
        }) {
            try { Parse(invalid); throw new Exception("invalid rating accepted"); }
            catch (InvalidDataException) { }
        }
        string json = Path.Combine(AppPaths.Root, "trial.json");
        File.WriteAllBytes(json, JsonSerializer.SerializeToUtf8Bytes(imported));
        Check(Compatibility.Import(game, json).Suitability == imported.Suitability, "rating-only import");
        Compatibility.SaveDraft(game, null, json, entry.Suitability);
        Check(Compatibility.Import(game, json).Suitability == entry.Suitability, "rating in diagnostic draft");
    }

    private static void TestAdvancedLaunch()
    {
        var game = new GameEntry {
            Id = "steam:51000", SteamAppId = "51000", Name = "Sample", ExecutablePath = Path.Combine(AppPaths.Root, "Sample.exe"),
            InstallDir = ModInstaller.InstallDirectoryFor(AppPaths.InstallsRoot, "steam:51000"),
            Bitness = GameBitness.X86, EngineName = "Unity"
        };
        Directory.CreateDirectory(game.InstallDir);
        File.WriteAllText(game.ExecutablePath, "");
        var choices = ModInstaller.MethodChoices(game, null);
        Check(choices.Length == 4 && choices.Single(m => m.Recommended).Kind == ModLoaderKind.None &&
            !choices.Single(m => m.Kind == ModLoaderKind.UE4SS).Available, "complete method choices for x86");
        string proxy = ModInstaller.AutoInjectProxyPath(game);
        File.WriteAllText(proxy, "foreign");
        choices = ModInstaller.MethodChoices(game, null);
        Check(!choices.Any(m => m.Available) && choices.Count(m => m.Recommended) == 1, "method conflict or recommendation");
        File.Delete(proxy);
        string trace = Path.Combine(game.InstallDir, "slb_calls.log");
        File.WriteAllText(trace, "SLB-DIAG Unity > Steamworks.OldCall\n");
        var session = DiagnosticSession.Create(game, new LaunchOptions(true));
        var child = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) {
            UseShellExecute = false, CreateNoWindow = true
        };
        if (Path.GetFileNameWithoutExtension(child.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            child.ArgumentList.Add(typeof(Program).Assembly.Location);
        child.ArgumentList.Add("--diagnostic-test-process");
        using (var process = System.Diagnostics.Process.Start(child)!) {
            File.WriteAllText(Path.Combine(game.InstallDir, "slb_status.txt"), $"pid={process.Id}");
            Check(session.WaitForGame(0) && process.HasExited, "diagnostics must wait for the actual status PID");
        }
        string draft = Path.Combine(session.DirectoryPath, "profile.json");
        Check(Compatibility.Import(game, draft).AppId == game.SteamAppId, "draft does not round-trip");
        session.WriteCalls();
        string calls = Path.Combine(session.DirectoryPath, "calls.log");
        Check(File.Exists(calls) && new FileInfo(calls).Length == 0, "empty run picked up historical logs");
        File.AppendAllText(trace, "SLB-DIAG Unity > Steamworks.NewCall\nSLB-DIAG Unity > secret=value\n");
        session.WriteCalls();
        Check(File.ReadAllText(calls).Trim() == "Unity > Steamworks.NewCall", "current session filtering");

        var standard = Compatibility.Current;
        var profile = new GameProfile(game.SteamAppId, game.Name, "Sample.exe", "EOS", "version.dll",
            ["EOS_Platform_Tick"], "popup", 750);
        Compatibility.SaveDraft(game, profile, draft);
        ModInstaller.PrepareRuntimeConfig(game);
        byte[] normal = File.ReadAllBytes(game.ConfigPath);
        var trial = new LaunchOptions(Imported: Compatibility.Import(game, draft));
        ModInstaller.PrepareRuntimeConfig(game, new ManagerPreferences().Resolve(trial));
        var temporary = BridgeConfigFile.Load(game.LaunchConfigPath);
        Check(temporary.UiMode == "popup" && temporary.DetectIntervalMs == 750 &&
            File.ReadAllBytes(game.ConfigPath).SequenceEqual(normal) && ReferenceEquals(Compatibility.Current, standard),
            "trial must override only the launch file");
        Check(new ManagerPreferences { SkipCompatibility = true }.Resolve(trial).Profile(game) == null, "global skip");
        void Reject(GameProfile bad) {
            File.WriteAllText(draft, JsonSerializer.Serialize(bad));
            try { Compatibility.Import(game, draft); Check(false, "invalid profile accepted"); }
            catch (InvalidDataException) { }
        }
        Reject(profile with { AppId = "2" });
        Reject(profile with { Executable = "Other.exe" });
        Reject(profile with { IntervalMs = 1 });
        Reject(profile with { Loader = "../loader" });
        File.WriteAllText(draft, JsonSerializer.Serialize(new Compatibility(444, [profile]), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Check(Compatibility.Import(game, draft).IntervalMs == 750 && Compatibility.Current == standard, "manifest trial");
        game.SteamAppId = null;
        Compatibility.SaveDraft(game, null, draft);
        Check(Compatibility.Import(game, draft).Executable == "Sample.exe", "manual game draft");
        ModInstaller.PrepareRuntimeConfig(game);
        Check(!File.Exists(game.LaunchConfigPath), "normal launch must clear imported profile");
    }

    private static void TestRoleTriggers()
    {
        var game = new GameEntry {
            Id = "steam:2436940", SteamAppId = "2436940", ExecutablePath = "Sephiria.exe", Name = "Test",
            InstallDir = ModInstaller.InstallDirectoryFor(AppPaths.InstallsRoot, "steam:2436940"), LoaderName = "version.dll",
            InstalledVersion = ModVersioning.Current
        };
        Directory.CreateDirectory(game.InstallDir);
        var profile = Compatibility.Current.Match(game)!;
        Check(profile is { Transport: "Steam", RoleTriggers.Host: ["Steam.AcceptConnection"],
            RoleTriggers.Join: ["Steam.ConnectP2P"], RoleTriggers.Reset: ["Steam.CloseListenSocket"] }, "pre-created room");
        ModInstaller.PrepareRuntimeConfig(game);
        var saved = BridgeConfigFile.Load(game.ConfigPath);
        Check(saved.SteamEnabled && saved.SteamPromptOnJoin && saved.RoleTriggers?.Join.Single() == "Steam.ConnectP2P",
            "regular launch rules");
        var original = File.ReadAllBytes(game.ConfigPath);
        foreach (var launch in new[] { new LaunchOptions(SkipCompatibility: true), new LaunchOptions(Diagnostics: true),
            new ManagerPreferences { SkipCompatibility = true }.Resolve(default) }) {
            ModInstaller.PrepareRuntimeConfig(game, launch);
            Check(BridgeConfigFile.Load(game.LaunchConfigPath).RoleTriggers == null, "disabled rules leaked");
        }
        var path = Path.Combine(AppPaths.Root, "roles.json");
        var alternate = new RoleTriggers(["Steam.CreateLobby"], ["Steam.SendP2PPacket", "EOS.SendPacket"], []);
        Compatibility.SaveDraft(game, profile with { RoleTriggers = alternate }, path);
        ModInstaller.PrepareRuntimeConfig(game, new LaunchOptions(Imported: Compatibility.Import(game, path)));
        var trial = BridgeConfigFile.Load(game.LaunchConfigPath);
        Check(trial.RoleTriggers?.Join.SequenceEqual(alternate.Join) == true && original.SequenceEqual(File.ReadAllBytes(game.ConfigPath)),
            "imported events must be effective for a single launch");
        foreach (var invalid in new[] {
            alternate with { Host = ["Steam.ConnectP2P"] }, alternate with { Join = ["other.Method"] },
            alternate with { Join = [] }, alternate with { Join = ["EOS.SendPacket", "EOS.SendPacket"] },
            alternate with { Reset = ["Steam.CreateLobby"] }, alternate with { Host = null! }
        }) {
            Compatibility.SaveDraft(game, profile with { RoleTriggers = invalid }, path);
            try { Compatibility.Import(game, path); throw new Exception("invalid role trigger accepted"); }
            catch (InvalidDataException) { }
        }
        var plain = profile with { RoleTriggers = null };
        ModInstaller.PrepareRuntimeConfig(game, new LaunchOptions(Imported: plain));
        Check(BridgeConfigFile.Load(game.LaunchConfigPath).RoleTriggers == null, "ordinary profile must clear saved events");
        ModInstaller.PrepareRuntimeConfig(game);
        Check(!File.Exists(game.LaunchConfigPath) && original.SequenceEqual(File.ReadAllBytes(game.ConfigPath)),
            "standard launch should restore bundled events");
        game.InstalledVersion = "0.26.8";
        Check(Compatibility.Current.Lookup(game)?.Suitability?.Incompatible == true &&
            Compatibility.Current.Match(game) == null && Compatibility.Current.InstallWarning(game) == null,
            "old mod must not apply new triggers or warn against upgrading");
        ModInstaller.PrepareRuntimeConfig(game);
        Check(BridgeConfigFile.Load(game.ConfigPath).RoleTriggers == null, "remove unsupported rules on normal launch");
        game.InstalledVersion = ModVersioning.Current;
        Compatibility Catalog(GameProfile item) => Compatibility.Parse(JsonSerializer.SerializeToUtf8Bytes(
            new Compatibility(7, [item, Compatibility.Current.Games.Single(p => p.AppId == "3527290")])));
        Check(Catalog(profile with { MinVersion = ModVersioning.Current, MaxVersion = ModVersioning.Current })
            .Match(game) != null, "inclusive version bounds");
        foreach (var item in new[] {
            profile with { MinVersion = "99.0.0" },
            profile with { MinVersion = null, MaxVersion = "0.26.8" },
            profile with { RoleTriggers = alternate with { Join = ["Steam.FutureEvent"] } },
            profile with { Unknown = new() { ["futureAction"] = JsonSerializer.SerializeToElement(true) } }
        }) {
            var catalog = Catalog(item);
            Check(catalog.Match(game) == null && catalog.Lookup(game)?.Suitability?.Incompatible == true &&
                catalog.Match(new GameEntry { SteamAppId = "3527290" })?.Transport == "PhotonPUN", "isolate unsupported capability");
        }
        foreach (string bad in new[] { "0.26.8", "bad" }) {
            try { Catalog(profile with { MaxVersion = bad }); throw new Exception("invalid bounds accepted"); }
            catch (InvalidDataException) { }
        }
    }

    private static void TestSnapshots()
    {
        var sample = new SnapshotRoom.Link { LastProbe = 1, ProbeId = 10 };
        sample.Observe(5, 1);
        sample.Observe(6, 2);
        Check(sample.LossUntil == 0, "first frame must establish baseline");
        sample.Observe(8, 2.5);
        Check(sample.LossUntil == 5.5, "UDP sequence gap");
        sample.ObserveEcho(10, 1.2);
        sample.ObserveEcho(10, 1.3);
        Check(sample.SlowUntil == 0, "ignore duplicate probe replies");
        sample.LastProbe = 2;
        sample.ProbeId = 11;
        sample.ObserveEcho(11, 2.3);
        Check(sample.SlowUntil > 4.7, "sustained UDP latency");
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
        Check(host.Warnings(12) == 0 && b.Warnings(12) == 0, "expired UDP warnings");
        Check(!a.Active([1,2,3,4], 7.5) && !host.Active([1,2,3,4], 7.5) && !a.Publish(actors, 11, [7]) && !host.Active(actors, 11), "fallback");
    }

    private static void TestDiagnosticAnalysis()
    {
        var game = new GameEntry {
            Id = "steam:54002", SteamAppId = "54002", Name = "Test", ExecutablePath = "test.exe",
            LoaderName = "version.dll", InstallDir = ModInstaller.InstallDirectoryFor(AppPaths.InstallsRoot, "steam:54002")
        };
        Directory.CreateDirectory(game.InstallDir);
        string trace = Path.Combine(game.InstallDir, "slb_calls.log");
        const string send = "Steamworks.SteamNetworking.SendP2PPacket";
        const string receive = "Steamworks.SteamNetworking.ReadP2PPacket";
        const string eos = "Epic.OnlineServices.P2P.P2PInterface.ReceivePacket";
        const string socket = "Steamworks.SteamNetworkingSockets.SendMessages";
        File.WriteAllText(trace, $"SLB-DIAG Unity > {eos}\n");
        string Analyze(params string[] chains)
        {
            var session = DiagnosticSession.Create(game, new LaunchOptions(true));
            string draft = Path.Combine(session.DirectoryPath, "profile.json");
            byte[] before = File.ReadAllBytes(draft);
            File.AppendAllLines(trace, chains.Select(line => "2026-01-01 00:00:00.000 SLB-DIAG " + line));
            session.WriteCalls();
            Check(before.SequenceEqual(File.ReadAllBytes(draft)), "analysis changed the original draft");
            return session.DirectoryPath;
        }
        static string Text(string directory) => File.ReadAllText(Path.Combine(directory, "analysis.txt"));
        GameProfile Candidate(string dir, string suffix = "") =>
            Compatibility.Import(game, Path.Combine(dir, $"candidate{suffix}.json"));
        var noEvidence = Analyze("BridgeRuntime.StatusLoop > SocketDetector.Poll > Steam=1 EOS=1 TCPListeners=0 TCPConnections=3 UDPBindings=2",
            "Unity > Steamworks.SteamMatchmaking.CreateLobby", "Unity > Mirror.NetworkClient.Update",
            "Unity > Photon.Realtime.LoadBalancingClient.OpRaiseEvent", "Unity > Steamworks.Other.SendP2PPacket");
        Check(!Directory.EnumerateFiles(noEvidence, "candidate*.json").Any() &&
            Text(noEvidence).Contains(I18n.Get("AnalysisInsufficient")) && Text(noEvidence).Contains("Mirror.NetworkClient.Update")
            && Text(noEvidence).Contains(I18n.Get("AnalysisRealtime")), "presence or unrelated methods mistaken for gameplay");
        string steam = Analyze($"Unity > {send} > {send}", $"Unity > {receive}", $"Unity > {send}", "Unity > token=private");
        var selected = Candidate(steam);
        Check(selected.Transport == "Steam" && selected.EntryPoints!.SequenceEqual(new[] { send, receive }) &&
            selected.Loader == game.LoaderName && Text(steam).Contains(I18n.Get("AnalysisBoth")) &&
            Text(steam).Contains(I18n.Format("AnalysisHit", send, 2, 2)) && !Text(steam).Contains("private"),
            "deduplicated evidence, scope, line numbers or imported candidate");
        string mixed = Analyze($"Unity > {socket}", $"Unity > {eos}",
            "PUN > Photon.Realtime.LoadBalancingClient.OnEvent > EventReceived.201");
        Check(!File.Exists(Path.Combine(mixed, "candidate.json")) && Text(mixed).Contains(I18n.Get("AnalysisMultiple"))
            && Text(mixed).Contains(I18n.Get("AnalysisPartial")), "ambiguous evidence must remain separate");
        Check(Candidate(mixed, "-Steam").EntryPoints!.Single() == socket &&
            Candidate(mixed, "-EOS").EntryPoints!.Single() == eos, "mixed adapter methods");
        var pun = Candidate(mixed, "-PhotonPUN");
        Check(pun.Loader == "BepInEx 5" && pun.EntryPoints!.Contains("Photon.Realtime.LoadBalancingClient.EventReceived")
            && !pun.EntryPoints!.Any(m => m.EndsWith("OpRaiseEvent")), "invented PUN sends");
        Check(!Directory.EnumerateFiles(Analyze("PUN > StateChanged.Joined"), "candidate*.json").Any(),
            "room state alone should not generate a candidate");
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
            File.WriteAllText(import, "at Steamworks.Client.Tick(secret) in secret.cs\npassword=secret\n" +
                "Epic.OnlineServices.P2P.P2PInterface:SendPacket (secret) in secret.cs");
            DiagnosticReport.Export(game, output, import);
            using (var zip = ZipFile.OpenRead(output)) {
                using (var reader = new StreamReader(zip.GetEntry("analysis.txt")!.Open())) {
                    string report = reader.ReadToEnd();
                    Check(report.Contains(I18n.Get("AnalysisExport")) && report.Contains("P2PInterface.SendPacket")
                        && report.Contains("Photon PUN") && !report.Contains("candidate.json"), "export analysis scope");
                }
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

    private static void TestPreferences()
    {
        Check(ConnectionSettings.LoadShortcut() == "F8", "default connection shortcut");
        Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.ShortcutFile)!);
        File.WriteAllText(AppPaths.ShortcutFile, "off");
        Check(ConnectionSettings.LoadShortcut() == "None", "legacy disabled shortcut");
        Check(ConnectionSettings.Capture(Keys.ControlKey | Keys.Control) == null, "wait for a non-modifier key");
        Check(ConnectionSettings.Capture(Keys.K | Keys.Control | Keys.Alt | Keys.Shift) == "Ctrl+Alt+Shift+K", "shortcut chord");
        Check(ConnectionSettings.Capture(Keys.D5) == "5" && ConnectionSettings.Capture(Keys.NumPad5) == "NumPad5",
            "distinguish keypad and digits");
        Check(ConnectionSettings.Capture(Keys.Escape) == "None", "Escape clears binding");
        ConnectionSettings.SaveShortcut("None");
        Check(ConnectionSettings.LoadShortcut() == "None", "disable connection shortcut");
        ConnectionSettings.SaveShortcut("Ctrl+Shift+G");
        Check(ConnectionSettings.LoadShortcut() == "Ctrl+Shift+G", "custom shortcut round trip");
        ConnectionSettings.SaveShortcut("Ctrl+F11");
        Check(ConnectionSettings.LoadShortcut() == "Ctrl+F11", "connection shortcut round trip");
        Check(ConnectionSettings.SplitEndpoint(" 192.168.1.2:30001 ", out string ip, out int port)
            && ip == "192.168.1.2" && port == 30001, "paste IPv4 and port");
        Check(ConnectionSettings.SplitEndpoint("game.example : 65535", out string domain, out port)
            && domain == "game.example" && port == 65535, "paste domain and port");
        foreach (string bad in new[] { "host", "host:0", "host:65536", ":124", "example:9:2", "http://host:100", "host:+8" })
            Check(!ConnectionSettings.SplitEndpoint(bad, out _, out _), "do not split " + bad);
        var defaults = ManagerPreferences.Load();
        Check(defaults.CheckProgram && defaults.CheckProfiles && !defaults.UpdateMods &&
            !defaults.SkipCompatibility && !defaults.DiagnosticsOnly, "first run settings");
        var user = defaults with {
            Palette = "dark", CheckProgram = false, CheckProfiles = false, UpdateMods = true,
            DiagnosticsOnly = true, SkipCompatibility = true
        };
        user.Save();
        Check(ManagerPreferences.Load() == user, "preference round trip");
        Check(user.Resolve(default) == new LaunchOptions(true, true) &&
            defaults.Resolve(new LaunchOptions(true, false)) == new LaunchOptions(true, false), "launch precedence");

        var game = new GameEntry {
            Id = "steam:42", Name = "Preferences", InstallDir = ModInstaller.InstallDirectoryFor(AppPaths.InstallsRoot, "steam:42"),
            Bitness = GameBitness.X64, InstalledVersion = "0.0.1", PhotonDirect = true, PhotonAddress = "example.net",
            PhotonPort = 33002, PhotonPairEvent = 110
        };
        Check(!defaults.ShouldUpgrade(game) && user.ShouldUpgrade(game), "optional upgrade");
        game.InstalledVersion = ModVersioning.Current;
        Check(!user.ShouldUpgrade(game), "no reinstall of current version");
        Directory.CreateDirectory(game.InstallDir);
        Check(ModConfiguration.LogDirectory(game) == game.InstallDir, "selected log folder");
        string log = Path.Combine(game.InstallDir, "slb.log");
        File.WriteAllText(log, "keep");
        var state = new GuiState { Games = [game, new GameEntry { Id = "old", PhotonDirect = true }] };
        var store = new StateStore();
        store.Save(state);
        BridgeConfigFile.Save(game.ConfigPath, new BridgeSettings { ListenPort = 33333, LastJoinHost = "example.net" });
        File.WriteAllText(game.LaunchConfigPath, "pending");
        string runtime = Path.GetDirectoryName(game.ConfigPath)!;
        string foreign = Path.Combine(runtime, "private.ini");
        File.WriteAllText(AppPaths.LanguageFile, "en");
        File.WriteAllText(foreign, "keep");
        File.WriteAllText(Path.Combine(runtime, "old.ini"), "retained settings from uninstall");
        try {
            // A directory in place of the state file forces a save error after reset.
            ModConfiguration.Reset(state, new StateStore(runtime));
            throw new Exception("invalid state destination accepted");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        Check(game.PhotonDirect && game.PhotonPort == 33002 && BridgeConfigFile.Load(game.ConfigPath).ListenPort == 33333
            && File.ReadAllText(game.LaunchConfigPath) == "pending" && File.Exists(Path.Combine(runtime, "old.ini")),
            "failed reset restores previous settings");
        ModConfiguration.Reset(state, store);
        var reset = BridgeConfigFile.Load(game.ConfigPath);
        var loaded = store.Load(out string? error);
        Check(error == null && loaded.Games.Count == 2 && loaded.Games[0].IsInstalled &&
              loaded.Games.All(g => !g.PhotonDirect && g.PhotonPort == 30001 && g.PhotonPairEvent == 191 &&
                                    g.PhotonAddress.Length == 0), "mod settings reset");
        Check(reset.ListenPort == 30001 && reset.LastJoinHost == "" && !File.Exists(game.LaunchConfigPath) &&
            !File.Exists(Path.Combine(runtime, "old.ini")), "runtime configuration reset");
        Check(File.ReadAllText(foreign) == "keep" && File.ReadAllText(log) == "keep" &&
            File.ReadAllText(AppPaths.LanguageFile) == "en" && ConnectionSettings.LoadShortcut() == "Ctrl+F11" &&
            ManagerPreferences.Load() == user, "preserve unrelated data");
        defaults.Save();
    }

    private sealed class Capture(Action<TransferProgress> action) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => action(value);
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
                        new { name = Archive, size = Content.Length, digest = "sha256:" + Hash }, new { name = Archive + ".sha256", size = 98, digest = "" } }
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
        // Exercise a real, running Windows apphost without starting the GUI.
        string root = Directory.CreateDirectory(Path.Combine(AppPaths.Root, "测试 manager")).FullName;
        const string host = "SteamLanBridge.Gui.Tests";
        foreach (string file in new[] { host + ".dll", host + ".runtimeconfig.json", host + ".deps.json",
            "SteamLanBridge.Gui.dll", "ValveKeyValue.dll" })
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(root, file));
        string original = Path.Combine(AppContext.BaseDirectory, host + ".exe");
        string exe = Path.Combine(root, "My manager.exe");
        File.Copy(original, exe);
        File.AppendAllText(exe, "old");
        string icons = Directory.CreateDirectory(Path.Combine(root, "Assets", "Icons")).FullName;
        string icon = Path.Combine(icons, "close.png"), extra = Path.Combine(icons, "my.png");
        File.WriteAllText(icon, "old");
        File.WriteAllText(extra, "user file");
        string settings = Path.Combine(root, "settings.json");
        File.WriteAllText(settings, "user settings");
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true)) {
            zip.CreateEntryFromFile(original, "SteamLanBridge.Gui.exe");
            zip.CreateEntry("Assets/Icons/close.png");
            zip.CreateEntry("locales/en.json");
            foreach (var arch in new[] { "x86", "x64" })
                foreach (var file in new[] { "SteamLanBridge.dll", "slb_launch.exe", "version.dll",
                    "loaders/SteamLanBridge.BepInEx5.dll", "loaders/SteamLanBridge.MelonLoader.dll" })
                    zip.CreateEntry($"payload/{arch}/{file}");
        }
        feed.Content = bytes.ToArray();
        feed.Hash = Convert.ToHexString(SHA256.HashData(feed.Content));
        var release = await updates.Check(default);
        var history = new List<TransferProgress>();
        Check(release.Size == feed.Content.LongLength, "release size");
        static void NoRestart(ProcessStartInfo _) => throw new Exception("unexpected restart");
        void CheckOriginal()
        {
            Check(new FileInfo(exe).Length == new FileInfo(original).Length + 3 && File.ReadAllText(icon) == "old",
                "original version not restored");
            Check(!Directory.Exists(Path.Combine(root, "payload")) && !Directory.Exists(Path.Combine(root, "locales"))
                && !Directory.EnumerateFileSystemEntries(root, ".slb-*").Any(), "partial update or backup leaked");
        }
        using var cancel = new CancellationTokenSource();
        try {
            await updates.Install(release, exe, NoRestart, cancel.Token,
                new Capture(p => { if (p.Stage == UpdateStage.Download) cancel.Cancel(); }));
            throw new Exception("cancelled download installed");
        } catch (OperationCanceledException) { }
        try { await updates.Install(release with { Size = release.Size - 1 }, exe, NoRestart, default);
              throw new Exception("size mismatch accepted"); }
        catch (InvalidDataException) { }
        feed.Content[0] ^= 1;
        try { await updates.Install(release, exe, NoRestart, default); throw new Exception("bad hash accepted"); }
        catch (InvalidDataException) { }
        feed.Content[0] ^= 1;
        CheckOriginal();
        using (var invalid = new MemoryStream()) {
            invalid.Write(feed.Content);
            using (var zip = new ZipArchive(invalid, ZipArchiveMode.Update, true))
                zip.CreateEntry("settings.json");
            feed.Content = invalid.ToArray();
            feed.Hash = Convert.ToHexString(SHA256.HashData(feed.Content));
            try {
                await updates.Install(await updates.Check(default), exe, NoRestart, default);
                throw new Exception("unexpected package file accepted");
            } catch (InvalidDataException) { }
            Check(File.ReadAllText(settings) == "user settings", "settings overwritten");
            CheckOriginal();
            feed.Content = bytes.ToArray();
            feed.Hash = Convert.ToHexString(SHA256.HashData(feed.Content));
        }
        using (File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.None)) {
            try { await updates.Install(release, exe, NoRestart, default); throw new Exception("locked file replaced"); }
            catch (IOException) { }
        }
        CheckOriginal();
        using var running = Process.Start(new ProcessStartInfo(exe, "--hold-update-fixture") {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true
        })!;
        Process? restarted = null;
        try {
            Check(await running.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)) == "ready", "apphost failed");
            try {
                await updates.Install(release, exe, _ => throw new IOException("restart failed"), default);
                throw new Exception("failed restart accepted");
            } catch (IOException ex) when (ex.Message == "restart failed") { }
            CheckOriginal();
            await updates.Install(release, exe, info => {
                Check(info.FileName == exe && info.WorkingDirectory == root && !running.HasExited, "restart path");
                info.CreateNoWindow = true;
                restarted = Process.Start(info) ?? throw new Exception("could not restart console fixture");
            }, default, new Capture(history.Add));
        } finally {
            running.StandardInput.Close();
            Check(running.WaitForExit(10000), "fixture exit");
        }
        using (restarted) {
            Check(restarted != null && restarted.WaitForExit(15000) && restarted.ExitCode == 0, "cleanup failed");
        }
        Check(history.Any(p => p.Stage == UpdateStage.Download && p.BytesPerSecond > 0 && p.Bytes == p.Total)
            && history.Select(p => p.Stage).Distinct().SequenceEqual(
                new[] { UpdateStage.Download, UpdateStage.Verify, UpdateStage.Install, UpdateStage.Complete }),
            "transfer stages and speed");
        Check(new FileInfo(exe).Length == new FileInfo(original).Length && new FileInfo(icon).Length == 0
            && File.Exists(Path.Combine(root, "locales/en.json")) && File.Exists(Path.Combine(root, "payload/x86/version.dll"))
            && File.Exists(Path.Combine(root, "payload/x64/version.dll")), "in-place replacement");
        Check(File.ReadAllText(extra) == "user file" && File.ReadAllText(settings) == "user settings", "unrelated files");
        Check(!Directory.EnumerateFileSystemEntries(root, ".slb-*").Any()
            && !Directory.Exists(Path.Combine(root, release.Tag)), "temporary or version folder leaked");
    }
}
