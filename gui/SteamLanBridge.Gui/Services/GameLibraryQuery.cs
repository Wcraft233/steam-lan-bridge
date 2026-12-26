namespace SteamLanBridge.Gui;

public enum GameSortField
{
    Name,
    InstallStatus,
    Source,
    Engine,
}

public enum GameGroupField
{
    None,
    InstallStatus,
    Source,
    Engine,
}

public static class GameLibraryQuery
{
    public static List<GameEntry> Apply(
        IEnumerable<GameEntry> games,
        string? search,
        GameSortField sortField,
        bool descending)
    {
        string query = search?.Trim() ?? string.Empty;
        IEnumerable<GameEntry> filtered = games.Where(game => Matches(game, query));
        IOrderedEnumerable<GameEntry> ordered;
        if (descending)
        {
            ordered = sortField switch
            {
                GameSortField.InstallStatus => filtered.OrderByDescending(StatusRank),
                GameSortField.Source => filtered.OrderByDescending(game => game.Source),
                GameSortField.Engine => filtered.OrderByDescending(game => game.EngineLabel, StringComparer.CurrentCultureIgnoreCase),
                _ => filtered.OrderByDescending(game => game.Name, StringComparer.CurrentCultureIgnoreCase),
            };
        }
        else
        {
            ordered = sortField switch
            {
                GameSortField.InstallStatus => filtered.OrderBy(StatusRank),
                GameSortField.Source => filtered.OrderBy(game => game.Source),
                GameSortField.Engine => filtered.OrderBy(game => game.EngineLabel, StringComparer.CurrentCultureIgnoreCase),
                _ => filtered.OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase),
            };
        }
        return ordered
            .ThenBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(game => game.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string GroupName(GameEntry game, GameGroupField field) => field switch
    {
        GameGroupField.InstallStatus => !game.IsInstalled
            ? I18n.Get("NotInstalled")
            : ModVersioning.IsUpgradeAvailable(game)
                ? I18n.Get("UpdateAvailable")
                : I18n.Get("Installed"),
        GameGroupField.Source => SourceLabel(game.Source),
        GameGroupField.Engine => game.EngineLabel,
        _ => I18n.Get("AllGames"),
    };

    public static string StatusLabel(GameEntry game) => game.IsInstalled
        ? I18n.Get("Installed")
        : !game.IsAvailable
            ? I18n.Get("FileMissing")
            : !game.CanInstall
                ? I18n.Get("Unsupported")
                : I18n.Get("NotInstalled");

    public static string SourceIconName(GameSource source) => source switch
    {
        GameSource.Steam => "steam",
        GameSource.Epic => "epic",
        GameSource.Uplay => "uplay",
        _ => "import",
    };

    public static string SourceLabel(GameSource source) => source switch
    {
        GameSource.Steam => "Steam",
        GameSource.Epic => "Epic Games",
        GameSource.Uplay => "Uplay",
        _ => I18n.Get("Imported"),
    };

    public static string EngineIconName(string? engineName)
    {
        if (engineName?.StartsWith("Unity", StringComparison.OrdinalIgnoreCase) == true) return "unity";
        if (string.Equals(engineName, "Unreal Engine", StringComparison.OrdinalIgnoreCase)) return "unreal";
        if (string.Equals(engineName, "Godot", StringComparison.OrdinalIgnoreCase)) return "godot";
        if (string.Equals(engineName, "Electron", StringComparison.OrdinalIgnoreCase)) return "chrome";
        if (string.Equals(engineName, "Java", StringComparison.OrdinalIgnoreCase)) return "java";
        return string.Empty;
    }

    private static bool Matches(GameEntry game, string query)
    {
        if (query.Length == 0) return true;
        return new[]
        {
            game.Name,
            game.ExecutablePath,
            game.SteamAppId,
            game.EngineName,
            game.EngineLabel,
            game.LoaderName,
        }.Any(value => value?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true);
    }

    private static int StatusRank(GameEntry game) => !game.IsInstalled
        ? 2
        : ModVersioning.IsUpgradeAvailable(game)
            ? 1
            : 0;
}
