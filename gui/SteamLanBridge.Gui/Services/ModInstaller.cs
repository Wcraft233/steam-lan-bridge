using System.Diagnostics;
using System.Text;

namespace SteamLanBridge.Gui;

public readonly record struct LaunchOptions(bool Diagnostics = false, bool SkipCompatibility = false,
    GameProfile? Imported = null)
{
    public GameProfile? Profile(GameEntry game)
    {
        if (SkipCompatibility) return null;
        if (Imported is not { HasSolution: true }) return Compatibility.Current.Match(game);
        return Imported.RequirementError(game.IsInstalled ? game.InstalledVersion ?? "" : null) == null ? Imported : null;
    }
}

public static partial class ModInstaller
{
    public const string DllFileName = "SteamLanBridge.dll";
    public const string LauncherFileName = "slb_launch.exe";
    public const string ProxyFileName = "version.dll";
    public const string AutoInjectPointerFileName = "slb_auto.txt";
    public const string BepInExPluginFileName = "SteamLanBridge.BepInEx5.dll";
    public const string MelonLoaderPluginFileName = "SteamLanBridge.MelonLoader.dll";
    private const string AutoInjectMarker = "SLB_AUTO_V1";

    private static string SafeGameId(string gameId)
    {
        string safe = new(gameId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return string.IsNullOrWhiteSpace(safe) ? "game" : safe;
    }

    public static string InstallDirectoryFor(string installsRoot, string gameId) =>
        Path.GetFullPath(Path.Combine(installsRoot, SafeGameId(gameId)));

    public static string PayloadArch(GameBitness bitness) => bitness switch
    {
        GameBitness.X64 => "x64",
        GameBitness.X86 => "x86",
        _ => string.Empty,
    };

    public static string RuntimeConfigFileNameFor(string gameId) => SafeGameId(gameId) + ".ini";

    public static string AutoInjectProxyPath(GameEntry game) =>
        string.IsNullOrWhiteSpace(game.ExecutablePath)
            ? string.Empty
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(game.ExecutablePath))!, ProxyFileName);

    public static string AutoInjectPointerPath(GameEntry game) =>
        string.IsNullOrWhiteSpace(game.ExecutablePath)
            ? string.Empty
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(game.ExecutablePath))!, AutoInjectPointerFileName);

    public static void PrepareRuntimeConfig(GameEntry game, LaunchOptions options = default, bool installing = false)
    {
        if (!game.IsInstalled || string.IsNullOrWhiteSpace(game.InstallDir))
        {
            throw new InvalidOperationException(I18n.Get("InstallFirst"));
        }
        BridgeSettings settings = BridgeConfigFile.Load(game.ConfigPath);
        settings.Role = "host";
        GameProfile? profile = installing ? Compatibility.Current.Match(game, forInstall: true) : options.Profile(game);
        // Games can ship several SDKs. Detecting a library alone must not change an existing tunnel.
        bool photon = profile is { Transport: "PhotonPUN" } && game.LoaderName == "BepInEx 5" &&
            (!profile.DetectedLocally || game.PhotonDirect);
        if (profile is { Transport: "PhotonPUN" } && game.LoaderName == "BepInEx 5" &&
            ((profile.DetectedLocally && (game.PhotonDirect || options.Diagnostics)) || options.Imported != null))
            EnsurePhotonPlugin(game);
        settings.DiagnosticMode = options.Diagnostics;
        settings.SkipCompatibility = options.SkipCompatibility;
        settings.RoleTriggers = options.Diagnostics ? null : profile?.RoleTriggers;
        settings.SteamEnabled = !options.Diagnostics && !photon;
        settings.PhotonDirect = photon && game.PhotonDirect && !options.Diagnostics;
        settings.PhotonAddress = game.PhotonAddress;
        settings.PhotonPort = game.PhotonPort;
        settings.PhotonPairEvent = game.PhotonPairEvent;
        if (!settings.SteamEnabled) settings.DetectEnabled = true;
        if (options.SkipCompatibility) settings.DetectIntervalMs = 1000;
        else if (profile != null) settings.DetectIntervalMs = profile.IntervalMs;
        if (options.Diagnostics) settings.LogLevel = "info";
        settings.SteamPromptOnJoin = true;
        if (string.IsNullOrWhiteSpace(settings.ListenHost)) settings.ListenHost = "0.0.0.0";
        settings.UiMode = game.EngineName.StartsWith("Unity", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(game.EngineName, "Unreal Engine", StringComparison.OrdinalIgnoreCase)
            ? "overlay"
            : "popup";
        if (profile is { Ui: "popup" or "overlay" }) settings.UiMode = profile.Ui;
        if (photon || options.Diagnostics) settings.UiMode = "popup";
        settings.LogFile = Path.Combine(game.InstallDir!, "slb.log");
        settings.StatusFile = Path.Combine(game.InstallDir!, "slb_status.txt");
        if (options == default) {
            if (File.Exists(game.LaunchConfigPath)) File.Delete(game.LaunchConfigPath);
            BridgeConfigFile.Save(game.ConfigPath, settings);
        } else {
            BridgeConfigFile.Save(game.LaunchConfigPath, settings);
        }
    }

    public static void Install(GameEntry game, string payloadRoot, string installsRoot, ModLoaderKind? method = null)
    {
        if (!game.IsAvailable) throw new InvalidOperationException(I18n.Get("AddAgain"));
        string arch = PayloadArch(game.Bitness);
        if (arch.Length == 0 || PeInspector.Inspect(game.ExecutablePath) != game.Bitness)
            throw new InvalidOperationException(I18n.Get("ArchSupport"));

        string sourceDirectory = Path.Combine(payloadRoot, arch);
        string dllSource = Path.Combine(sourceDirectory, DllFileName);
        string launcherSource = Path.Combine(sourceDirectory, LauncherFileName);
        string proxySource = Path.Combine(sourceDirectory, ProxyFileName);
        if (!File.Exists(dllSource) || !File.Exists(launcherSource))
        {
            throw new FileNotFoundException(I18n.Format("MissingPayload", arch));
        }

        if (game.IsInstalled && !string.IsNullOrEmpty(game.LoaderName)) method ??= InstalledMethod(game);
        ModLoaderInfo? loader = method.HasValue ? ResolveMethod(game, method.Value) : ModLoaderDetector.Detect(game);
        var profile = Compatibility.Current.Match(game, forInstall: true);
        bool photonGame = profile?.Transport == "PhotonPUN";
        if (photonGame && (game.PhotonDirect || !profile!.DetectedLocally) && method == null && loader?.Kind != ModLoaderKind.BepInEx5)
            throw new InvalidOperationException(I18n.Get("NeedBep"));
        if (loader is not null)
        {
            if (!LoaderPayloadExists(loader, sourceDirectory))
            {
                throw new FileNotFoundException(I18n.Format("MissingPayload", loader.Name));
            }
        }
        else if (!File.Exists(proxySource))
        {
            throw new FileNotFoundException(I18n.Format("MissingProxy", ProxyFileName));
        }

        string installDirectory = InstallDirectoryFor(installsRoot, game.Id);
        string pointer = AutoInjectPointerPath(game);
        string proxy = AutoInjectProxyPath(game);
        bool ownsProxy = IsOurAutoInjectPointer(pointer, installDirectory);
        if (loader is null && !ownsProxy && (File.Exists(proxy) || File.Exists(pointer)))
            throw new InvalidOperationException(I18n.Get("ProxyConflict"));
        if (loader is not null &&
            !IsOurAutoInjectPointer(Path.Combine(loader.PluginDirectory, AutoInjectPointerFileName), installDirectory) &&
            LoaderFiles(loader.Kind).Append(PhotonCompiler.Plugin).Append(DllFileName).Append(AutoInjectPointerFileName)
                .Any(name => File.Exists(Path.Combine(loader.PluginDirectory, name))))
            throw new InvalidOperationException(I18n.Get("LoaderConflict"));

        string installsFull = Path.GetFullPath(installsRoot);
        string staging = installDirectory + ".installing";
        bool moved = false;
        try
        {
            Directory.CreateDirectory(installsFull);
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);
            if (photonGame && loader?.Kind == ModLoaderKind.BepInEx5 && (!profile!.DetectedLocally || game.PhotonDirect))
                PhotonCompiler.Build(game, Path.Combine(LoaderSource(loader!, sourceDirectory), BepInExPluginFileName), staging);
            File.Copy(dllSource, Path.Combine(staging, DllFileName), true);
            File.Copy(launcherSource, Path.Combine(staging, LauncherFileName), true);

            if (loader?.Kind == ModLoaderKind.BepInEx5 &&
                IsOurAutoInjectPointer(Path.Combine(loader.PluginDirectory, AutoInjectPointerFileName), installDirectory))
            {
                // Remove only matching, previously installed optional modules on migration.
                foreach (string file in new[] { PhotonCompiler.LegacyPlugin, PhotonCompiler.Plugin })
                    if (File.Exists(Path.Combine(installDirectory, file)) && !File.Exists(Path.Combine(staging, file)))
                        File.Delete(Path.Combine(loader.PluginDirectory, file));
            }
            if (Directory.Exists(installDirectory)) Directory.Delete(installDirectory, true);
            Directory.Move(staging, installDirectory);
            moved = true;

            game.InstallDir = installDirectory;
            game.InstalledAtUtc = DateTimeOffset.UtcNow;
            game.InstallArch = arch;
            game.LoaderName = loader?.Name ?? ProxyFileName;
            PrepareRuntimeConfig(game, installing: true);

            if (loader is not null)
            {
                InstallLoaderPlugin(game, loader, sourceDirectory);
                if (ownsProxy)
                {
                    File.Delete(proxy);
                    File.Delete(pointer);
                }
            }
            else
            {
                InstallVersionProxy(game, sourceDirectory);
            }
            game.InstalledVersion = ModVersioning.Current;
        }
        catch (Exception) when (!moved && photonGame)
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                if (moved && Directory.Exists(installDirectory)) Directory.Delete(installDirectory, true);
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
            }
            game.InstallDir = null;
            game.InstalledAtUtc = null;
            game.InstallArch = null;
            game.InstalledVersion = null;
            game.LoaderName = string.Empty;
            throw new IOException(I18n.Get("WriteFailed"), ex);
        }
    }

    public static void Uninstall(GameEntry game, string installsRoot)
    {
        if (string.IsNullOrWhiteSpace(game.InstallDir)) return;
        string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(game.InstallDir));
        if (!string.Equals(directory, InstallDirectoryFor(installsRoot, game.Id), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(I18n.Get("WrongFolder"));

        // The executable may already have been removed by the game's uninstaller.
        ModLoaderInfo? loader = game.LoaderName.Length == 0
            ? ModLoaderDetector.Detect(game.ExecutablePath) : ModLoaderDetector.Installed(game);
        bool removedPlugin = false;
        using (UninstallTransaction files = new())
        {
            files.Remove(game.LaunchConfigPath);
            string pointer = AutoInjectPointerPath(game);
            if (IsOurAutoInjectPointer(pointer, directory))
            {
                files.Remove(AutoInjectProxyPath(game));
                files.Remove(pointer);
            }
            if (loader is not null)
            {
                string loaderPointer = Path.Combine(loader.PluginDirectory, AutoInjectPointerFileName);
                if (IsOurAutoInjectPointer(loaderPointer, directory))
                {
                    removedPlugin = true;
                    foreach (var file in InstalledFiles(game, loader.Kind))
                        files.Remove(Path.Combine(loader.PluginDirectory, file));
                    if (loader.Kind == ModLoaderKind.BepInEx5 && File.Exists(Path.Combine(directory, PhotonCompiler.LegacyPlugin)))
                        files.Remove(Path.Combine(loader.PluginDirectory, PhotonCompiler.LegacyPlugin));
                    files.Remove(Path.Combine(loader.PluginDirectory, DllFileName));
                    files.Remove(loaderPointer);
                }
            }
            foreach (string file in new[] { LauncherFileName, DllFileName, "slb.log", "slb_status.txt", "slb_calls.log", PhotonCompiler.Plugin, PhotonCompiler.LegacyPlugin })
                files.Remove(Path.Combine(directory, file));
            files.Commit();
        }
        if (removedPlugin && loader is not null)
        {
            if (loader.Kind == ModLoaderKind.UE4SS)
                UninstallTransaction.DeleteIfEmpty(Path.Combine(loader.PluginDirectory, "Scripts"));
            UninstallTransaction.DeleteIfEmpty(loader.PluginDirectory);
        }
        UninstallTransaction.DeleteIfEmpty(directory);
        game.InstallDir = null;
        game.InstalledAtUtc = null;
        game.InstallArch = null;
        game.InstalledVersion = null;
        game.LoaderName = string.Empty;
    }

    public static int Launch(GameEntry game)
    {
        if (!game.IsInstalled) throw new InvalidOperationException(I18n.Get("InstallFirst"));
        if (!File.Exists(game.ConfigPath))
        {
            throw new FileNotFoundException(I18n.Get("MissingConfig"));
        }
        if (!File.Exists(game.ExecutablePath)) throw new FileNotFoundException(I18n.Get("MissingExe"));

        if (IsAutoInjectReady(game) || IsLoaderFormReady(game))
        {
            ProcessStartInfo directStart = new(game.ExecutablePath)
            {
                WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(game.ExecutablePath))!,
                UseShellExecute = false,
            };
            using var process = Process.Start(directStart) ?? throw new InvalidOperationException(I18n.Get("LaunchFailed"));
            return process.Id;
        }
        if (!File.Exists(game.LauncherPath))
        {
            throw new FileNotFoundException(I18n.Get("MissingLauncher"));
        }

        ProcessStartInfo startInfo = new(game.LauncherPath)
        {
            WorkingDirectory = game.InstallDir!,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("--game");
        startInfo.ArgumentList.Add(game.ExecutablePath);
        startInfo.ArgumentList.Add("--config");
        startInfo.ArgumentList.Add(game.ConfigPath);
        using var launcher = Process.Start(startInfo) ?? throw new InvalidOperationException(I18n.Get("LaunchFailed"));
        return 0;
    }

    public static bool IsAutoInjectReady(GameEntry game) =>
        !string.IsNullOrWhiteSpace(game.ExecutablePath) &&
        IsOurAutoInjectPointer(AutoInjectPointerPath(game), game.InstallDir) &&
        File.Exists(AutoInjectProxyPath(game));

    public static bool IsLoaderFormReady(GameEntry game)
    {
        ModLoaderInfo? loader = game.LoaderName.Length == 0 ? ModLoaderDetector.Detect(game) : ModLoaderDetector.Installed(game);
        if (loader is null) return false;
        string pointer = Path.Combine(loader.PluginDirectory, AutoInjectPointerFileName);
        if (!IsOurAutoInjectPointer(pointer, game.InstallDir) ||
            !File.Exists(Path.Combine(loader.PluginDirectory, DllFileName)))
        {
            return false;
        }
        return InstalledFiles(game, loader.Kind).All(name => File.Exists(Path.Combine(loader.PluginDirectory, name)));
    }

    private static void WriteAutoInjectPointer(string pointerPath, GameEntry game)
    {
        string pointer = AutoInjectMarker + "\n" +
                         "DLL=" + Path.Combine(game.InstallDir!, DllFileName) + "\n" +
                         "CONFIG=" + game.ConfigPath + "\n" +
                         "EXE=" + Path.GetFileName(game.ExecutablePath) + "\n";
        File.WriteAllText(pointerPath, pointer, new UTF8Encoding(false));
    }

    private static string[] InstalledFiles(GameEntry game, ModLoaderKind kind) =>
        kind == ModLoaderKind.BepInEx5 && HasPhotonPlugin(game)
            ? [BepInExPluginFileName, PhotonCompiler.Plugin] : LoaderFiles(kind);

    private static string[] LoaderFiles(ModLoaderKind kind) => kind switch
    {
        ModLoaderKind.BepInEx5 => [BepInExPluginFileName],
        ModLoaderKind.MelonLoader => [MelonLoaderPluginFileName],
        ModLoaderKind.UE4SS => [Path.Combine("Scripts", "main.lua"), "enabled.txt"],
        _ => throw new InvalidOperationException(I18n.Get("UnsupportedLoader")),
    };

    private static string LoaderSource(ModLoaderInfo loader, string sourceDirectory) =>
        loader.Kind == ModLoaderKind.UE4SS
            ? Path.Combine(sourceDirectory, "loaders", "ue4ss", "SteamLanBridge")
            : Path.Combine(sourceDirectory, "loaders");

    private static bool LoaderPayloadExists(ModLoaderInfo loader, string sourceDirectory) =>
        LoaderFiles(loader.Kind).All(file => File.Exists(Path.Combine(LoaderSource(loader, sourceDirectory), file)));

    private static void InstallVersionProxy(GameEntry game, string sourceDirectory)
    {
        string proxySource = Path.Combine(sourceDirectory, ProxyFileName);
        string proxyPath = AutoInjectProxyPath(game);
        string pointerPath = AutoInjectPointerPath(game);
        bool hadProxy = File.Exists(proxyPath);
        try
        {
            File.Copy(proxySource, proxyPath, true);
            WriteAutoInjectPointer(pointerPath, game);
        }
        catch
        {
            if (!hadProxy)
            {
                try
                {
                    if (File.Exists(proxyPath)) File.Delete(proxyPath);
                }
                catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
                {
                }
            }
            throw;
        }
    }

    private static void InstallLoaderPlugin(GameEntry game, ModLoaderInfo loader, string sourceDirectory)
    {
        string directory = loader.PluginDirectory;
        string pointer = Path.Combine(directory, AutoInjectPointerFileName);
        string[] names = InstalledFiles(game, loader.Kind);

        bool existed = Directory.Exists(directory);
        try
        {
            Directory.CreateDirectory(directory);
            foreach (string name in names)
            {
                string destination = Path.Combine(directory, name);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                string source = name == PhotonCompiler.Plugin ? game.InstallDir! : LoaderSource(loader, sourceDirectory);
                File.Copy(Path.Combine(source, name), destination, true);
            }
            File.Copy(Path.Combine(game.InstallDir!, DllFileName), Path.Combine(directory, DllFileName), true);
            WriteAutoInjectPointer(pointer, game);
        }
        catch
        {
            if (!existed)
            {
                try { Directory.Delete(directory, true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            throw;
        }
    }

    private static bool IsOurAutoInjectPointer(string path, string? installDirectory)
    {
        if (string.IsNullOrWhiteSpace(installDirectory) || !File.Exists(path)) return false;
        try
        {
            using StreamReader reader = new(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            if (reader.ReadLine()?.Trim() != AutoInjectMarker) return false;
            string expected = "DLL=" + Path.Combine(installDirectory, DllFileName);
            return string.Equals(reader.ReadLine(), expected, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void OpenInstallFolder(GameEntry game)
    {
        if (!game.IsInstalled || !Directory.Exists(game.InstallDir)) throw new DirectoryNotFoundException(I18n.Get("MissingFolder"));
        Process.Start(new ProcessStartInfo("explorer.exe")
        {
            UseShellExecute = true,
            Arguments = $"\"{game.InstallDir}\"",
        });
    }
}
