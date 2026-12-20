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

    public static void MergeSteam(GuiState state, IEnumerable<SteamGameCandidate> candidates, EngineDetector engineDetector)
    {
        foreach (SteamGameCandidate candidate in candidates)
        {
            string id = "steam:" + candidate.AppId;
            GameEntry? entry = state.Games.FirstOrDefault(game => string.Equals(game.Id, id, StringComparison.Ordinal));
            if (entry is null)
            {
                entry = new GameEntry { Id = id, Source = GameSource.Steam };
                state.Games.Add(entry);
            }

            entry.Name = string.IsNullOrWhiteSpace(candidate.DisplayName) ? candidate.Name : candidate.DisplayName;
            entry.Source = GameSource.Steam;
            entry.SteamAppId = candidate.AppId;
            entry.ExecutablePath = Path.GetFullPath(candidate.ExecutablePath);
            entry.Bitness = PeInspector.Inspect(entry.ExecutablePath);
            entry.EngineName = engineDetector.Detect(entry.ExecutablePath);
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
