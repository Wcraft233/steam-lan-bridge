using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SteamLanBridge.Gui;

public sealed record SteamGameCandidate(
    string AppId,
    string Name,
    string InstallDirectory,
    string ExecutablePath,
    string DisplayName = "");

public sealed class SteamScanResult
{
    public List<SteamGameCandidate> Games { get; } = new();
    public List<string> Warnings { get; } = new();
    public string? SteamRoot { get; set; }
    public int ManifestCount { get; set; }
}

public sealed class SteamScanner
{
    internal const string SteamworksSharedAppId = "228980";

    private static readonly Regex PairRegex = new(
        @"""(?<key>(?:\\.|[^""])*)""\s+""(?<value>(?:\\.|[^""])*)""",
        RegexOptions.Compiled);

    private static readonly string[] ExcludedDirectoryWords =
    {
        "redist", "_commonredist", "directx", "vcredist", "easyanticheat", "battleye",
        "crashreport", "crashpad", "prereq", "installers", "installer", "steamvr", "support",
    };

    private static readonly string[] ExcludedFileWords =
    {
        "unins", "setup", "install", "vcredist", "dxsetup", "prereq", "easyanticheat",
        "battleye", "eac_", "createdump", "unitycrashhandler", "crashhandler", "crashreport",
        "crashpad",
    };

    private readonly string? _steamRootOverride;

    public SteamScanner(string? steamRoot = null)
    {
        _steamRootOverride = steamRoot;
    }

    public SteamScanResult ScanAll()
    {
        SteamScanResult result = new() { SteamRoot = _steamRootOverride ?? FindSteamRoot() };
        if (string.IsNullOrEmpty(result.SteamRoot) || !Directory.Exists(result.SteamRoot))
        {
            result.Warnings.Add(I18n.Get("MissingSteam"));
            return result;
        }

        List<string> libraries = new() { Path.GetFullPath(result.SteamRoot) };
        libraries.AddRange(ParseLibraryFolders(result.SteamRoot));
        HashSet<string> seenAppIds = new(StringComparer.OrdinalIgnoreCase);

        foreach (string library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(library)) continue;
            List<string> localWarnings = new();
            List<SteamGameCandidate> games = ScanLibrary(library, localWarnings);
            result.Warnings.AddRange(localWarnings);
            result.ManifestCount += CountManifests(library);
            foreach (SteamGameCandidate game in games)
            {
                if (seenAppIds.Add(game.AppId)) result.Games.Add(game);
            }
        }

        if (result.Games.Count > 0)
        {
            Dictionary<string, string> localizedNames = SteamLocalMetadata.ReadLocalizedNames(
                result.SteamRoot,
                SteamLocalMetadata.ReadSteamLanguage(),
                result.Games.Select(game => game.AppId));
            for (int i = 0; i < result.Games.Count; ++i)
            {
                SteamGameCandidate game = result.Games[i];
                if (localizedNames.TryGetValue(game.AppId, out string? localized) && !string.IsNullOrWhiteSpace(localized))
                {
                    result.Games[i] = game with { DisplayName = localized };
                }
                else if (string.IsNullOrWhiteSpace(game.DisplayName))
                {
                    result.Games[i] = game with { DisplayName = game.Name };
                }
            }
        }

