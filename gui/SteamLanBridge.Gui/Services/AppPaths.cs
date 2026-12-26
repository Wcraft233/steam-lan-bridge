namespace SteamLanBridge.Gui;

public static class AppPaths
{
    public static string Root { get; } = ResolveRoot();

    public static string StateFile => Path.Combine(Root, "state.json");
    public static string InstallsRoot => Path.Combine(Root, "installs");
    // The native UI reads this next to its per-game configuration, including on direct Steam launches.
    public static string LanguageFile => Path.Combine(InstallsRoot, "runtime", "ui-language.txt");
    public static string ShortcutFile => Path.Combine(InstallsRoot, "runtime", "ui-hotkey.txt");
    public static string PayloadRoot => Path.Combine(AppContext.BaseDirectory, "payload");

    private static string ResolveRoot()
    {
        string? overrideRoot = Environment.GetEnvironmentVariable("SLB_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overrideRoot)) return Path.GetFullPath(overrideRoot);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamLanBridge");
    }
}
