using System.Diagnostics;
using System.Text;

namespace SteamLanBridge.Gui;

public static class ModInstaller
{
    public const string DllFileName = "SteamLanBridge.dll";
    public const string LauncherFileName = "slb_launch.exe";
    public const string ConfigFileName = "slb_config.ini";

    public const string DefaultConfig = """
        # SteamLanBridge 主机端默认配置
        # 按游戏实际端口修改 target_port 和 listen_port。
        # 游戏只使用一种协议时，把另一段 enabled 改成 false。

        [bridge]
        role=host
        log_level=info

        [tcp]
        enabled=true
        listen_host=0.0.0.0
        listen_port=30001
        target_host=127.0.0.1
        target_port=27015
        connect_timeout_ms=3000

        [udp]
        enabled=true
        listen_host=0.0.0.0
        listen_port=30002
        target_host=127.0.0.1
        target_port=27015
        idle_timeout_sec=120

        [detect]
        enabled=true
        interval_ms=1000
        min_port=1024
        max_port=65535
        """;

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

    public static void Install(GameEntry game, string payloadRoot, string installsRoot)
    {
        if (!game.IsAvailable) throw new InvalidOperationException("找不到游戏可执行文件，请重新添加游戏。");
        string arch = PayloadArch(game.Bitness);
        if (arch.Length == 0) throw new InvalidOperationException("当前安装包支持 x64 和 Win32 游戏。");

        string sourceDirectory = Path.Combine(payloadRoot, arch);
        string dllSource = Path.Combine(sourceDirectory, DllFileName);
        string launcherSource = Path.Combine(sourceDirectory, LauncherFileName);
        if (!File.Exists(dllSource) || !File.Exists(launcherSource))
        {
            throw new FileNotFoundException($"安装包缺少 {arch} 模组文件。请使用完整的 SteamLanBridge GUI 发布包运行。");
        }

        string installsFull = Path.GetFullPath(installsRoot);
        string installDirectory = InstallDirectoryFor(installsRoot, game.Id);
        string staging = installDirectory + ".installing";
        try
        {
            Directory.CreateDirectory(installsFull);
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);
            File.Copy(dllSource, Path.Combine(staging, DllFileName), true);
            File.Copy(launcherSource, Path.Combine(staging, LauncherFileName), true);
            File.WriteAllText(Path.Combine(staging, ConfigFileName), DefaultConfig, new UTF8Encoding(false));

            if (Directory.Exists(installDirectory)) Directory.Delete(installDirectory, true);
            Directory.Move(staging, installDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
            }
            throw new IOException("无法写入安装目录。请检查空间和权限后重试。", ex);
        }

        game.InstallDir = installDirectory;
        game.InstalledAtUtc = DateTimeOffset.UtcNow;
        game.InstallArch = arch;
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
        if (!File.Exists(game.LauncherPath) || !File.Exists(game.ConfigPath))
        {
            throw new FileNotFoundException("安装目录缺少模组文件或配置，请卸载后重新安装。");
        }
        if (!File.Exists(game.ExecutablePath)) throw new FileNotFoundException("找不到游戏可执行文件。");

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

    public static void OpenConfig(GameEntry game)
    {
        if (!game.IsInstalled || !File.Exists(game.ConfigPath)) throw new FileNotFoundException("找不到配置文件。");
        Process.Start(new ProcessStartInfo(game.ConfigPath) { UseShellExecute = true });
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
