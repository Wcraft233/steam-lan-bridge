#nullable enable
using System.Text.Json;

namespace SteamLanBridge.Gui.Tests;

internal static partial class Program
{
    private static void TestPhotonSettings()
    {
        using var resource = typeof(ModInstaller).Assembly.GetManifestResourceStream("PhotonPun.cs");
        Check(resource is { Length: > 0 }, "embedded adapter missing");
        var prior = JsonSerializer.Deserialize<GameEntry>(
            """{"PeakDirect":true,"PeakAddress":"10.0.0.4","PeakPort":31234}""")!;
        Check(prior.PhotonDirect && prior.PhotonPort == 31234 && prior.PhotonAddress == "10.0.0.4",
            "v0.24.0 state must migrate");
        string root = NewTempDirectory();
        try
        {
            string path = Path.Combine(root, "game.ini");
            File.WriteAllText(path, "[peak]\ndirect=true\nport=4321\naddress=10.0.0.2\n");
            var options = BridgeConfigFile.Load(path);
            Check(options.PhotonDirect && options.PhotonPort == 4321 && options.PhotonPairEvent == 191, "legacy INI");
            options.PhotonPairEvent = 122;
            BridgeConfigFile.Save(path, options);
            Check(File.ReadAllText(path).Contains("[photon]") && BridgeConfigFile.Load(path).PhotonPairEvent == 122,
                "pair event round trip");
            foreach (int invalid in new[] { 0, 200, 255 }) {
                options.PhotonPairEvent = invalid;
                Check(BridgeConfigFile.Validate(options).Count > 0, "reserved pairing event");
            }
            var sample = new GameEntry { Id = "local", Name = "Example", Bitness = GameBitness.X64,
                ExecutablePath = Path.Combine(root, "Example.exe") };
            WritePe(sample.ExecutablePath, 0x8664);
            string managed = Path.Combine(root, "Example_Data", "Managed");
            Directory.CreateDirectory(managed);
            foreach (string file in Libraries) File.WriteAllText(Path.Combine(managed, file + ".dll"), "invalid");
            Check(Compatibility.Current.Match(sample) == null, "DLL names alone are not a PUN SDK");
        }
        finally { Directory.Delete(root, true); }
    }

    private static readonly string[] Libraries = ["mscorlib", "System", "System.Core", "netstandard",
        "UnityEngine.CoreModule", "UnityEngine", "PhotonUnityNetworking", "PhotonRealtime", "Photon3Unity3D"];

    // Optional integration check. Use local references only. The game directory stays read-only.
    private static void TestLocalPhotonSdk(string sourceExe, string plugin)
    {
        var reference = new GameEntry { ExecutablePath = sourceExe, Bitness = GameBitness.X64 };
        string source = PhotonSupport.ManagedDirectory(reference) ?? throw new InvalidDataException("PUN 2 SDK missing");
        string root = NewTempDirectory();
        try
        {
            string payload = Path.Combine(root, "payload"), installs = Path.Combine(root, "installs");
            foreach (bool listed in new[] { false, true }) {
                string name = listed ? "PEAK" : "Unlisted Sample";
                string gameDir = Path.Combine(root, name);
                string managed = Path.Combine(gameDir, name + "_Data", "Managed");
                string core = Path.Combine(gameDir, "BepInEx", "core");
                Directory.CreateDirectory(managed);
                Directory.CreateDirectory(core);
                foreach (var lib in Libraries)
                    File.Copy(Path.Combine(source, lib + ".dll"), Path.Combine(managed, lib + ".dll"));
                foreach (var lib in new[] { "BepInEx.dll", "0Harmony.dll" })
                    File.Copy(Path.Combine(Path.GetDirectoryName(sourceExe)!, "BepInEx", "core", lib), Path.Combine(core, lib));
                var game = new GameEntry { Id = name, Name = name, Bitness = listed ? GameBitness.X64 : GameBitness.X86,
                    ExecutablePath = Path.Combine(gameDir, name + ".exe"), EngineName = "Unity" };
                WritePe(game.ExecutablePath, listed ? (ushort)0x8664 : (ushort)0x14c);
                var profile = Compatibility.Current.Match(game);
                Check(profile?.Transport == "PhotonPUN" && profile.DetectedLocally == !listed, "PUN profile choice");
                string payloadDir = Path.Combine(payload, ModInstaller.PayloadArch(game.Bitness));
                Directory.CreateDirectory(Path.Combine(payloadDir, "loaders"));
                File.Copy(plugin, Path.Combine(payloadDir, "loaders", ModInstaller.BepInExPluginFileName));
                foreach (string file in new[] { ModInstaller.DllFileName, ModInstaller.LauncherFileName })
                    File.WriteAllText(Path.Combine(payloadDir, file), "fixture");
                ModInstaller.Install(game, payload, installs);
                string adapter = Path.Combine(gameDir, "BepInEx", "plugins", "SteamLanBridge", "SteamLanBridge.PhotonPun.dll");
                Check(File.Exists(adapter) == listed && BridgeConfigFile.Load(game.ConfigPath).SteamEnabled == !listed,
                    "automatic discovery must preserve default transport");
                ModInstaller.PrepareRuntimeConfig(game, new LaunchOptions(Diagnostics: true));
                Check(File.Exists(adapter) && BridgeConfigFile.Load(game.LaunchConfigPath).DiagnosticMode, "passive adapter");
                game.PhotonDirect = true;
                ModInstaller.PrepareRuntimeConfig(game);
                var settings = BridgeConfigFile.Load(game.ConfigPath);
                Check(settings.PhotonDirect && !settings.SteamEnabled && ModInstaller.IsLoaderFormReady(game), "activate PUN");
                File.Delete(Path.Combine(managed, "PhotonUnityNetworking.dll"));
                Check(PhotonSupport.ManagedDirectory(game) == null, "missing PUN dependency");
                ModInstaller.Uninstall(game, installs);
                Check(!File.Exists(adapter), "adapter cleanup after SDK removal");
            }
        }
        finally { Directory.Delete(root, true); }
    }
}