        return result;
    }

    public static string? FindSteamRoot()
    {
        List<string?> candidates = new();
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            candidates.Add(key?.GetValue("SteamPath") as string);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }

        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
            candidates.Add(key?.GetValue("InstallPath") as string);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }

        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Valve\Steam");
            candidates.Add(key?.GetValue("InstallPath") as string);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }

        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam"));

        foreach (string? candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            try
            {
                string normalized = Path.GetFullPath(candidate.Trim('"'));
                if (Directory.Exists(Path.Combine(normalized, "steamapps"))) return normalized;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
            }
        }
        return null;
    }

    public static List<string> ParseLibraryFolders(string steamRoot)
    {
        List<string> paths = new();
        string file = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(file)) return paths;

        try
        {
            string text = File.ReadAllText(file);
            foreach (Match match in PairRegex.Matches(text))
            {
                if (!match.Groups["key"].Value.Equals("path", StringComparison.OrdinalIgnoreCase)) continue;
                string value = Unescape(match.Groups["value"].Value);
                if (!string.IsNullOrWhiteSpace(value)) paths.Add(Path.GetFullPath(value));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }
        return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<SteamGameCandidate> ScanLibrary(string libraryRoot, List<string>? warnings = null)
    {
        List<SteamGameCandidate> games = new();
        string steamApps = Path.Combine(libraryRoot, "steamapps");
        if (!Directory.Exists(steamApps)) return games;

        IEnumerable<string> manifests;
        try
        {
            manifests = Directory.EnumerateFiles(steamApps, "appmanifest_*.acf").ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings?.Add(I18n.Get("ManifestError"));
            return games;
        }

        foreach (string manifestPath in manifests)
        {
            try
            {
                Dictionary<string, string> values = ParsePairs(File.ReadAllText(manifestPath));
                string? appId = GetValue(values, "appid");
                string? name = GetValue(values, "name");
                string? installDir = GetValue(values, "installdir");
                if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(installDir))
                {
                    continue;
                }
                if (IsRedistributable(appId, name, installDir))
                {
                    continue;
                }

                string gameDirectory = Path.Combine(steamApps, "common", installDir);
                if (!Directory.Exists(gameDirectory))
                {
                    warnings?.Add(I18n.Format("MissingGameDir", name));
                    continue;
                }

                string? executable = FindGameExecutable(gameDirectory, name);
                if (executable is null)
                {
                    warnings?.Add(I18n.Format("MissingGameExe", name));
                    continue;
                }
                games.Add(new SteamGameCandidate(appId, name, gameDirectory, executable, name));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                warnings?.Add(I18n.Format("ManifestReadFailed", Path.GetFileName(manifestPath)));
            }
        }
        return games;
    }

    // Cached entries predate the scan filter, and localized names vary by Steam client.
    internal static bool IsRedistributable(string? appId, string name, string path)
    {
        if (appId == SteamworksSharedAppId || string.Equals(name, "Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase)
            || name is "Steamworks 常见可再发行文件" or "Steamworks 常見可轉散發檔案") return true;
        return IsRedistPath(path);
    }

    internal static bool IsRedistPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        foreach (string part in path.Split('\\', '/')) {
            if (part.Equals("Steamworks Shared", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("_CommonRedist", StringComparison.OrdinalIgnoreCase)) return true;
        }
        string file = Path.GetFileName(path);
        return file.Equals("DXSETUP.exe", StringComparison.OrdinalIgnoreCase) ||
            file.StartsWith("vc_redist.", StringComparison.OrdinalIgnoreCase) ||
            file.StartsWith("vcredist_", StringComparison.OrdinalIgnoreCase);
    }

    public static string? FindGameExecutable(string gameDirectory, string gameName)
    {
        if (!Directory.Exists(gameDirectory)) return null;
        EnumerationOptions options = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };

        List<string> files = new();
        try
        {
            files.AddRange(Directory.EnumerateFiles(gameDirectory, "*.exe", options).Where(path => !IsRedistPath(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        if (files.Count == 0) return null;

        string? bestFiltered = files
            .Where(path => !IsExcluded(gameDirectory, path))
            .OrderByDescending(path => Score(gameDirectory, gameName, path))
            .ThenBy(path => path.Length)
            .FirstOrDefault();
        if (bestFiltered is not null) return bestFiltered;

        return files.OrderByDescending(path => Score(gameDirectory, gameName, path)).ThenBy(path => path.Length).FirstOrDefault();
    }

    private static double Score(string gameDirectory, string gameName, string executablePath)
    {
        string relative = Path.GetRelativePath(gameDirectory, executablePath);
        string file = Path.GetFileNameWithoutExtension(executablePath);
        string normalizedFile = Normalize(file);
        string normalizedGameName = Normalize(gameName);
        string normalizedDirectory = Normalize(Path.GetFileName(gameDirectory));
        double score = -(relative.Count(c => c == Path.DirectorySeparatorChar) * 30);

        if (normalizedFile.Length >= 3 && normalizedGameName.Length >= 3 &&
            (normalizedGameName.Contains(normalizedFile, StringComparison.Ordinal) ||
             normalizedFile.Contains(normalizedGameName, StringComparison.Ordinal)))
        {
            score += 80;
        }
        if (normalizedDirectory.Length >= 3 && normalizedFile == normalizedDirectory) score += 60;
        if (file.Contains("Shipping", StringComparison.OrdinalIgnoreCase)) score += 30;
        if (relative.Contains(@"Binaries\Win64", StringComparison.OrdinalIgnoreCase) ||
            relative.Contains(@"Binaries\Win32", StringComparison.OrdinalIgnoreCase) ||
            relative.Contains("Binaries/Win64", StringComparison.OrdinalIgnoreCase) ||
            relative.Contains("Binaries/Win32", StringComparison.OrdinalIgnoreCase))
        {
            score += 25;
        }
        if (normalizedFile == "game") score += 20;
        if (file.Contains("launcher", StringComparison.OrdinalIgnoreCase)) score -= 18;
        try
        {
            score += Math.Min(20, new FileInfo(executablePath).Length / (2.0 * 1024 * 1024));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return score;
    }

    private static bool IsExcluded(string gameDirectory, string executablePath)
    {
        string relative = Path.GetRelativePath(gameDirectory, executablePath);
        string[] segments = relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        string file = Path.GetFileNameWithoutExtension(executablePath).ToLowerInvariant();

        foreach (string segment in segments.SkipLast(1))
        {
            string lower = segment.ToLowerInvariant();
            if (ExcludedDirectoryWords.Any(word => lower.Contains(word, StringComparison.Ordinal))) return true;
        }
        return ExcludedFileWords.Any(word => file.Contains(word, StringComparison.Ordinal));
    }

    private static string Normalize(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static int CountManifests(string libraryRoot)
    {
        try
        {
            return Directory.EnumerateFiles(Path.Combine(libraryRoot, "steamapps"), "appmanifest_*.acf").Count();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static Dictionary<string, string> ParsePairs(string text)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in PairRegex.Matches(text))
        {
            values[match.Groups["key"].Value] = Unescape(match.Groups["value"].Value);
        }
        return values;
    }

    private static string? GetValue(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static string Unescape(string value) =>
        value.Replace(@"\\", @"\", StringComparison.Ordinal).Replace("\\\"", "\"", StringComparison.Ordinal);
}
