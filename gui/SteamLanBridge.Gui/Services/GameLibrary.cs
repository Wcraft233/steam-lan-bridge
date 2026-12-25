using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace SteamLanBridge.Gui;

public static class GameLibrary
{
    public static string ManualId(string executablePath)
    {
        string normalized = Path.GetFullPath(executablePath).ToLowerInvariant();
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(normalized));
        return "manual:" + Convert.ToHexString(hash).Substring(0, 20).ToLowerInvariant();
    }

    public static GameEntry AddManual(GuiState state, string executablePath, EngineDetector engineDetector, out bool alreadyExists)
    {
        string fullPath = Path.GetFullPath(executablePath);
        GameEntry? existing = state.Games.FirstOrDefault(game =>
            !string.IsNullOrWhiteSpace(game.ExecutablePath) &&
            string.Equals(Path.GetFullPath(game.ExecutablePath), fullPath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            alreadyExists = true;
            return existing;
        }

        alreadyExists = false;
        GameEntry entry = new()
        {
            Id = ManualId(fullPath),
            Name = GetDisplayName(fullPath),
            Source = GameSource.Manual,
            ExecutablePath = fullPath,
            Bitness = PeInspector.Inspect(fullPath),
            EngineName = engineDetector.Detect(fullPath),
        };
        state.Games.Add(entry);
        return entry;
    }

    public static List<GameEntry> InspectSteam(IEnumerable<SteamGameCandidate> candidates, EngineDetector engineDetector)
    {
        List<GameEntry> entries = new();
        foreach (SteamGameCandidate candidate in candidates)
        {
            string path = Path.GetFullPath(candidate.ExecutablePath);
            entries.Add(new GameEntry
            {
                Id = "steam:" + candidate.AppId,
                Name = string.IsNullOrWhiteSpace(candidate.DisplayName) ? candidate.Name : candidate.DisplayName,
                Source = GameSource.Steam,
                SteamAppId = candidate.AppId,
                ExecutablePath = path,
                Bitness = PeInspector.Inspect(path),
                EngineName = engineDetector.Detect(path),
            });
        }
        return entries;
    }

    public static void MergeSteam(GuiState state, IEnumerable<SteamGameCandidate> candidates, EngineDetector engineDetector) =>
        MergeSteam(state, InspectSteam(candidates, engineDetector));

    public static void MergeSteam(GuiState state, IEnumerable<GameEntry> scanned)
    {
        Dictionary<string, GameEntry> byId = new(StringComparer.Ordinal);
        foreach (GameEntry game in state.Games) byId.TryAdd(game.Id, game);
        foreach (GameEntry update in scanned)
        {
            if (!byId.TryGetValue(update.Id, out GameEntry? entry))
            {
                state.Games.Add(update);
                byId.Add(update.Id, update);
                continue;
            }

            // Installation state can change on the UI thread while scanning.
            entry.Name = update.Name;
            entry.Source = GameSource.Steam;
            entry.SteamAppId = update.SteamAppId;
            entry.ExecutablePath = update.ExecutablePath;
            entry.Bitness = update.Bitness;
            entry.EngineName = update.EngineName;
        }
    }

    private static string GetDisplayName(string executablePath)
    {
        try
        {
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(executablePath);
            if (!string.IsNullOrWhiteSpace(info.ProductName)) return info.ProductName.Trim();
            if (!string.IsNullOrWhiteSpace(info.FileDescription)) return info.FileDescription.Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        return Path.GetFileNameWithoutExtension(executablePath);
    }
}
