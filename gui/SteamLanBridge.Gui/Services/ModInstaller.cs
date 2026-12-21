using System.Diagnostics;
using System.Text;

namespace SteamLanBridge.Gui;

public static class ModInstaller
{
    public const string DllFileName = "SteamLanBridge.dll";
    public const string LauncherFileName = "slb_launch.exe";
    public const string ProxyFileName = "version.dll";
    public const string AutoInjectPointerFileName = "slb_auto.txt";
    private const string AutoInjectMarker = "SLB_AUTO_V1";

    public static string InstallDirectoryFor(string installsRoot, string gameId)
    {
        string safe = new(gameId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        if (string.IsNullOrWhiteSpace(safe)) safe = "game";
        return Path.GetFullPath(Path.Combine(installsRoot, safe));
    }

    public static string PayloadArch(GameBitness bitness) => bitness switch
    {
        GameBitness.X64 => "x64",
        GameBitness.X86 => "x86",
        _ => string.Empty,
    };

    public static string RuntimeConfigFileNameFor(string gameId)
    {
        string safe = new(gameId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        if (string.IsNullOrWhiteSpace(safe)) safe = "game";
        return safe + ".ini";
    }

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
            throw new InvalidOperationException("请先安装模组。");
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
        settings.LogFile = Path.Combine(game.InstallDir, "slb.log");
        settings.StatusFile = Path.Combine(game.InstallDir, "slb_status.txt");
        BridgeConfigFile.Save(game.ConfigPath, settings);
    }

    public static void Install(GameEntry game, string payloadRoot, string installsRoot)
    {
        if (!game.IsAvailable) throw new InvalidOperationException("找不到游戏可执行文件，请重新添加游戏。");
        string arch = PayloadArch(game.Bitness);
        if (arch.Length == 0) throw new InvalidOperationException("当前安装包支持 x64 和 Win32 游戏。");

        string sourceDirectory = Path.Combine(payloadRoot, arch);
        string dllSource = Path.Combine(sourceDirectory, DllFileName);
        string launcherSource = Path.Combine(sourceDirectory, LauncherFileName);
        string proxySource = Path.Combine(sourceDirectory, ProxyFileName);
        if (!File.Exists(dllSource) || !File.Exists(launcherSource) || !File.Exists(proxySource))
        {
            throw new FileNotFoundException($"安装包缺少 {arch} 模组文件。请使用完整的 SteamLanBridge GUI 发布包运行。");
        }

        string proxyPath = AutoInjectProxyPath(game);
        string pointerPath = AutoInjectPointerPath(game);
        if (File.Exists(proxyPath) && !IsOurAutoInjectPointer(pointerPath))
        {
            throw new InvalidOperationException("游戏目录已有 version.dll，无法安装自动注入。请先移除冲突的 version.dll，或使用 GUI 的“启动游戏”启动。");
        }

        string installsFull = Path.GetFullPath(installsRoot);
        string installDirectory = InstallDirectoryFor(installsRoot, game.Id);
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

            bool hadProxy = File.Exists(proxyPath);
            File.Copy(proxySource, proxyPath, true);
            try
            {
                string pointer = AutoInjectMarker + "\n" +
                                 "DLL=" + Path.Combine(installDirectory, DllFileName) + "\n" +
                                 "CONFIG=" + game.ConfigPath + "\n";
                File.WriteAllText(pointerPath, pointer, new UTF8Encoding(false));
            }
            catch
            {
                if (!hadProxy)
                {
                    try
                    {
                        File.Delete(proxyPath);
                    }
                    catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
                    {
                    }
                }
                throw;
            }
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
            try
            {
                RemoveAutoInject(game);
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
            }
            game.InstallDir = null;
            game.InstalledAtUtc = null;
            game.InstallArch = null;
            throw new IOException("无法写入安装目录或游戏目录。请检查写入权限，并先退出游戏后重试。", ex);
        }
    }

    public static void Uninstall(GameEntry game, string installsRoot)
    {
        if (string.IsNullOrWhiteSpace(game.InstallDir)) return;
        string root = Path.GetFullPath(installsRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                      + Path.DirectorySeparatorChar;
        string directory = Path.GetFullPath(game.InstallDir);
        if (!directory.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("安装目录不在 SteamLanBridge 管理范围内，已取消卸载。");
        }

        try
        {
            RemoveAutoInject(game);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException("无法卸载模组。请先退出正在使用该模组的游戏，再重试。", ex);
        }

        game.InstallDir = null;
        game.InstalledAtUtc = null;
        game.InstallArch = null;
    }

    public static void Launch(GameEntry game)
    {
        if (!game.IsInstalled) throw new InvalidOperationException("请先安装模组。");
        if (!File.Exists(game.ConfigPath))
        {
            throw new FileNotFoundException("安装目录缺少模组配置，请卸载后重新安装。");
        }
        if (!File.Exists(game.ExecutablePath)) throw new FileNotFoundException("找不到游戏可执行文件。");

        if (IsAutoInjectReady(game))
        {
            ProcessStartInfo directStart = new(game.ExecutablePath)
            {
                WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(game.ExecutablePath))!,
                UseShellExecute = false,
            };
            if (Process.Start(directStart) is null) throw new InvalidOperationException("无法启动游戏。");
            return;
        }
        if (!File.Exists(game.LauncherPath))
        {
            throw new FileNotFoundException("安装目录缺少启动器，请卸载后重新安装。");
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
        if (Process.Start(startInfo) is null) throw new InvalidOperationException("无法启动游戏。");
    }

    public static bool IsAutoInjectReady(GameEntry game) =>
        !string.IsNullOrWhiteSpace(game.ExecutablePath) &&
        IsOurAutoInjectPointer(AutoInjectPointerPath(game)) &&
        File.Exists(AutoInjectProxyPath(game));

    private static bool IsOurAutoInjectPointer(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            using StreamReader reader = new(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return string.Equals(reader.ReadLine()?.Trim(), AutoInjectMarker, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void RemoveAutoInject(GameEntry game)
    {
        if (string.IsNullOrWhiteSpace(game.ExecutablePath)) return;
        string pointerPath = AutoInjectPointerPath(game);
        if (!IsOurAutoInjectPointer(pointerPath)) return;
        string proxyPath = AutoInjectProxyPath(game);
        if (File.Exists(proxyPath)) File.Delete(proxyPath);
        File.Delete(pointerPath);
    }

    public static void OpenInstallFolder(GameEntry game)
    {
        if (!game.IsInstalled || !Directory.Exists(game.InstallDir)) throw new DirectoryNotFoundException("找不到安装目录。");
        Process.Start(new ProcessStartInfo("explorer.exe")
        {
            UseShellExecute = true,
            Arguments = $"\"{game.InstallDir}\"",
        });
    }
}
