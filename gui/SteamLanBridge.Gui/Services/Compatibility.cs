using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SteamLanBridge.Gui;

// Only bridge events that already exist in the native adapter can be selected.
public sealed record RoleTriggers(string[] Host, string[] Join, string[] Reset)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; init; }
    public bool IsValid()
    {
        static bool Allowed(string[]? names, params string[] allowed) =>
            names != null && names.Length <= allowed.Length && names.Distinct().Count() == names.Length &&
            names.All(n => allowed.Contains(n));
        return Unknown is not { Count: > 0 } &&
               Allowed(Host, "Steam.CreateLobby", "Steam.CreateListenSocketP2P", "Steam.AcceptConnection",
                   "Steam.AcceptP2PSessionWithUser", "EOS.AcceptConnection") &&
               Allowed(Join, "Steam.ConnectP2P", "Steam.SendP2PPacket", "EOS.SendPacket") && Join.Length > 0 &&
               Allowed(Reset, "Steam.CloseListenSocket", "Steam.CreateLobby", "Steam.CreateListenSocketP2P") &&
               !Host.Intersect(Reset).Any();
    }
}

public sealed record GameProfile(string AppId, string Name, string Executable, string Transport = "", string Loader = "",
    string[]? EntryPoints = null, string Ui = "", int IntervalMs = 0)
{
    [JsonIgnore] public bool DetectedLocally { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameSuitability? Suitability { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoleTriggers? RoleTriggers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? MinVersion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? MaxVersion { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; init; }
    [JsonIgnore] internal bool Blocked { get; init; }
    [JsonIgnore] public bool HasSolution => EntryPoints is { Length: > 0 };
    [JsonIgnore] public string Label => RequirementError() != null ? I18n.Get("Incompatible") : Suitability?.Label ?? I18n.Get("ProfileAvailable");
    [JsonIgnore] public string ListLabel => Suitability == null && RequirementError() == null ? Name : $"{Name}  ·  {Label}";
    [JsonIgnore] public string Description => RequirementError() ?? Suitability?.Explanation ??
        (HasSolution ? $"{Name} · {Transport} · {Loader}" : Label);

    internal bool ValidRange()
    {
        static bool Valid(string? value) => value == null ||
            Version.TryParse(value, out var version) && version.Build >= 0 && version.Revision == -1 && version.ToString() == value;
        return Valid(MinVersion) && Valid(MaxVersion) &&
            (MinVersion == null || MaxVersion == null || Version.Parse(MinVersion) <= Version.Parse(MaxVersion));
    }

    internal string? RequirementError(string? installed = null)
    {
        if (MinVersion != null || MaxVersion != null) {
            var current = Version.Parse(ModVersioning.Current);
            if (MinVersion != null && current < Version.Parse(MinVersion)) return I18n.Format("ProfileMinimum", MinVersion);
            if (MaxVersion != null && current > Version.Parse(MaxVersion)) return I18n.Format("ProfileMaximum", MaxVersion);
            if (installed != null) {
                if (!Version.TryParse(installed, out var mod) || MinVersion != null && mod < Version.Parse(MinVersion))
                    return I18n.Format("UpgradeTo", ModVersioning.Current);
                if (MaxVersion != null && mod > Version.Parse(MaxVersion)) return I18n.Format("ProfileMaximum", MaxVersion);
            }
        }
        if (Unknown is { Count: > 0 } || RoleTriggers?.IsValid() == false ||
            Transport is not ("" or "Steam" or "EOS" or "PhotonPUN")) return I18n.Get("ProfileNeedsUpdate");
        return null;
    }

    internal GameProfile ForVersion(string? installed)
    {
        string? reason = RequirementError(installed);
        return reason == null ? this : new GameProfile(AppId, Name, Executable) {
            Blocked = true, Suitability = new GameSuitability("incompatible", Reason: reason)
        };
    }
}

public sealed record Compatibility(int Revision, GameProfile[] Games)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8
    };
    private static string Cache => Path.Combine(AppPaths.Root, "games.json");
    private static readonly Lazy<Compatibility> Initial = new(Read);
    private static Compatibility? _current;
    public static Compatibility Current => _current ?? Initial.Value;

    private static bool ValidProfile(GameProfile? p, bool manual = false)
    {
        static bool Valid(string? text) => text is { Length: > 0 and <= 120 } && !string.IsNullOrWhiteSpace(text) && !text.Any(char.IsControl);
        if (p == null || !Valid(p.Name) || !Valid(p.Executable) || Path.GetFileName(p.Executable) != p.Executable ||
            !p.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || p.Suitability?.IsValid() == false)
            return false;
        if (!(manual && string.IsNullOrEmpty(p.AppId)) &&
            (!Valid(p.AppId) || !Regex.IsMatch(p.AppId, @"^[1-9][0-9]{0,9}$"))) return false;

        if (!p.ValidRange() || p.RoleTriggers != null && p.Transport is not ("Steam" or "EOS")) return false;
        // Entries with just a suitability rating do not change runtime settings.
        if (!p.HasSolution)
            return p.Suitability != null && p.Transport == "" && p.Loader == "" && p.Ui == "" && p.IntervalMs == 0;
        return Valid(p.Transport) && Valid(p.Loader) &&
            p.Ui is "popup" or "overlay" or "auto" && p.IntervalMs is >= 100 and <= 60000 &&
            p.EntryPoints is { Length: > 0 and <= 32 } && p.EntryPoints.All(Valid);
    }

    public static Compatibility Parse(byte[] json)
    {
        var result = JsonSerializer.Deserialize<Compatibility>(json, Options);
        if (result is not { Revision: > 0, Games.Length: > 0 and <= 5000 } ||
            result.Games.Any(p => !ValidProfile(p)) ||
            result.Games.DistinctBy(p => p.AppId).Count() != result.Games.Length)
            throw new InvalidDataException(I18n.Get("BadManifest"));
        return result;
    }

    // Local trials accept a single editable profile or the same manifest as the update service.
    // Never install this content into the global cache, even if its revision is newer.
    public static GameProfile Import(GameEntry game, string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length is <= 0 or > 2_000_000) throw new InvalidDataException(I18n.Get("BadManifest"));
        using var reader = new StreamReader(input, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        using var doc = JsonDocument.Parse(reader.ReadToEnd(), new JsonDocumentOptions { MaxDepth = 8 });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException(I18n.Get("BadManifest"));
        var exe = Path.GetFileName(game.ExecutablePath);
        bool manual = string.IsNullOrEmpty(game.SteamAppId);
        bool Matches(GameProfile p) => (manual || p.AppId == game.SteamAppId) &&
            string.Equals(p.Executable, exe, StringComparison.OrdinalIgnoreCase);
        GameProfile? chosen;
        if (doc.RootElement.TryGetProperty("games", out _)) {
            var matches = Parse(JsonSerializer.SerializeToUtf8Bytes(doc.RootElement)).Games.Where(Matches).ToArray();
            chosen = matches.Length == 1 ? matches[0] : null;
        } else {
            chosen = doc.RootElement.Deserialize<GameProfile>(Options);
            if (chosen == null || !Matches(chosen)) throw new InvalidDataException(I18n.Get("WrongProfile"));
            if (!ValidProfile(chosen, manual)) throw new InvalidDataException(I18n.Get("BadManifest"));
        }
        if (chosen == null) throw new InvalidDataException(I18n.Get("WrongProfile"));
        if (chosen.RequirementError() is { } reason) throw new InvalidDataException(reason);
        if (chosen.HasSolution && chosen.Loader is not ("BepInEx 5" or "MelonLoader" or "UE4SS" or "version.dll" or "auto"))
            throw new InvalidDataException(I18n.Get("UnsupportedLoader"));
        return chosen;
    }

    public static void SaveDraft(GameEntry game, GameProfile? profile, string path, GameSuitability? rating = null)
    {
        var draft = (profile ?? new GameProfile("", "", "", "Steam", string.IsNullOrWhiteSpace(game.LoaderName) ? "auto" : game.LoaderName,
            ["SteamAPI_Init"], "auto", 1000)) with {
            AppId = game.SteamAppId ?? "", Name = game.Name, Executable = Path.GetFileName(game.ExecutablePath),
            Suitability = rating ?? profile?.Suitability
        };
        SaveFile(path, JsonSerializer.SerializeToUtf8Bytes(draft, new JsonSerializerOptions(Options) { WriteIndented = true }));
    }

    private static Compatibility Read()
    {
        using var stream = typeof(Compatibility).Assembly.GetManifestResourceStream("games.json")!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var bundled = Parse(bytes.ToArray());
        try
        {
            if (File.Exists(Cache) && new FileInfo(Cache).Length <= 2_000_000) {
                var cached = Parse(File.ReadAllBytes(Cache));
                if (cached.Revision > bundled.Revision) return cached;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { }
        return bundled;
    }

    public static bool Apply(byte[] json)
    {
        if (json.Length > 2_000_000) throw new InvalidDataException(I18n.Get("BadManifest"));
        var next = Parse(json);
        if (next.Revision <= Current.Revision) return false;
        SaveFile(Cache, json);
        _current = next;
        return true;
    }

    internal static void SaveFile(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, data); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public GameProfile? Lookup(GameEntry game, bool forInstall = false)
    {
        var profile = Games.FirstOrDefault(p => string.IsNullOrEmpty(game.SteamAppId)
            ? string.Equals(p.Executable, Path.GetFileName(game.ExecutablePath), StringComparison.OrdinalIgnoreCase)
            : p.AppId == game.SteamAppId);
        return profile?.ForVersion(game.IsInstalled && !forInstall ? game.InstalledVersion ?? "" : null) ?? PhotonSupport.Detect(game);
    }

    public GameProfile? Match(GameEntry game, bool forInstall = false)
    {
        var entry = Lookup(game, forInstall);
        if (entry?.Blocked == true) return null;
        return entry is { HasSolution: false } ? PhotonSupport.Detect(game) : entry;
    }

    public GameSuitability? InstallWarning(GameEntry game, GameProfile? imported = null)
    {
        if (imported?.Suitability is { Incompatible: true } local) return local;
        return Lookup(game, forInstall: true)?.Suitability is { Incompatible: true } known ? known : null;
    }

    public static bool IsPhoton(GameEntry game) => Current.Match(game)?.Transport == "PhotonPUN";
}
