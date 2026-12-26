using System.Reflection;

namespace SteamLanBridge.Gui;

public static class ModVersioning
{
    public static string Current { get; } = ReadCurrentVersion();

    public static string Installed(GameEntry game) =>
        string.IsNullOrWhiteSpace(game.InstalledVersion) ? I18n.Get("Unknown") : "v" + game.InstalledVersion;

    public static bool IsUpgradeAvailable(GameEntry game)
    {
        if (!game.IsInstalled || !game.SupportedArchitecture) return false;
        if (string.IsNullOrWhiteSpace(game.InstalledVersion)) return true;
        if (Version.TryParse(game.InstalledVersion, out Version? installed) && Version.TryParse(Current, out Version? current))
        {
            return installed < current;
        }
        return !string.Equals(game.InstalledVersion, Current, StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadCurrentVersion()
    {
        Assembly assembly = Assembly.GetExecutingAssembly();
        string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            int suffix = informational.IndexOfAny(new[] { '+', '-' });
            return (suffix >= 0 ? informational[..suffix] : informational).TrimStart('v', 'V');
        }
        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
