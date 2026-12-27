using System.Globalization;
using System.Text.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace SteamLanBridge.Gui;

public static class I18n
{
    public const string Auto = "auto";
    public const string Simplified = "zh-Hans";
    public const string Traditional = "zh-Hant";
    public const string English = "en";

    public static IReadOnlyList<string> Languages { get; } = typeof(I18n).Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith("Locales/", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal))
        .Select(name => Path.GetFileNameWithoutExtension(name))
        .OrderBy(code => code switch { Simplified => 0, Traditional => 1, English => 2, _ => 3 })
        .ThenBy(code => code, StringComparer.Ordinal).ToArray();
    private static readonly Dictionary<string, Dictionary<string, string>> Catalogs =
        Languages.ToDictionary(language => language, ReadCatalog, StringComparer.Ordinal);

    public static string LanguageName(string code) => Catalogs[code].GetValueOrDefault("LanguageName") ?? code;

    public static string Preference { get; private set; } = Auto;
    public static string Language { get; private set; } = Resolve(Auto, CultureInfo.CurrentUICulture);

    public static string Resolve(string? preference, CultureInfo system)
    {
        if (preference != null && Catalogs.ContainsKey(preference)) return preference;
        if (system.TwoLetterISOLanguageName != "zh") {
            if (Catalogs.ContainsKey(system.Name)) return system.Name;
            return Catalogs.ContainsKey(system.TwoLetterISOLanguageName) ? system.TwoLetterISOLanguageName : English;
        }
        for (CultureInfo c = system; !c.Equals(CultureInfo.InvariantCulture); c = c.Parent)
        {
            if (c.Name is "zh-Hant" or "zh-TW" or "zh-HK" or "zh-MO") return Traditional;
            if (c.Name == "zh-Hans") return Simplified;
        }
        return Simplified;
    }

    public static void Load(string path)
    {
        string preference = Auto;
        try
        {
            if (File.Exists(path))
            {
                using StreamReader reader = File.OpenText(path);
                Span<char> buffer = stackalloc char[32];
                int count = reader.ReadBlock(buffer);
                if (count < buffer.Length) preference = buffer[..count].Trim().ToString();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Trace($"Cannot read language preference: {ex.Message}");
        }
        Apply(preference);
    }

    public static void Save(string path, string preference)
    {
        if (preference != Auto && !Catalogs.ContainsKey(preference))
            throw new ArgumentException("Unsupported language", nameof(preference));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, preference);
            File.Move(temp, path, true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        Apply(preference);
    }

    private static void Apply(string preference)
    {
        Preference = Catalogs.ContainsKey(preference) ? preference : Auto;
        Language = Resolve(Preference, CultureInfo.CurrentUICulture);
    }

    public static string Get(string key) =>
        Catalogs[Language].GetValueOrDefault(key) ?? Catalogs[English].GetValueOrDefault(key) ?? key;

    public static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);

    private static Dictionary<string, string> ReadCatalog(string language)
    {
        using Stream stream = typeof(I18n).Assembly.GetManifestResourceStream($"Locales/{language}.json")
            ?? throw new InvalidDataException($"Missing locale: {language}");
        var builtIn = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidDataException($"Invalid locale: {language}");
        string file = Path.Combine(AppContext.BaseDirectory, "locales", language + ".json");
        try {
            if (!File.Exists(file) || new FileInfo(file).Length > 1_000_000) return builtIn;
            var local = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file));
            if (local == null) return builtIn;
            foreach (var (key, value) in local) {
                if (!builtIn.TryGetValue(key, out var original) || value == original ||
                    string.IsNullOrWhiteSpace(value) || value.Length > 4096) continue;
                if (SamePlaceholders(original, value)) builtIn[key] = value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            Diagnostics.Trace($"Cannot read {language} translations: {ex.Message}");
        }
        return builtIn;
    }

    private static bool SamePlaceholders(string original, string translated)
    {
        static IEnumerable<string> Arguments(string value) => Regex.Matches(value, @"\{[^{}]*\}")
            .Select(m => m.Value).Order(StringComparer.Ordinal);
        try {
            return CompositeFormat.Parse(translated).MinimumArgumentCount == CompositeFormat.Parse(original).MinimumArgumentCount
                && Arguments(original).SequenceEqual(Arguments(translated));
        }
        catch (FormatException) { return false; }
    }
}
