using System.Globalization;
using System.Text.Json;

namespace SteamLanBridge.Gui;

public static class I18n
{
    public const string Auto = "auto";
    public const string Simplified = "zh-Hans";
    public const string Traditional = "zh-Hant";
    public const string English = "en";

    private static readonly Dictionary<string, Dictionary<string, string>> Catalogs = new()
    {
        [Simplified] = ReadCatalog(Simplified),
        [Traditional] = ReadCatalog(Traditional),
        [English] = ReadCatalog(English),
    };

    public static string Preference { get; private set; } = Auto;
    public static string Language { get; private set; } = Resolve(Auto, CultureInfo.CurrentUICulture);

    public static string Resolve(string? preference, CultureInfo system)
    {
        if (preference is Simplified or Traditional or English) return preference;
        if (system.TwoLetterISOLanguageName != "zh") return English;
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
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidDataException($"Invalid locale: {language}");
    }
}
