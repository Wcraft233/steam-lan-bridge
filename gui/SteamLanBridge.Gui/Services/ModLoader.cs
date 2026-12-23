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
    public static ModLoaderInfo? Detect(GameEntry game)
    {
        if (string.IsNullOrWhiteSpace(game.ExecutablePath) || !File.Exists(game.ExecutablePath)) return null;
        return Detect(Path.GetFullPath(game.ExecutablePath));
    }

    public static ModLoaderInfo? Detect(string executablePath)
    {
        string directory;
        try
        {
            directory = Path.GetDirectoryName(Path.GetFullPath(executablePath))!;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return null;

        string bepInEx = Path.Combine(directory, "BepInEx");
        if (File.Exists(Path.Combine(bepInEx, "core", "BepInEx.dll")) &&
            !File.Exists(Path.Combine(bepInEx, "core", "BepInEx.Core.dll")))
        {
            return new ModLoaderInfo(ModLoaderKind.BepInEx5, "BepInEx 5", bepInEx,
                Path.Combine(bepInEx, "plugins", "SteamLanBridge"));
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
                return new ModLoaderInfo(ModLoaderKind.MelonLoader, "MelonLoader", melonLoader,
                    Path.Combine(directory, "Mods", "SteamLanBridge"));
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
                return new ModLoaderInfo(ModLoaderKind.UE4SS, "UE4SS", ue4ss,
                    Path.Combine(ue4ss, "Mods", "SteamLanBridge"));
            }
        }
        return null;
    }
}
