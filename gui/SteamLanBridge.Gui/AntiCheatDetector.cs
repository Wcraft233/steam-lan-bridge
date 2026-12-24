using System.Collections.Concurrent;

namespace SteamLanBridge.Gui;

public static class AntiCheatDetector
{
    private static readonly (string Name, string IconName, string[] Patterns)[] Signatures =
    {
        ("EasyAntiCheat", "easyanticheat", new[] { "easyanticheat", "easy anti-cheat", "start_protected_game" }),
        ("BattlEye", "battleye", new[] { "battleye", "beclient", "beservice", "befrost" }),
        ("Riot Vanguard", "vanguard", new[] { "vanguard", "vgc.exe", "vgk.sys", "vgmsmgr" }),
        ("nProtect GameGuard", "anticheat", new[] { "gameguard", "gamemon", "npgg", "npgmup" }),
        ("XIGNCODE3", "anticheat", new[] { "xigncode", "x3.xem", "xldr" }),
        ("PunkBuster", "anticheat", new[] { "punkbuster", "pbcl", "pbsvc", "pnkbstr" }),
        ("AntiCheatExpert", "anticheat", new[] { "anticheatexpert", "ace-guard", "aceguard" }),
    };

    private static readonly ConcurrentDictionary<string, string> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    public static string? Detect(GameEntry? game)
    {
        if (game is null || string.IsNullOrWhiteSpace(game.ExecutablePath)) return null;
        string executablePath = game.ExecutablePath!;
        string cached = Cache.GetOrAdd(executablePath, path => DetectCore(path));
        return cached.Length == 0 ? null : cached;
    }

    public static string IconNameFor(string? antiCheatName)
    {
        foreach (var signature in Signatures)
        {
            if (string.Equals(signature.Name, antiCheatName, StringComparison.OrdinalIgnoreCase)) return signature.IconName;
        }
        return "anticheat";
    }

    private static string DetectCore(string executablePath)
    {
        string? gameDirectory = FindGameDirectory(executablePath);
        if (string.IsNullOrEmpty(gameDirectory) || !Directory.Exists(gameDirectory)) return string.Empty;

        EnumerationOptions options = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        try
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(gameDirectory, "*", options))
            {
                string fileName = Path.GetFileName(entry);
                foreach (var signature in Signatures)
                {
                    if (signature.Patterns.Any(pattern => fileName.Contains(pattern, StringComparison.OrdinalIgnoreCase)))
                    {
                        return signature.Name;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }
        return string.Empty;
    }

    private static string? FindGameDirectory(string executablePath)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(executablePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
        string? executableDirectory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(executableDirectory)) return null;

        DirectoryInfo? current = new(executableDirectory);
        while (current is not null)
        {
            if (string.Equals(current.Name, "common", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(current.Parent?.Name, "steamapps", StringComparison.OrdinalIgnoreCase))
            {
                string relative = Path.GetRelativePath(current.FullName, executableDirectory);
                string[] segments = relative.Split(
                    new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                    StringSplitOptions.RemoveEmptyEntries);
                if (segments.Length > 0)
                {
                    string gameRoot = Path.Combine(current.FullName, segments[0]);
                    if (Directory.Exists(gameRoot)) return gameRoot;
                }
                break;
            }
            current = current.Parent;
        }
        return executableDirectory;
    }
}
