namespace SteamLanBridge.Gui;

public static class AppPaths
{
    public static string Root { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamLanBridge");

    public static string StateFile => Path.Combine(Root, "state.json");
    public static string InstallsRoot => Path.Combine(Root, "installs");
    public static string PayloadRoot => Path.Combine(AppContext.BaseDirectory, "payload");
}

