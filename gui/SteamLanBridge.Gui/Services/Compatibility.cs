using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SteamLanBridge.Gui;

public sealed record GameProfile(string AppId, string Name, string Executable, string Transport, string Loader,
    string[] EntryPoints, string Ui, int IntervalMs);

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

    public static Compatibility Parse(byte[] json)
    {
        var result = JsonSerializer.Deserialize<Compatibility>(json, Options);
        static bool Valid(string? text) => text is { Length: > 0 and <= 120 } && !text.Any(char.IsControl);
        if (result is not { Revision: > 0, Games.Length: > 0 and <= 5000 } ||
            result.Games.Any(p => p == null || !Valid(p.AppId) || !Regex.IsMatch(p.AppId, @"^[1-9][0-9]{0,9}$") ||
                !Valid(p.Name) || !Valid(p.Executable) || Path.GetFileName(p.Executable) != p.Executable ||
                !p.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                p.Transport is not ("Steam" or "EOS" or "PhotonPUN") || !Valid(p.Loader) ||
                p.Ui is not ("popup" or "overlay" or "auto") || p.IntervalMs is < 100 or > 60000 ||
                p.EntryPoints is not { Length: > 0 and <= 32 } || !p.EntryPoints.All(Valid)) ||
            result.Games.DistinctBy(p => p.AppId).Count() != result.Games.Length)
            throw new InvalidDataException(I18n.Get("BadManifest"));
        return result;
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

    public GameProfile? Match(GameEntry game) => Games.FirstOrDefault(p =>
        string.IsNullOrEmpty(game.SteamAppId)
            ? string.Equals(p.Executable, Path.GetFileName(game.ExecutablePath), StringComparison.OrdinalIgnoreCase)
            : p.AppId == game.SteamAppId);

    // Only the bundled adapter can opt in to the PEAK transport. Manifest names are for display.
    public static bool IsPeak(GameEntry game) =>
        (string.IsNullOrEmpty(game.SteamAppId) || game.SteamAppId == "3527290") &&
        string.Equals(Path.GetFileName(game.ExecutablePath), "PEAK.exe", StringComparison.OrdinalIgnoreCase) &&
        game.Bitness == GameBitness.X64;
}
