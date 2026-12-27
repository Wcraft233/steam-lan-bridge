#nullable enable
using System.Text;
using System.Globalization;
using System.Text.Json;
using System.Drawing.Imaging;
using SteamLanBridge.Gui;

namespace SteamLanBridge.Gui.Tests;

internal static partial class Program
{
    private static int _failures;

    private static int Main(string[] args)
    {
        if (args is ["--hold-update-fixture"]) {
            Console.WriteLine("ready");
            Console.ReadLine();
            return 0;
        }
        if (args is ["--cleanup-update", _]) {
            Updates.CleanupPrevious(args).GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--diagnostic-test-process"]) {
            Thread.Sleep(500);
            return 0;
        }
        Console.OutputEncoding = Encoding.UTF8;
        string data = NewTempDirectory();
        Environment.SetEnvironmentVariable("SLB_DATA_DIR", data);
        Run("Manager preferences and reset scope", TestPreferences);
        Run("Library visibility after game and mod removal", TestLibraryVisibility);
        Run("Advanced launch, local profiles and diagnostic sessions", TestAdvancedLaunch);
        Run("Profile role rules, overrides and opt-out", TestRoleTriggers);
        Run("Diagnostic evidence, line numbers and candidate imports", TestDiagnosticAnalysis);
        Run("Compatibility ratings, templates and install warnings", TestSuitability);
        if (args is ["--settings-only"]) {
            Run("Language resources", TestLanguages);
            Run("Photon PUN snapshots and warnings", TestSnapshots);
            Run("Passive diagnostic settings and export", TestDiagnostics);
            Run("In-place update, rollback, restart and integrity", () => TestUpdates().GetAwaiter().GetResult());
            Directory.Delete(data, true);
            return _failures == 0 ? 0 : 1;
        }
        Run("Photon discovery and settings", TestPhotonSettings);
        if (args.Length == 3 && args[0] == "--photon-only") {
            Run("Local PUN 2 build and unlisted game installation", () => TestLocalPhotonSdk(args[1], args[2]));
            Run("Photon PUN three-player snapshots and timeout", TestSnapshots);
            Run("Passive diagnostics and export", TestDiagnostics);
            Directory.Delete(data, true);
            return _failures == 0 ? 0 : 1;
        }
        Run("UI languages, catalogs and persistence", TestLanguages);
        Run("Photon PUN three-player snapshots and timeout", TestSnapshots);
        Run("Passive diagnostics and export", TestDiagnostics);
        Run("Update package and profile verification", () => TestUpdates().GetAwaiter().GetResult());
        Run("PE bitness", TestPeBitness);
        Run("engine probes", TestEngineProbes);
        Run("Steam library scan", TestSteamScan);
        Run("sharded appinfo localization", TestShardedAppInfoLocalization);
        Run("library search, sort and grouping", TestLibraryQuery);
        Run("DPI scaling", TestDpiScaling);
        Run("engine and anti-cheat icon rendering", TestGameIcons);
        Run("unavailable row icons", TestUnavailableRowIcons);
        Run("installed version upgrades", TestModVersioning);
        Run("mod install and uninstall", TestInstallAndUninstall);
        Run("failed uninstall rollback", TestFailedUninstall);
        Run("loader detection and loader install", TestLoaderInstall);
        Run("state round-trip", TestStateRoundTrip);
        Run("tunnel configuration round-trip", TestConfigRoundTrip);
        Run("bridge status reader", TestBridgeStatusReader);
        Console.WriteLine(_failures == 0 ? "ALL GUI SERVICE TESTS PASSED" : $"{_failures} GUI SERVICE TEST(S) FAILED");
        Directory.Delete(data, true);
        return _failures == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failures++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string NewTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "slb_gui_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TestLanguages()
    {
        foreach (var (culture, expected) in new[]
        {
            ("zh-CN", "zh-Hans"), ("zh-SG", "zh-Hans"), ("zh-TW", "zh-Hant"),
            ("zh-HK", "zh-Hant"), ("zh-MO", "zh-Hant"), ("en-GB", I18n.Languages.Contains("en-GB") ? "en-GB" : "en"),
        })
        {
            var system = CultureInfo.GetCultureInfo(culture);
            Check(I18n.Resolve("auto", system) == expected, $"system language {culture}");
            Check(I18n.Resolve("invalid", system) == expected, $"unknown preference {culture}");
            Check(I18n.Resolve("zh-Hant", system) == "zh-Hant", $"manual override {culture}");
        }
        string root = NewTempDirectory();
        string path = Path.Combine(root, "runtime", "ui-language.txt");
        try
        {
            I18n.Load(path);
            Check(I18n.Preference == "auto", "new user should follow Windows");
            Dictionary<string, string>? reference = null;
            var game = new GameEntry { EngineName = "未识别" };
            foreach (var language in I18n.Languages)
            {
                I18n.Save(path, language);
                Check(File.ReadAllText(path) == language, "preference file must match the native format");
                I18n.Load(path);
                Check(I18n.Language == language && I18n.LanguageName(language).Length > 0, "saved language not restored");
                string engine = I18n.Get("UnknownEngine");
                Check(game.EngineLabel == engine && game.EngineName == "未识别", "translated a persisted engine ID");
                Check(GameLibraryQuery.Apply([game], engine, GameSortField.Name, false).Count == 1, "localized search");
                string warning = I18n.Format("WarningGame", "Game {1}", "Vendor");
                Check(warning.Contains("Game {1}") && warning.Contains("Vendor"), "warning format arguments");

                using Stream stream = typeof(I18n).Assembly.GetManifestResourceStream($"Locales/{language}.json")!;
                var catalog = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
                reference ??= catalog;
                Check(catalog.ContainsKey("Game.HostTitle") && catalog.ContainsKey("LanguageName"), "incomplete language pack");
                Check(catalog.Keys.ToHashSet().SetEquals(reference.Keys), $"mismatched keys in {language}");
                foreach (var (key, text) in catalog)
                {
                    Check(!string.IsNullOrWhiteSpace(text) && text == I18n.Get(key), $"empty or missing {language}/{key}");
                    int count = CompositeFormat.Parse(reference[key]).MinimumArgumentCount;
                    Check(CompositeFormat.Parse(text).MinimumArgumentCount == count, $"invalid format {language}/{key}");
                    for (int n = 0; n < count; n++)
                        Check(text.Contains("{" + n + "}"), $"missing argument {n} for {language}/{key}");
                }
            }
            File.WriteAllText(path, "bad preference");
            I18n.Load(path);
            Check(I18n.Preference == "auto", "invalid file must use Windows language");
        }
        finally
        {
            I18n.Load(Path.Combine(root, "missing.txt"));
            Directory.Delete(root, true);
        }
    }

    private static void WritePe(string path, ushort machine)
    {
        byte[] bytes = new byte[0x100];
        bytes[0] = 0x4D;
        bytes[1] = 0x5A;
        BitConverter.GetBytes(0x80).CopyTo(bytes, 0x3C);
        bytes[0x80] = 0x50;
        bytes[0x81] = 0x45;
        BitConverter.GetBytes(machine).CopyTo(bytes, 0x84);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static void TestPeBitness()
    {
        string root = NewTempDirectory();
        try
        {
            string x64 = Path.Combine(root, "x64.exe");
            string x86 = Path.Combine(root, "x86.exe");
            string arm64 = Path.Combine(root, "arm64.exe");
            string invalid = Path.Combine(root, "invalid.exe");
            WritePe(x64, 0x8664);
            WritePe(x86, 0x014C);
            GameEntry legacy = new() { Id = "manual:32", ExecutablePath = x86, Bitness = PeInspector.Inspect(x86) };
            Check(legacy.CanInstall && ModInstaller.PayloadArch(legacy.Bitness) == "x86", "Win32 payload should be selectable");
            legacy.Bitness = GameBitness.X64;
            bool blocked = false;
            try { ModInstaller.Install(legacy, root, root); }
            catch (InvalidOperationException) { blocked = true; }
            Check(blocked, "a stale x64 library entry must not allow a Win32 executable");
            legacy.Bitness = GameBitness.X86;
            string payload = Directory.CreateDirectory(Path.Combine(root, "payload", "x86")).FullName;
            foreach (string file in new[] { ModInstaller.DllFileName, ModInstaller.LauncherFileName, ModInstaller.ProxyFileName })
                File.WriteAllText(Path.Combine(payload, file), "32-bit test");
            ModInstaller.Install(legacy, Path.Combine(root, "payload"), root);
            Check(legacy.InstallArch == "x86" && legacy.IsInstalled, "32-bit game did not install x86 payload");
            Check(File.ReadAllText(Path.Combine(legacy.InstallDir!, ModInstaller.DllFileName)) == "32-bit test",
                "wrong architecture installed");
            Check(BridgeConfigFile.Load(legacy.ConfigPath).SteamEnabled, "Win32 should enable Steam/EOS P2P");
            legacy.InstalledVersion = "0.0.1";
            Check(ModVersioning.IsUpgradeAvailable(legacy), "Win32 upgrade should be available");
            ModInstaller.Uninstall(legacy, root);
            Check(!legacy.IsInstalled, "legacy Win32 uninstall should remain available");
            WritePe(arm64, 0xAA64);
            File.WriteAllText(invalid, "not a PE file");
            Check(PeInspector.Inspect(x64) == GameBitness.X64, "x64 machine not recognized");
            Check(PeInspector.Inspect(x86) == GameBitness.X86, "x86 machine not recognized");
            Check(PeInspector.Inspect(arm64) == GameBitness.Arm64, "ARM64 machine not recognized");
            Check(!new GameEntry { ExecutablePath = arm64, Bitness = GameBitness.Arm64 }.CanInstall, "ARM64 install enabled");
            Check(PeInspector.Inspect(invalid) == GameBitness.Unknown, "invalid file should be unknown");
            Check(new GameEntry { Bitness = GameBitness.X64 }.BitnessLabel == "x64", "x64 label should be x64");
            Check(new GameEntry { Bitness = GameBitness.X86 }.BitnessLabel == "Win32", "32-bit label should be Win32");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void WriteNullTerminated(BinaryWriter writer, string value)
    {
        writer.Write(Encoding.UTF8.GetBytes(value));
        writer.Write((byte)0);
    }

    private static byte[] CreateBinaryAppInfo(string localizedName)
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write((byte)0);
        writer.Write(0);
        writer.Write((byte)0);
        writer.Write(1);
        writer.Write((byte)0);
        writer.Write(2);
        writer.Write((byte)0);
        writer.Write(3);
        writer.Write((byte)1);
        writer.Write(4);
        WriteNullTerminated(writer, localizedName);
        writer.Write((byte)8);
        writer.Write((byte)1);
        writer.Write(5);
        WriteNullTerminated(writer, "English Game");
        writer.Write((byte)8);
        writer.Write((byte)8);
        writer.Write((byte)8);
        writer.Write((byte)8);
        writer.Flush();
        return stream.ToArray();
    }

    private static void TestEngineProbes()
    {
        string root = NewTempDirectory();
        try
        {
            EngineDetector detector = new();
            string unityDir = Path.Combine(root, "unity");
            WritePe(Path.Combine(unityDir, "Game.exe"), 0x8664);
            File.WriteAllText(Path.Combine(unityDir, "UnityPlayer.dll"), "stub");
            File.WriteAllText(Path.Combine(unityDir, "GameAssembly.dll"), "stub");
            Check(detector.Detect(Path.Combine(unityDir, "Game.exe")) == "Unity IL2CPP", "Unity IL2CPP probe failed");
            File.Delete(Path.Combine(unityDir, "GameAssembly.dll"));
            Check(detector.Detect(Path.Combine(unityDir, "Game.exe")) == "Unity", "Unity probe failed");

            string unrealDir = Path.Combine(root, "unreal", "Game", "Binaries", "Win64");
            string unrealExe = Path.Combine(unrealDir, "Game-Win64-Shipping.exe");
            WritePe(unrealExe, 0x8664);
            Directory.CreateDirectory(Path.Combine(root, "unreal", "Engine", "Binaries"));
            Check(detector.Detect(unrealExe) == "Unreal Engine", "Unreal probe failed");

            string godotDir = Path.Combine(root, "godot");
            string godotExe = Path.Combine(godotDir, "Game.exe");
            WritePe(godotExe, 0x8664);
            File.WriteAllText(Path.Combine(godotDir, "Game.pck"), "stub");
            Check(detector.Detect(godotExe) == "Godot", "Godot probe failed");
            string embeddedGodotExe = Path.Combine(root, "embedded", "Embedded.exe");
            WritePe(embeddedGodotExe, 0x8664);
            using (FileStream file = File.OpenWrite(embeddedGodotExe))
            {
                file.Position = 64 * 1024 - 5;
                file.Write("gOdOt EnGiNe"u8);
            }
            Check(detector.Detect(embeddedGodotExe) == "Godot", "Godot marker spanning two reads was missed");
            WritePe(embeddedGodotExe, 0x8664);
            using (FileStream file = File.OpenWrite(embeddedGodotExe))
            {
                file.Position = 9 * 1024 * 1024;
                file.Write("Godot Engine"u8);
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            Check(detector.Detect(embeddedGodotExe) == "Godot", "Godot marker at the end of a large file was missed");
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(allocated < 1024 * 1024, $"Godot scan allocated {allocated} bytes");

            string unknownExe = Path.Combine(root, "unknown", "Game.exe");
            WritePe(unknownExe, 0x8664);
            Check(detector.Detect(unknownExe) == "未识别", "unknown engine should remain unrecognized");

            string electronDir = Path.Combine(root, "electron");
            string electronExe = Path.Combine(electronDir, "Game.exe");
            WritePe(electronExe, 0x8664);
            Directory.CreateDirectory(Path.Combine(electronDir, "resources"));
            File.WriteAllText(Path.Combine(electronDir, "resources", "app.asar"), "stub");
            Check(detector.Detect(electronExe) == "Electron", "Electron probe failed");

            string javaDir = Path.Combine(root, "java");
            string javaExe = Path.Combine(javaDir, "Game.exe");
            WritePe(javaExe, 0x8664);
            File.WriteAllText(Path.Combine(javaDir, "Game.jar"), "stub");
            Check(detector.Detect(javaExe) == "Java", "Java probe failed");

            string eacDir = Path.Combine(root, "anti-cheat", "eac");
            string eacExe = Path.Combine(eacDir, "Game.exe");
            WritePe(eacExe, 0x8664);
            Directory.CreateDirectory(Path.Combine(eacDir, "EasyAntiCheat"));
            WritePe(Path.Combine(eacDir, "EasyAntiCheat", "EasyAntiCheat_EOS.exe"), 0x8664);
            Check(AntiCheatDetector.Detect(new GameEntry { ExecutablePath = eacExe }) == "EasyAntiCheat",
                "EasyAntiCheat detection failed");

            string battlEyeDir = Path.Combine(root, "anti-cheat", "be");
            string battlEyeExe = Path.Combine(battlEyeDir, "Game.exe");
            WritePe(battlEyeExe, 0x8664);
            WritePe(Path.Combine(battlEyeDir, "BattlEye.exe"), 0x8664);
            Check(AntiCheatDetector.Detect(new GameEntry { ExecutablePath = battlEyeExe }) == "BattlEye",
                "BattlEye detection failed");
            Check(AntiCheatDetector.IconNameFor("EasyAntiCheat") == "easyanticheat" &&
                  AntiCheatDetector.IconNameFor("BattlEye") == "battleye" &&
                  AntiCheatDetector.IconNameFor("nProtect GameGuard") == "anticheat",
                "anti-cheat icon selection failed");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void TestSteamScan()
    {
        string root = NewTempDirectory();
        try
        {
            string steamRoot = Path.Combine(root, "steam");
            string library = Path.Combine(root, "library");
            string steamApps = Path.Combine(library, "steamapps");
            string gameDir = Path.Combine(steamApps, "common", "Test Game");
            Directory.CreateDirectory(Path.Combine(steamRoot, "steamapps"));
            Directory.CreateDirectory(Path.Combine(gameDir, "redist"));
            WritePe(Path.Combine(gameDir, "Test Game.exe"), 0x8664);
            WritePe(Path.Combine(gameDir, "redist", "vcredist.exe"), 0x8664);
            string sharedDir = Path.Combine(steamApps, "common", "Steamworks Shared");
            Directory.CreateDirectory(Path.Combine(sharedDir, "_CommonRedist"));
            WritePe(Path.Combine(sharedDir, "_CommonRedist", "vc_redist.x64.exe"), 0x8664);
            string escapedSteamRoot = steamRoot.Replace(@"\", @"\\", StringComparison.Ordinal);
            string escapedLibrary = library.Replace(@"\", @"\\", StringComparison.Ordinal);
            File.WriteAllText(
                Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf"),
                "\"libraryfolders\"\n{\n  \"0\" { \"path\" \"" + escapedSteamRoot + "\" }\n  \"1\" { \"path\" \"" + escapedLibrary + "\" }\n}\n");
            File.WriteAllText(
                Path.Combine(steamApps, "appmanifest_42.acf"),
                "\"AppState\"\n{\n  \"appid\" \"42\"\n  \"name\" \"Test Game\"\n  \"installdir\" \"Test Game\"\n}\n");
            File.WriteAllText(
                Path.Combine(steamApps, "appmanifest_228980.acf"),
                "\"AppState\"\n{\n  \"appid\" \"228980\"\n  \"name\" \"Steamworks Common Redistributables\"\n  \"installdir\" \"Steamworks Shared\"\n}\n");

            List<string> libraries = SteamScanner.ParseLibraryFolders(steamRoot);
            Check(libraries.Count == 2 &&
                  libraries.Any(path => string.Equals(path, steamRoot, StringComparison.OrdinalIgnoreCase)) &&
                  libraries.Any(path => string.Equals(path, library, StringComparison.OrdinalIgnoreCase)),
                "library path parsing failed");
            List<string> warnings = new();
            List<SteamGameCandidate> games = SteamScanner.ScanLibrary(library, warnings);
            Check(games.Count == 1, "expected one Steam game");
            Check(games.All(game => game.AppId != "228980"), "Steamworks Shared should not be scanned as a game");
            Check(games[0].AppId == "42" && games[0].Name == "Test Game", "Steam manifest fields incorrect");
            Check(string.Equals(Path.GetFileName(games[0].ExecutablePath), "Test Game.exe", StringComparison.OrdinalIgnoreCase),
                "top-level game exe was not selected");
            Check(games[0].DisplayName == "Test Game", "manifest display name fallback missing");
            var scanned = GameLibrary.InspectSteam(games, new EngineDetector());
            GameEntry existing = new() { Id = "steam:42", InstalledVersion = "0.1", InstallDir = "original" };
            GuiState state = new() { Games = [existing] };
            GameLibrary.MergeSteam(state, scanned);
            Check(state.Games.Count == 1 && existing.Name == "Test Game" && existing.Bitness == GameBitness.X64,
                "scan merge did not refresh metadata");
            Check(existing.InstalledVersion == "0.1" && existing.InstallDir == "original",
                "scan merge overwrote installation state");
            Check(SteamLocalMetadata.ShardIndex(1599600) == 0xE0 && SteamLocalMetadata.ShardIndex(3527290) == 0x09,
                "Steam appinfo shard index incorrect");
            Dictionary<string, string> localized = SteamLocalMetadata.ReadLocalizedNames(steamRoot, "schinese", new[] { "42" });
            Check(localized.Count == 0, "missing appinfo cache should not invent a localized name");

            string iconDirectory = Path.Combine(steamRoot, "appcache", "librarycache", "42");
            Directory.CreateDirectory(iconDirectory);
            string iconPath = Path.Combine(iconDirectory, "0123456789abcdef0123456789abcdef01234567.jpg");
            using (Bitmap bitmap = new(32, 32))
            {
                using Graphics graphics = Graphics.FromImage(bitmap);
                graphics.Clear(Color.Black);
                graphics.FillRectangle(Brushes.Red, 8, 8, 16, 16);
                bitmap.Save(iconPath, ImageFormat.Jpeg);
            }
            using (Bitmap bitmap = new(64, 36))
            {
                bitmap.Save(Path.Combine(iconDirectory, "logo.png"), ImageFormat.Png);
            }
            Check(GameIconService.FindSteamIcon(steamRoot, "42") == iconPath, "local Steam icon was not found");
            using (Image? icon = GameIconService.CreateIconImage(steamRoot, "42", games[0].ExecutablePath))
            {
                Check(icon is not null && icon.Width == GameIconService.IconWidth && icon.Height == GameIconService.IconHeight,
                    "local game icon was not composed");
                Check(icon is not null && ((Bitmap)icon).GetPixel(0, 0).A == 0,
                    "black Steam icon background was not made transparent");
            }
            using (Image? icon = GameIconService.CreateIconImage(steamRoot, "42", games[0].ExecutablePath, 48))
            {
                Check(icon is not null && icon.Width == 48 && icon.Height == 48,
                    "DPI-scaled game icon was not composed");
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void TestShardedAppInfoLocalization()
    {
        string root = NewTempDirectory();
        try
        {
            const uint appId = 1599600;
            byte[] appInfo = CreateBinaryAppInfo("边缘世界");
            byte[] stringTable = Encoding.UTF8.GetBytes($"appinfo\0{appId}\0common\0name_localized\0schinese\0name\0");
            string directory = Path.Combine(root, "appcache", "appinfo");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "appinfo_e0.vdf");
            using (BinaryWriter writer = new(File.Create(path), Encoding.UTF8, leaveOpen: false))
            {
                writer.Write(0x0756442Au);
                writer.Write(1u);
                writer.Write(0xE0u);
                writer.Write(0x100u);
                writer.Write(1u);
                writer.Write(16u);
                writer.Write(6u);
                writer.Write((uint)stringTable.Length);
                writer.Write((uint)(20 + appInfo.Length));
                writer.Write(0u);
                writer.Write(0u);
                writer.Write(appId);
                writer.Write(0u);
                writer.Write((uint)(20 + appInfo.Length));
                writer.Write(0u);
                writer.Write(stringTable);
                writer.Write(new byte[20]);
                writer.Write(appInfo);
            }

            Dictionary<string, string> names = SteamLocalMetadata.ReadLocalizedNames(
                root,
                "schinese",
                new[] { appId.ToString() });
            Check(names.TryGetValue(appId.ToString(), out string? name) && name == "边缘世界",
                "sharded appinfo localized name was not read from the index");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void TestLibraryVisibility()
    {
        string root = NewTempDirectory();
        try
        {
            string apps = Path.Combine(root, "steamapps");
            string bin = Directory.CreateDirectory(Path.Combine(apps, "common", "Demo", "bin")).FullName;
            string manifest = Path.Combine(apps, "appmanifest_42.acf");
            GameEntry steam = new()
            {
                Id = "steam:42", Source = GameSource.Steam, SteamAppId = "42",
                ExecutablePath = Path.Combine(bin, "Demo.exe"), PhotonPort = 32123,
            };
            GameEntry manual = new()
            {
                Id = "manual:demo", Source = GameSource.Manual, ExecutablePath = Path.Combine(root, "Manual.exe"),
            };
            GuiState state = new();
            state.Games.AddRange(new[] { steam, manual });
            List<GameEntry> Listed() => GameLibrary.ListedGames(state.Games);

            File.WriteAllText(manifest, "");
            File.WriteAllText(steam.ExecutablePath, "");
            File.WriteAllText(manual.ExecutablePath, "");
            var shared = Directory.CreateDirectory(Path.Combine(apps, "common", "Steamworks Shared", "_CommonRedist", "DotNet")).FullName;
            var runtime = Path.Combine(shared, "ndp48-x86-x64-allos-enu.exe");
            File.WriteAllText(runtime, "");
            File.WriteAllText(Path.Combine(apps, "appmanifest_228980.acf"), "");
            state.Games.Add(new GameEntry { Id = "steam:228980", SteamAppId = "228980", Source = GameSource.Steam,
                Name = "Steamworks 常见可再发行文件", ExecutablePath = runtime });
            state.Games.Add(new GameEntry { Id = "manual:redist", ExecutablePath = runtime, Source = GameSource.Manual });
            state.Games.Add(new GameEntry { Id = "steam:228980", Name = "Cached", ExecutablePath = steam.ExecutablePath });
            Check(SteamScanner.FindGameExecutable(shared, "Shared") == null, "redistributable fallback");
            Check(Listed().SequenceEqual(new[] { steam, manual }), "hide cached redistributables and keep actual games");
            File.Delete(manifest);
            Check(Listed().Single() == manual, "leftover Steam executable kept an uninstalled game visible");
            File.Delete(manual.ExecutablePath);
            File.Delete(steam.ExecutablePath);
            File.WriteAllText(manifest, "");
            Check(Listed().Count == 0, "missing executables should be hidden");

            string installs = Path.Combine(root, "installs");
            steam.InstallDir = ModInstaller.InstallDirectoryFor(installs, steam.Id);
            Check(Listed().Count == 0, "stale install path counted as a mod");
            Directory.CreateDirectory(steam.InstallDir);
            Check(Listed().Single() == steam, "installed mod must remain accessible");
            ModInstaller.Uninstall(steam, installs);
            Check(Listed().Count == 0, "game stayed visible after the mod was removed");
            File.WriteAllText(steam.ExecutablePath, "");
            Check(Listed().Single().PhotonPort == 32123, "reinstalled game lost its saved settings");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void TestLibraryQuery()
    {
        GameEntry alpha = new()
        {
            Id = "steam:10",
            Name = "Alpha",
            Source = GameSource.Steam,
            SteamAppId = "10",
            EngineName = "Unity",
            ExecutablePath = @"C:\Games\Alpha\Alpha.exe",
        };
        GameEntry beta = new()
        {
            Id = "manual:beta",
            Name = "Beta",
            Source = GameSource.Manual,
            EngineName = "Godot",
            ExecutablePath = @"D:\Library\Beta.exe",
        };
        GameEntry gamma = new()
        {
            Id = "steam:30",
            Name = "Gamma",
            Bitness = GameBitness.X64,
            Source = GameSource.Steam,
            SteamAppId = "30",
            EngineName = "Unreal Engine",
            ExecutablePath = @"C:\Games\Gamma\Gamma.exe",
            InstallDir = @"C:\SteamLanBridge\Gamma",
            InstalledVersion = ModVersioning.Current,
        };
        GameEntry[] games = { beta, gamma, alpha };

        Check(GameLibraryQuery.Apply(games, "alpha", GameSortField.Name, false).Select(game => game.Id).SequenceEqual(new[] { alpha.Id }),
            "name search failed");
        Check(GameLibraryQuery.Apply(games, "10", GameSortField.Name, false).Select(game => game.Id).SequenceEqual(new[] { alpha.Id }),
            "AppID search failed");
        Check(GameLibraryQuery.Apply(games, "godot", GameSortField.Name, false).Select(game => game.Id).SequenceEqual(new[] { beta.Id }),
            "engine search failed");
        Check(GameLibraryQuery.Apply(games, "", GameSortField.Name, false).Select(game => game.Id).SequenceEqual(new[] { alpha.Id, beta.Id, gamma.Id }),
            "ascending name sort failed");
        Check(GameLibraryQuery.Apply(games, "", GameSortField.Name, true).First().Id == gamma.Id,
            "descending name sort failed");
        Check(GameLibraryQuery.Apply(games, "", GameSortField.Engine, false).First().Id == beta.Id,
            "engine sort failed");
        Check(GameLibraryQuery.GroupName(alpha, GameGroupField.Source) == "Steam" &&
              GameLibraryQuery.GroupName(beta, GameGroupField.Source) == I18n.Get("Imported"),
            "source grouping failed");
        Check(GameLibraryQuery.GroupName(beta, GameGroupField.Engine) == "Godot" &&
              GameLibraryQuery.GroupName(gamma, GameGroupField.InstallStatus) == I18n.Get("Installed"),
            "engine or install status grouping failed");
        Check(GameLibraryQuery.EngineIconName("Unity IL2CPP") == "unity" &&
              GameLibraryQuery.EngineIconName("Unreal Engine") == "unreal" &&
              GameLibraryQuery.EngineIconName("Godot") == "godot" &&
              GameLibraryQuery.EngineIconName("Java") == "java" &&
              GameLibraryQuery.EngineIconName("Electron") == "chrome" &&
              GameLibraryQuery.EngineIconName("未识别").Length == 0,
            "real engine icon selection failed");
        Check(GameLibraryQuery.SourceIconName(GameSource.Steam) == "steam" &&
              GameLibraryQuery.SourceIconName(GameSource.Manual) == "import" &&
              GameLibraryQuery.SourceIconName(GameSource.Epic) == "epic" &&
              GameLibraryQuery.SourceIconName(GameSource.Uplay) == "uplay",
            "game source icon selection failed");
        Check(GameLibraryQuery.GroupName(gamma, GameGroupField.InstallStatus) == I18n.Get("Installed") &&
              GameLibraryQuery.GroupName(alpha, GameGroupField.InstallStatus) == I18n.Get("NotInstalled"),
            "installed or uninstalled grouping failed");
        gamma.InstalledVersion = "0.0.1";
        Check(GameLibraryQuery.GroupName(gamma, GameGroupField.InstallStatus) == I18n.Get("UpdateAvailable"),
            "update-available grouping failed");
    }

    private static void TestDpiScaling()
    {
        foreach (int dpi in new[] { 96, 120, 144, 192 })
        {
            Check(DpiScale.Dip(dpi, 36) == 36 * dpi / 96, $"toolbar height at {dpi} DPI");
        }
        var window = new Size(850, 520);
        Check(DpiScale.Fit(144, window, new Size(1920, 1080)) == new Size(1275, 780), "scaled window size");
        Check(DpiScale.Fit(144, window, new Size(1366, 728)) == new Size(1275, 728), "height limited by taskbar");
        Check(DpiScale.Fit(192, window, new Size(1280, 720)) == new Size(1280, 720), "fit small work area");
        Check(DpiScale.Dip(0, 36) == 36, "unknown window DPI should use 96 DPI");
        Check(DpiScale.For(96, 18) == 14, "75% interface scaling failed at 96 DPI");
        Check(DpiScale.For(144, 18) == 20, "75% interface scaling failed at 144 DPI");
        Check(DpiScale.For(192, 24) == 36, "75% interface scaling failed at 192 DPI");
        Check(DpiScale.For(120, 18) == 17, "DPI rounding failed");
        Check(DpiScale.For(0, 16) == 12, "unknown DPI should use 96 DPI");
        using (Image? icon = GameIconService.CreateIconImage(null, null, string.Empty, 48))
        {
            Check(icon is null, "missing icon should remain empty at scaled size");
        }
        using (Bitmap icon = (Bitmap)UiIcons.Load("memory", 24))
        {
            Check(icon.Width == 24 && icon.Height == 24, "downloaded UI icon was not scaled");
            Check(icon.GetPixel(0, 0).A == 0, "UI icon should have a transparent background");
        }
    }

    private static void TestGameIcons()
    {
        string[] names =
        [
            GameLibraryQuery.EngineIconName("Electron"),
            GameLibraryQuery.EngineIconName("Java"),
            AntiCheatDetector.IconNameFor("EasyAntiCheat"),
            AntiCheatDetector.IconNameFor("BattlEye"),
            AntiCheatDetector.IconNameFor("Riot Vanguard"),
            AntiCheatDetector.IconNameFor("PunkBuster"),
        ];
        foreach (string name in names)
        {
            Check(File.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", name + ".png")),
                $"missing packaged icon: {name}");
            foreach (int size in new[] { DpiScale.For(96, 16), DpiScale.For(96, 18) })
            {
                using Bitmap icon = UiIcons.TryLoad(name, size) as Bitmap ??
                    throw new InvalidOperationException($"cannot load icon: {name}");
                Check(icon.Width == size && icon.Height == size, $"incorrect icon size: {name}");
                Check(Enumerable.Range(0, size * size).Any(i => icon.GetPixel(i % size, i / size).A > 128),
                    $"empty icon: {name}");
            }
        }
    }

    private static void TestUnavailableRowIcons()
    {
        int size = DpiScale.For(96, 16);
        Check(UiIcons.TryLoad(GameLibraryQuery.EngineIconName("未识别"), size) is null,
            "unrecognized engines must not reserve an icon");
        Check(UiIcons.TryLoad("unregistered-engine", size) is null,
            "an unregistered icon should not interrupt row drawing");
        string name = GameLibraryQuery.EngineIconName("Electron");
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", name + ".png");
        using (FileStream locked = new(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Check(UiIcons.TryLoad(name, size) is null, "unreadable icons should be skipped");
        }
        using Image? restored = UiIcons.TryLoad(name, size);
        Check(restored is not null, "icon should load again after the file is released");
    }

    private static void TestModVersioning()
    {
        GameEntry game = new() { Bitness = GameBitness.X64, InstallDir = @"C:\SteamLanBridge\Game" };
        Check(ModVersioning.Current.Length > 0, "package version missing");
        Check(ModVersioning.Installed(game) == I18n.Get("Unknown"), "legacy install should have an unknown version");
        Check(ModVersioning.IsUpgradeAvailable(game), "unknown installed version should offer an upgrade");
        game.InstalledVersion = ModVersioning.Current;
        Check(!ModVersioning.IsUpgradeAvailable(game), "current version should not offer an upgrade");
        game.InstalledVersion = "0.0.1";
        Check(ModVersioning.IsUpgradeAvailable(game), "older installed version should offer an upgrade");
        game.InstalledVersion = "999.0.0";
        Check(!ModVersioning.IsUpgradeAvailable(game), "newer installed version should not offer a downgrade");
    }

    private static void TestInstallAndUninstall()
    {
        string root = NewTempDirectory();
        try
        {
            string payloadRoot = Path.Combine(root, "payload");
            {
                const string arch = "x64";
                string directory = Path.Combine(payloadRoot, arch);
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, ModInstaller.DllFileName), arch + " dll");
                File.WriteAllText(Path.Combine(directory, ModInstaller.LauncherFileName), arch + " launcher");
                File.WriteAllText(Path.Combine(directory, ModInstaller.ProxyFileName), arch + " proxy");
            }
            string installsRoot = Path.Combine(root, "installs");
            string exePath = Path.Combine(root, "Test Game.exe");
            WritePe(exePath, 0x8664);
            GameEntry game = new()
            {
                Id = "steam:42",
                Name = "Test Game",
                Source = GameSource.Steam,
                ExecutablePath = exePath,
                Bitness = GameBitness.X64,
                EngineName = "未识别",
            };

            ModInstaller.Install(game, payloadRoot, installsRoot);
            Check(game.IsInstalled, "install did not update game state");
            Check(game.InstallArch == "x64", "install arch should be x64");
            Check(game.InstalledVersion == ModVersioning.Current, "installed module version was not recorded");
            Check(File.Exists(game.ConfigPath), "install did not generate the runtime config for auto injection");
            Check(!game.ConfigPath.StartsWith(Path.GetFullPath(installsRoot), StringComparison.OrdinalIgnoreCase) ||
                  game.ConfigPath.StartsWith(Path.Combine(Path.GetFullPath(installsRoot), "runtime"), StringComparison.OrdinalIgnoreCase),
                "runtime config should live outside the install payload");
            Check(File.Exists(game.LauncherPath), "launcher was not installed");
            string installDir = game.InstallDir!;
            Check(ModInstaller.IsAutoInjectReady(game), "auto injection was not installed");
            string pointer = File.ReadAllText(ModInstaller.AutoInjectPointerPath(game));
            Check(pointer.Contains("SLB_AUTO_V1", StringComparison.Ordinal) &&
                  pointer.Contains(Path.Combine(installDir, ModInstaller.DllFileName), StringComparison.Ordinal) &&
                  pointer.Contains(game.ConfigPath, StringComparison.Ordinal) &&
                  pointer.Contains("EXE=Test Game.exe", StringComparison.Ordinal),
                "auto injection pointer does not reference the installed module, config and game executable");

            ModInstaller.PrepareRuntimeConfig(game);
            Check(File.Exists(game.ConfigPath), "runtime config was not generated");
            BridgeSettings prepared = BridgeConfigFile.Load(game.ConfigPath);
            Check(prepared.Role == "host" && prepared.SteamEnabled && prepared.SteamPromptOnJoin, "runtime config must force host/P2P settings");
            Check(prepared.ListenHost == "0.0.0.0" && prepared.ListenPort == 30001, "runtime config defaults incorrect");
            Check(prepared.StatusFile == Path.Combine(installDir, "slb_status.txt"), "status path should stay in install directory");
            Check(prepared.UiMode == "popup", "non-Unity/non-Unreal runtime config should use external popups");

            GameEntry other = new()
            {
                Id = "steam:43", ExecutablePath = exePath, Bitness = GameBitness.X64,
                InstallDir = ModInstaller.InstallDirectoryFor(installsRoot, "steam:43"),
            };
            Check(!ModInstaller.IsAutoInjectReady(other), "another game claimed the same installation");
            bool conflict = false;
            try { ModInstaller.Install(other, payloadRoot, installsRoot); }
            catch (InvalidOperationException) { conflict = true; }
            Check(conflict && File.ReadAllText(ModInstaller.AutoInjectPointerPath(game)) == pointer,
                "conflicting install replaced another game's pointer");
            ModInstaller.Uninstall(other, installsRoot);
            Check(ModInstaller.IsAutoInjectReady(game), "another game removed this game's proxy");
            other.InstallDir = installDir;
            bool wrongGameRefused = false;
            try { ModInstaller.Uninstall(other, installsRoot); }
            catch (InvalidOperationException) { wrongGameRefused = true; }
            Check(wrongGameRefused && File.Exists(game.LauncherPath), "uninstall accepted another game's directory");

            ModInstaller.Uninstall(game, installsRoot);
            Check(!game.IsInstalled, "uninstall did not clear state");
            Check(game.InstalledVersion is null, "uninstall did not clear the installed version");
            Check(!Directory.Exists(installDir), "uninstall left install directory behind");
            Check(!ModInstaller.IsAutoInjectReady(game), "uninstall left auto injection files behind");
            Check(!File.Exists(Path.Combine(root, ModInstaller.ProxyFileName)), "uninstall left version.dll behind");

            game.InstallDir = root;
            bool refused = false;
            try
            {
                ModInstaller.Uninstall(game, installsRoot);
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }
            Check(refused, "uninstall outside the managed root should be refused");
            Check(Directory.Exists(root), "safety check deleted an unrelated directory");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void TestFailedUninstall()
    {
        string root = NewTempDirectory();
        try
        {
            string payload = Path.Combine(root, "payload");
            string arch = Directory.CreateDirectory(Path.Combine(payload, "x64")).FullName;
            string installs = Path.Combine(root, "installs");
            string exe = Path.Combine(root, "Game.exe");
            WritePe(exe, 0x8664);
            GameEntry game = new() { Id = "steam:44", ExecutablePath = exe, Bitness = GameBitness.X64 };
            string dll = Path.Combine(arch, ModInstaller.DllFileName);
            File.WriteAllText(dll, "original");
            File.WriteAllText(Path.Combine(arch, ModInstaller.LauncherFileName), "launcher");
            File.WriteAllText(Path.Combine(arch, ModInstaller.ProxyFileName), "proxy");
            ModInstaller.Install(game, payload, installs);
            string config = game.ConfigPath;
            bool failed = false;
            using (FileStream locked = File.OpenRead(game.LauncherPath))
            {
                try { ModInstaller.Uninstall(game, installs); }
                catch (IOException) { failed = true; }
            }
            Check(failed && game.IsInstalled && ModInstaller.IsAutoInjectReady(game),
                "failed uninstall should restore removed files and keep the installation");
            ModInstaller.Uninstall(game, installs);
            Check(File.Exists(config) && !Directory.EnumerateFiles(root, "*.bak", SearchOption.AllDirectories).Any(),
                "successful retry lost the config or left backups behind");
        }
        finally { Directory.Delete(root, true); }
    }

    private static void TestLoaderInstall()
    {
        string root = NewTempDirectory();
        try
        {
            string payloadRoot = Path.Combine(root, "payload");
            {
                const string arch = "x64";
                string directory = Path.Combine(payloadRoot, arch);
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, ModInstaller.DllFileName), arch + " dll");
                File.WriteAllText(Path.Combine(directory, ModInstaller.LauncherFileName), arch + " launcher");
                File.WriteAllText(Path.Combine(directory, ModInstaller.ProxyFileName), arch + " proxy");
                string loaderDirectory = Path.Combine(directory, "loaders");
                Directory.CreateDirectory(loaderDirectory);
                File.WriteAllText(Path.Combine(loaderDirectory, ModInstaller.BepInExPluginFileName), "bepinex plugin");
                File.WriteAllText(Path.Combine(loaderDirectory, ModInstaller.MelonLoaderPluginFileName), "melon plugin");
                string ueDirectory = Path.Combine(loaderDirectory, "ue4ss", "SteamLanBridge", "Scripts");
                Directory.CreateDirectory(ueDirectory);
                File.WriteAllText(Path.Combine(ueDirectory, "main.lua"), "return true");
                File.WriteAllText(Path.Combine(ueDirectory, "..", "enabled.txt"), string.Empty);
            }

            string gameDirectory = Path.Combine(root, "BepInEx Game");
            Directory.CreateDirectory(Path.Combine(gameDirectory, "BepInEx", "core"));
            File.WriteAllText(Path.Combine(gameDirectory, "BepInEx", "core", "BepInEx.dll"), "fake core");
            string exePath = Path.Combine(gameDirectory, "Game.exe");
            WritePe(exePath, 0x8664);
            GameEntry game = new()
            {
                Id = "steam:100",
                Name = "Unity Loader Game",
                Source = GameSource.Steam,
                ExecutablePath = exePath,
                Bitness = GameBitness.X64,
                EngineName = "Unity",
            };
            string installsRoot = Path.Combine(root, "installs");
            ModInstaller.Install(game, payloadRoot, installsRoot);
            Check(game.LoaderName == "BepInEx 5", "BepInEx 5 was not detected for installation");
            Check(!File.Exists(Path.Combine(gameDirectory, ModInstaller.ProxyFileName)),
                "loader install should not write version.dll");
            string pluginDirectory = Path.Combine(gameDirectory, "BepInEx", "plugins", "SteamLanBridge");
            Check(File.Exists(Path.Combine(pluginDirectory, ModInstaller.BepInExPluginFileName)),
                "BepInEx plugin was not installed");
            Check(File.Exists(Path.Combine(pluginDirectory, ModInstaller.DllFileName)),
                "native DLL was not copied next to the BepInEx plugin");
            Check(File.Exists(Path.Combine(pluginDirectory, ModInstaller.AutoInjectPointerFileName)),
                "loader install pointer missing");
            Check(ModInstaller.IsLoaderFormReady(game), "loader install was not recognized");
            Check(!ModInstaller.IsAutoInjectReady(game), "loader install should not be treated as version.dll install");
            BridgeSettings settings = BridgeConfigFile.Load(game.ConfigPath);
            Check(settings.UiMode == "overlay", "Unity loader game should use the in-game overlay UI");

            string notes = Path.Combine(pluginDirectory, "notes.txt");
            File.WriteAllText(notes, "user file");
            Directory.CreateDirectory(Path.Combine(gameDirectory, "MelonLoader"));
            File.WriteAllText(Path.Combine(gameDirectory, "MelonLoader", "MelonLoader.dll"), "fake");
            string proxyPath = ModInstaller.AutoInjectProxyPath(game);
            Check(ModInstaller.Methods(game).Count == 3, "available installation methods");
            File.WriteAllText(proxyPath, "another mod");
            Check(!ModInstaller.Methods(game).ContainsKey(ModLoaderKind.None), "foreign version.dll offered");
            try {
                ModInstaller.SwitchMethod(game, ModLoaderKind.None, payloadRoot);
                throw new Exception("occupied proxy overwritten");
            } catch (InvalidOperationException) { }
            Check(File.ReadAllText(proxyPath) == "another mod" && ModInstaller.IsLoaderFormReady(game), "switch conflict");
            File.Delete(proxyPath);
            string melonPath = Path.Combine(gameDirectory, "Mods", "SteamLanBridge", ModInstaller.MelonLoaderPluginFileName);
            ModInstaller.SwitchMethod(game, ModLoaderKind.MelonLoader, payloadRoot);
            Check(File.Exists(melonPath) && ModInstaller.IsLoaderFormReady(game) &&
                !File.Exists(Path.Combine(pluginDirectory, ModInstaller.BepInExPluginFileName)), "BepInEx to MelonLoader");
            ModInstaller.Install(game, payloadRoot, installsRoot);
            Check(game.LoaderName == "MelonLoader" && ModInstaller.IsLoaderFormReady(game), "persist chosen method on upgrade");
            ModInstaller.SwitchMethod(game, ModLoaderKind.None, payloadRoot);
            Check(!File.Exists(melonPath) && ModInstaller.IsAutoInjectReady(game), "MelonLoader to default method");
            ModInstaller.SwitchMethod(game, ModLoaderKind.BepInEx5, payloadRoot);
            Check(!File.Exists(proxyPath) && ModInstaller.IsLoaderFormReady(game), "restore BepInEx");
            File.Delete(exePath);
            ModInstaller.Uninstall(game, installsRoot);
            Check(File.Exists(notes), "uninstall deleted an unrelated loader file");
            Check(!File.Exists(Path.Combine(pluginDirectory, ModInstaller.BepInExPluginFileName)),
                "uninstall left the loader plugin behind");
            Check(Directory.Exists(Path.Combine(gameDirectory, "BepInEx")), "uninstall removed the loader itself");
            Check(game.LoaderName.Length == 0, "uninstall did not clear loader name");

            string melonDirectory = Path.Combine(root, "melon");
            Directory.CreateDirectory(Path.Combine(melonDirectory, "MelonLoader"));
            File.WriteAllText(Path.Combine(melonDirectory, "MelonLoader", "MelonLoader.dll"), "fake");
            ModLoaderInfo? melon = ModLoaderDetector.Detect(Path.Combine(melonDirectory, "Game.exe"));
            Check(melon?.Kind == ModLoaderKind.MelonLoader, "MelonLoader detection failed");

            string ueDirectoryRoot = Path.Combine(root, "ue");
            Directory.CreateDirectory(Path.Combine(ueDirectoryRoot, "ue4ss", "Mods"));
            ModLoaderInfo? ue = ModLoaderDetector.Detect(Path.Combine(ueDirectoryRoot, "Game.exe"));
            Check(ue?.Kind == ModLoaderKind.UE4SS, "UE4SS detection failed");
            game.ExecutablePath = Path.Combine(ueDirectoryRoot, "Game.exe");
            WritePe(game.ExecutablePath, 0x8664);
            ModInstaller.Install(game, payloadRoot, installsRoot);
            Check(ModInstaller.IsLoaderFormReady(game), "UE4SS files were not installed");
            ModInstaller.Uninstall(game, installsRoot);
            Check(!Directory.Exists(ue!.PluginDirectory), "empty UE4SS plugin directory was left behind");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void TestStateRoundTrip()
    {
        string root = NewTempDirectory();
        try
        {
            string path = Path.Combine(root, "state.json");
            StateStore store = new(path);
            GuiState state = new();
            state.Games.Add(new GameEntry
            {
                Id = "steam:10",
                Name = "State Game",
                Source = GameSource.Steam,
                SteamAppId = "10",
                ExecutablePath = Path.Combine(root, "Game.exe"),
                Bitness = GameBitness.X64,
                EngineName = "Unity",
                InstalledVersion = "0.21.4",
            });
            store.Save(state);
            GuiState loaded = store.Load(out string? error);
            Check(error is null, "state load reported an error");
            Check(loaded.Games.Count == 1 && loaded.Games[0].Name == "State Game", "state round-trip failed");
            Check(loaded.Games[0].Bitness == GameBitness.X64, "state bitness was not preserved");
            Check(loaded.Games[0].InstalledVersion == "0.21.4", "installed version was not preserved");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void TestConfigRoundTrip()
    {
        string root = NewTempDirectory();
        try
        {
            string path = Path.Combine(root, "slb_config.ini");
            BridgeSettings initial = BridgeSettings.CreateDefault();
            Check(initial.SteamEnabled && initial.SteamPromptOnJoin, "Steam takeover and join prompt should default on");
            initial.LastJoinHost = "last.example.com";
            initial.LastJoinPort = 30001;
            initial.UiMode = "overlay";
            BridgeConfigFile.Save(path, initial);
            BridgeSettings loaded = BridgeConfigFile.Load(path);
            Check(loaded.Role == "host" && loaded.SteamEnabled, "default config did not round-trip");
            Check(loaded.ListenPort == 30001 && loaded.ListenHost == "0.0.0.0", "host ports changed in round-trip");
            Check(loaded.LastJoinHost == "last.example.com" && loaded.LastJoinPort == 30001, "last join target did not round-trip");
            Check(loaded.UiMode == "overlay", "ui mode did not round-trip");

            File.AppendAllText(path, "\n[tcp]\nlisten_port=31002\ntarget_host=localhost\ntarget_port=27015\n[udp]\nenabled=true\n");
            loaded = BridgeConfigFile.Load(path);
            BridgeConfigFile.Save(path, loaded);
            string saved = File.ReadAllText(path);
            Check(loaded.ListenPort == 31002 && !saved.Contains("[udp]") && !saved.Contains("target_"), "legacy forwarding settings persisted");

            loaded.Role = "join";
            loaded.SteamPromptOnJoin = false;
            BridgeConfigFile.Save(path, loaded);
            BridgeSettings reloaded = BridgeConfigFile.Load(path);
            Check(reloaded.Role == "join" && !reloaded.SteamPromptOnJoin && reloaded.LastJoinHost == "last.example.com" &&
                  reloaded.LastJoinPort == 30001 && !File.ReadAllText(path).Contains("[tcp]"), "fixed P2P join config did not persist");

            BridgeSettings promptJoin = BridgeSettings.CreateDefault();
            promptJoin.Role = "join";
            promptJoin.DetectEnabled = false;
            Check(BridgeConfigFile.Validate(promptJoin).Count == 0, "prompt-only join config should be valid");
            BridgeConfigFile.Save(path, promptJoin);
            BridgeSettings blankReloaded = BridgeConfigFile.Load(path);
            Check(blankReloaded.LastJoinHost == string.Empty && blankReloaded.LastJoinPort == 0, "join target should stay empty");
            promptJoin.SteamEnabled = false;
            Check(BridgeConfigFile.Validate(promptJoin).Count > 0, "a completely inactive configuration must be rejected");

            initial.LogFile = Path.Combine(root, "my #1 game", "slb.log");
            initial.StatusFile = Path.Combine(root, "test ; game", "status.txt");
            BridgeConfigFile.Save(path, initial);
            loaded = BridgeConfigFile.Load(path);
            Check(loaded.LogFile == initial.LogFile && loaded.StatusFile == initial.StatusFile, "paths truncated at comment markers");

            BridgeSettings invalid = BridgeSettings.CreateDefault();
            invalid.Role = "join";
            invalid.SteamPromptOnJoin = false;
            Check(BridgeConfigFile.Validate(invalid).Count > 0, "empty join target should be rejected");
            invalid = BridgeSettings.CreateDefault();
            invalid.ListenPort = 70000;
            invalid.SteamEnabled = true;
            Check(BridgeConfigFile.Validate(invalid).Count > 0, "bad listen port should be rejected");
            invalid.Role = "join";
            invalid.SteamPromptOnJoin = true;
            Check(BridgeConfigFile.Validate(invalid).Count == 0, "join prompt mode should work without TCP");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void TestBridgeStatusReader()
    {
        string root = NewTempDirectory();
        try
        {
            string path = Path.Combine(root, "slb_status.txt");
            File.WriteAllText(path, "SteamLanBridge 0.22.4\npid=1234\ntcp.active_connections=2\nudp.active_sessions=1\nsteam.adapter.connections=3\ntcp.bytes_forwarded=10\n");
            BridgeActivitySnapshot active = BridgeStatusReader.Read(path);
            Check(active.SteamAdapterConnections == 3 && active.Pid == 1234, "status fields were not parsed");
            Check(active.Version == "0.22.4", "status version was not parsed");
            Check(active.IsActive, "active status summary incorrect");
            Check(active.Describe().Contains(I18n.Format("SteamConnections", 3), StringComparison.Ordinal), "adapter connection summary incorrect");
            File.WriteAllText(path, "pid=1234\ntcp.active_connections=0\nudp.active_sessions=0\nsteam.adapter.connections=1\n");
            BridgeActivitySnapshot adapterOnly = BridgeStatusReader.Read(path);
            Check(adapterOnly.IsActive, "adapter-only status should be active");
            File.WriteAllText(path, "pid=1234\ntcp.active_connections=1\nudp.active_sessions=2\n");
            BridgeActivitySnapshot idle = BridgeStatusReader.Read(path);
            Check(!idle.IsActive, "idle status should not be active");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
