using System.Diagnostics;
using System.Text;

namespace SteamLanBridge.Gui;

public static class ModInstaller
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

    public static void PrepareRuntimeConfig(GameEntry game)
    {
        if (!game.IsInstalled || string.IsNullOrWhiteSpace(game.InstallDir))
        {
            throw new InvalidOperationException(I18n.Get("InstallFirst"));
        }
        BridgeSettings settings = BridgeConfigFile.Load(game.ConfigPath);
        settings.Role = "host";
        settings.SteamEnabled = true;
        settings.SteamPromptOnJoin = true;
        settings.Tcp.Enabled = true;
        settings.Udp.Enabled = false;
        if (string.IsNullOrWhiteSpace(settings.Tcp.ListenHost)) settings.Tcp.ListenHost = "0.0.0.0";
        if (settings.Tcp.ListenPort < 1) settings.Tcp.ListenPort = 30001;
        if (string.IsNullOrWhiteSpace(settings.Tcp.TargetHost)) settings.Tcp.TargetHost = "127.0.0.1";
        if (settings.Tcp.TargetPort < 1) settings.Tcp.TargetPort = 27015;
        settings.UiMode = game.EngineName.StartsWith("Unity", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(game.EngineName, "Unreal Engine", StringComparison.OrdinalIgnoreCase)
            ? "overlay"
            : "popup";
        settings.LogFile = Path.Combine(game.InstallDir!, "slb.log");
        settings.StatusFile = Path.Combine(game.InstallDir!, "slb_status.txt");
        BridgeConfigFile.Save(game.ConfigPath, settings);
    }

    public static void Install(GameEntry game, string payloadRoot, string installsRoot)
    {
        if (!game.IsAvailable) throw new InvalidOperationException(I18n.Get("AddAgain"));
        string arch = PayloadArch(game.Bitness);
        if (arch.Length == 0) throw new InvalidOperationException(I18n.Get("ArchSupport"));

        string sourceDirectory = Path.Combine(payloadRoot, arch);
        string dllSource = Path.Combine(sourceDirectory, DllFileName);
        string launcherSource = Path.Combine(sourceDirectory, LauncherFileName);
        string proxySource = Path.Combine(sourceDirectory, ProxyFileName);
        if (!File.Exists(dllSource) || !File.Exists(launcherSource))
        {
            throw new FileNotFoundException(I18n.Format("MissingPayload", arch));
        }

        ModLoaderInfo? loader = ModLoaderDetector.Detect(game);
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
            LoaderFiles(loader.Kind).Append(DllFileName).Append(AutoInjectPointerFileName)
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
            File.Copy(dllSource, Path.Combine(staging, DllFileName), true);
            File.Copy(launcherSource, Path.Combine(staging, LauncherFileName), true);

            if (Directory.Exists(installDirectory)) Directory.Delete(installDirectory, true);
            Directory.Move(staging, installDirectory);
            moved = true;

            game.InstallDir = installDirectory;
            game.InstalledAtUtc = DateTimeOffset.UtcNow;
            game.InstallArch = arch;
            PrepareRuntimeConfig(game);

            if (loader is not null)
            {
                InstallLoaderPlugin(game, loader, sourceDirectory);
                game.LoaderName = loader.Name;
                if (ownsProxy)
                {
                    File.Delete(proxy);
                    File.Delete(pointer);
                }
            }
            else
            {
                InstallVersionProxy(game, sourceDirectory);
                game.LoaderName = ProxyFileName;
            }
            game.InstalledVersion = ModVersioning.Current;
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
        ModLoaderInfo? loader = string.IsNullOrWhiteSpace(game.ExecutablePath)
            ? null : ModLoaderDetector.Detect(game.ExecutablePath);
        bool removedPlugin = false;
        using (UninstallTransaction files = new())
        {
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
                    foreach (var file in LoaderFiles(loader.Kind))
                        files.Remove(Path.Combine(loader.PluginDirectory, file));
                    files.Remove(Path.Combine(loader.PluginDirectory, DllFileName));
                    files.Remove(loaderPointer);
                }
            }
            foreach (string file in new[] { LauncherFileName, DllFileName, "slb.log", "slb_status.txt" })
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

    public static void Launch(GameEntry game)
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
            if (Process.Start(directStart) is null) throw new InvalidOperationException(I18n.Get("LaunchFailed"));
            return;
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
        if (Process.Start(startInfo) is null) throw new InvalidOperationException(I18n.Get("LaunchFailed"));
    }

    public static bool IsAutoInjectReady(GameEntry game) =>
        !string.IsNullOrWhiteSpace(game.ExecutablePath) &&
        IsOurAutoInjectPointer(AutoInjectPointerPath(game), game.InstallDir) &&
        File.Exists(AutoInjectProxyPath(game));

    public static bool IsLoaderFormReady(GameEntry game)
    {
        ModLoaderInfo? loader = ModLoaderDetector.Detect(game);
        if (loader is null) return false;
        string pointer = Path.Combine(loader.PluginDirectory, AutoInjectPointerFileName);
        if (!IsOurAutoInjectPointer(pointer, game.InstallDir) ||
            !File.Exists(Path.Combine(loader.PluginDirectory, DllFileName)))
        {
            return false;
        }
        return LoaderFiles(loader.Kind).All(name => File.Exists(Path.Combine(loader.PluginDirectory, name)));
    }

    private static void WriteAutoInjectPointer(string pointerPath, GameEntry game)
    {
        string pointer = AutoInjectMarker + "\n" +
                         "DLL=" + Path.Combine(game.InstallDir!, DllFileName) + "\n" +
                         "CONFIG=" + game.ConfigPath + "\n" +
                         "EXE=" + Path.GetFileName(game.ExecutablePath) + "\n";
        File.WriteAllText(pointerPath, pointer, new UTF8Encoding(false));
    }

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
        string[] names = LoaderFiles(loader.Kind);

        bool existed = Directory.Exists(directory);
        try
        {
            Directory.CreateDirectory(directory);
            foreach (string name in names)
            {
                string destination = Path.Combine(directory, name);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(Path.Combine(LoaderSource(loader, sourceDirectory), name), destination, true);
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
