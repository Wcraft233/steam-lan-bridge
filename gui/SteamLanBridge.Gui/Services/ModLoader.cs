namespace SteamLanBridge.Gui;

public enum ModLoaderKind
{
    None,
    BepInEx5,
    MelonLoader,
    UE4SS,
}

public sealed record ModLoaderInfo(ModLoaderKind Kind, string Name, string RootDirectory, string PluginDirectory);

public static class ModLoaderDetector
{
    public static ModLoaderInfo? Detect(GameEntry game) => Available(game).FirstOrDefault();

    public static ModLoaderInfo? Detect(string executablePath) => Discover(executablePath).FirstOrDefault();

    public static ModLoaderInfo[] Available(GameEntry game) =>
        !game.CanInstall ? [] : Discover(game.ExecutablePath)
            .Where(x => x.Kind != ModLoaderKind.UE4SS || game.Bitness == GameBitness.X64).ToArray();

    public static ModLoaderInfo? Installed(GameEntry game) =>
        Discover(game.ExecutablePath).FirstOrDefault(x => x.Name == game.LoaderName);

    private static List<ModLoaderInfo> Discover(string executablePath)
    {
        var loaders = new List<ModLoaderInfo>();
        if (string.IsNullOrWhiteSpace(executablePath)) return loaders;
        string directory;
        try
        {
            directory = Path.GetDirectoryName(Path.GetFullPath(executablePath))!;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return loaders;
        }
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return loaders;

        string bepInEx = Path.Combine(directory, "BepInEx");
        if (File.Exists(Path.Combine(bepInEx, "core", "BepInEx.dll")) &&
            !File.Exists(Path.Combine(bepInEx, "core", "BepInEx.Core.dll")))
        {
            loaders.Add(new ModLoaderInfo(ModLoaderKind.BepInEx5, "BepInEx 5", bepInEx,
                Path.Combine(bepInEx, "plugins", "SteamLanBridge")));
        }

        string melonLoader = Path.Combine(directory, "MelonLoader");
        if (Directory.Exists(melonLoader))
        {
            bool hasCore;
            try
            {
                hasCore = Directory.EnumerateFiles(melonLoader, "MelonLoader*.dll", SearchOption.AllDirectories).Any();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                hasCore = false;
            }
            if (hasCore)
            {
                loaders.Add(new ModLoaderInfo(ModLoaderKind.MelonLoader, "MelonLoader", melonLoader,
                    Path.Combine(directory, "Mods", "SteamLanBridge")));
            }
        }

        DirectoryInfo? ancestor = new DirectoryInfo(directory);
        for (int depth = 0; depth < 4 && ancestor is not null; ++depth, ancestor = ancestor.Parent)
        {
            string ue4ss = Path.Combine(ancestor.FullName, "ue4ss");
            if (Directory.Exists(ue4ss) &&
                (Directory.Exists(Path.Combine(ue4ss, "Mods")) ||
                 File.Exists(Path.Combine(ue4ss, "UE4SS.dll")) ||
                 File.Exists(Path.Combine(ue4ss, "ue4ss.dll"))))
            {
                loaders.Add(new ModLoaderInfo(ModLoaderKind.UE4SS, "UE4SS", ue4ss,
                    Path.Combine(ue4ss, "Mods", "SteamLanBridge")));
                break;
            }
        }
        return loaders;
    }
}
