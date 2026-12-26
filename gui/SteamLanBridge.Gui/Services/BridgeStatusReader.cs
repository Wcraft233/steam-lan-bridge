using System.Globalization;

namespace SteamLanBridge.Gui;

public sealed record BridgeActivitySnapshot(int Pid, int SteamAdapterConnections, string Version = "")
{
    public bool IsActive => SteamAdapterConnections > 0;

    public string Describe() => IsActive ? I18n.Format("SteamConnections", SteamAdapterConnections) : string.Empty;
}

public static class BridgeStatusReader
{
    public static BridgeActivitySnapshot Read(string statusPath)
    {
        try
        {
            if (!File.Exists(statusPath)) return new BridgeActivitySnapshot(0, 0);
            Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
            string version = string.Empty;
            using FileStream stream = new(statusPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader reader = new(stream);
            while (reader.ReadLine() is string line)
            {
                if (version.Length == 0 && line.StartsWith("SteamLanBridge ", StringComparison.Ordinal))
                {
                    version = line.Substring("SteamLanBridge ".Length).Trim();
                    continue;
                }
                int equals = line.IndexOf('=');
                if (equals <= 0) continue;
                values[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
            }
            return new BridgeActivitySnapshot(
                GetInt(values, "pid"),
                GetInt(values, "steam.adapter.connections"),
                version);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new BridgeActivitySnapshot(0, 0);
        }
    }

    private static int GetInt(Dictionary<string, string> values, string key)
    {
        if (!values.TryGetValue(key, out string? raw)) return 0;
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0 ? value : 0;
    }
}
