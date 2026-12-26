using System.Text.Json;

namespace SteamLanBridge.Gui;

public sealed record ManagerPreferences
{
    public string Palette { get; init; } = "blue";
    public bool CheckProgram { get; init; } = true;
    public bool CheckProfiles { get; init; } = true;
    public bool UpdateMods { get; init; }
    public bool SkipCompatibility { get; init; }
    public bool DiagnosticsOnly { get; init; }

    public LaunchOptions Resolve(LaunchOptions options) =>
        new(DiagnosticsOnly || options.Diagnostics, SkipCompatibility || options.SkipCompatibility);

    public bool ShouldUpgrade(GameEntry game) => UpdateMods && ModVersioning.IsUpgradeAvailable(game);

    private static string PathName => Path.Combine(AppPaths.Root, "settings.json");

    public static ManagerPreferences Load()
    {
        try {
            if (File.Exists(PathName))
                return JsonSerializer.Deserialize<ManagerPreferences>(File.ReadAllBytes(PathName)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            Diagnostics.Trace("Settings: " + ex.Message);
        }
        return new();
    }

    public void Save() => Compatibility.SaveFile(PathName, JsonSerializer.SerializeToUtf8Bytes(this));
}

public static class ConnectionSettings
{
    public static readonly string[] Shortcuts = ["off", .. Enumerable.Range(1, 12).Select(i => $"F{i}"),
        .. Enumerable.Range(1, 12).Select(i => $"Ctrl+F{i}")];

    public static string LoadShortcut()
    {
        try {
            if (File.Exists(AppPaths.ShortcutFile)) {
                var key = File.ReadAllText(AppPaths.ShortcutFile).Trim();
                if (Shortcuts.Contains(key)) return key;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Diagnostics.Trace("Shortcut: " + ex.Message);
        }
        return "F8";
    }

    public static void SaveShortcut(string key)
    {
        if (!Shortcuts.Contains(key)) throw new ArgumentOutOfRangeException(nameof(key));
        Compatibility.SaveFile(AppPaths.ShortcutFile, System.Text.Encoding.ASCII.GetBytes(key));
    }

    public static bool SplitEndpoint(string text, out string host, out int port)
    {
        host = "";
        port = 0;
        int colon = text.IndexOf(':');
        if (colon < 1) return false;
        string name = text[..colon].Trim();
        if (Uri.CheckHostName(name) is not (UriHostNameType.IPv4 or UriHostNameType.Dns) ||
            !ushort.TryParse(text[(colon + 1)..].Trim(), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out ushort number) || number == 0) return false;
        host = name;
        port = number;
        return true;
    }
}

public static class ModConfiguration
{
    public static string LogDirectory(GameEntry? game)
    {
        if (game is { IsInstalled: true } && Directory.Exists(game.InstallDir) &&
            string.Equals(Path.GetFullPath(game.InstallDir!), ModInstaller.InstallDirectoryFor(AppPaths.InstallsRoot, game.Id),
                StringComparison.OrdinalIgnoreCase)) return game.InstallDir!;
        return AppPaths.InstallsRoot;
    }

    // Only the runtime directory is owned by the configuration writer. Keep the
    // language file, installation records, binaries, logs and manager preferences.
    public static void Reset(GuiState state, StateStore store)
    {
        string root = Path.Combine(AppPaths.InstallsRoot, "runtime");
        foreach (string dir in new[] { AppPaths.InstallsRoot, root }) {
            if ((Directory.CreateDirectory(dir).Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException(I18n.Get("WrongFolder"));
        }
        var games = state.Games.ToArray();
        var saved = games.Select(g => (g.PhotonDirect, g.PhotonAddress, g.PhotonPort, g.PhotonPairEvent)).ToArray();
        var generated = new List<string>();
        foreach (var game in games.Where(g => g.IsInstalled))
            if (!string.Equals(Path.GetFullPath(game.InstallDir!), ModInstaller.InstallDirectoryFor(AppPaths.InstallsRoot, game.Id),
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFullPath(game.ConfigPath), Path.Combine(root, ModInstaller.RuntimeConfigFileNameFor(game.Id)),
                    StringComparison.OrdinalIgnoreCase)) throw new IOException(I18n.Get("WrongFolder"));

        var names = games.Select(g => ModInstaller.RuntimeConfigFileNameFor(g.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var backup = new UninstallTransaction();
        foreach (string file in Directory.GetFiles(root)) {
            string name = Path.GetFileName(file);
            if (name.EndsWith(".ini.slb-launch", StringComparison.OrdinalIgnoreCase))
                name = name[..^".slb-launch".Length];
            if (!name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)) continue;
            if (!names.Contains(name)) {
                using var input = File.OpenText(file);
                if (input.ReadLine() != "# SteamLanBridge (GUI)") continue;
            }
            backup.Remove(file);
        }
        try {
            foreach (var game in games) {
                game.PhotonDirect = false;
                game.PhotonAddress = "";
                game.PhotonPort = 30001;
                game.PhotonPairEvent = 191;
                if (game.IsInstalled) {
                    ModInstaller.PrepareRuntimeConfig(game);
                    generated.Add(game.ConfigPath);
                }
            }
            store.Save(state);
            backup.Commit();
        }
        catch {
            for (int i = 0; i < games.Length; i++)
                (games[i].PhotonDirect, games[i].PhotonAddress, games[i].PhotonPort, games[i].PhotonPairEvent) = saved[i];
            foreach (string file in generated) File.Delete(file);
            throw;
        }
    }
}
