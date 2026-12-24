using System.Globalization;
using System.Text;
using Microsoft.Win32;
using ValveKeyValue;

namespace SteamLanBridge.Gui;

/// <summary>
/// Reads localized game names from Steam's local appinfo cache and Steam's
/// configured UI language. Nothing is downloaded from the network.
/// </summary>
public static class SteamLocalMetadata
{
    public static string ReadSteamLanguage()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            string? language = key?.GetValue("Language") as string;
            if (!string.IsNullOrWhiteSpace(language)) return language.Trim().ToLowerInvariant();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }
        return "english";
    }

    public static int ShardIndex(uint appId)
    {
        unchecked
        {
            uint hash = appId;
            hash ^= hash >> 16;
            hash *= 0x85EBCA6Bu;
            hash ^= hash >> 13;
            hash *= 0xC2B2AE35u;
            hash ^= hash >> 16;
            return (int)(hash & 0xFFu);
        }
    }

    public static Dictionary<string, string> ReadLocalizedNames(
        string steamRoot,
        string language,
        IEnumerable<string> appIds)
    {
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        HashSet<uint> wanted = new();
        foreach (string appId in appIds)
        {
            if (uint.TryParse(appId, NumberStyles.None, CultureInfo.InvariantCulture, out uint parsed))
            {
                wanted.Add(parsed);
            }
        }
        if (wanted.Count == 0) return names;

        string languageKey = string.IsNullOrWhiteSpace(language) ? "english" : language.Trim().ToLowerInvariant();
        string appInfoDirectory = Path.Combine(steamRoot, "appcache", "appinfo");
        if (Directory.Exists(appInfoDirectory))
        {
            HashSet<int> shards = wanted.Select(ShardIndex).ToHashSet();
            foreach (int shard in shards)
            {
                string file = Path.Combine(appInfoDirectory, $"appinfo_{shard:x2}.vdf");
                if (!File.Exists(file)) continue;
                try
                {
                    ReadShard(file, wanted, languageKey, names);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
                {
                    Diagnostics.Trace($"appinfo shard read failed: {Path.GetFileName(file)}: {ex.Message}");
                }
            }
            return names;
        }

        string singleFile = Path.Combine(steamRoot, "appcache", "appinfo.vdf");
        if (File.Exists(singleFile))
        {
            try
            {
                ReadSingleFile(singleFile, wanted, languageKey, names);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                Diagnostics.Trace($"appinfo.vdf read failed: {ex.Message}");
            }
        }
        return names;
    }

    public static void RefreshStateNames(GuiState state)
    {
        try
        {
            string? steamRoot = SteamScanner.FindSteamRoot();
            if (string.IsNullOrWhiteSpace(steamRoot)) return;
            List<GameEntry> steamGames = state.Games
                .Where(game => game.Source == GameSource.Steam && !string.IsNullOrWhiteSpace(game.SteamAppId))
                .ToList();
            if (steamGames.Count == 0) return;
            Dictionary<string, string> names = ReadLocalizedNames(
                steamRoot,
                ReadSteamLanguage(),
                steamGames.Select(game => game.SteamAppId!));
            foreach (GameEntry game in steamGames)
            {
                if (game.SteamAppId is not null && names.TryGetValue(game.SteamAppId, out string? localized) &&
                    !string.IsNullOrWhiteSpace(localized))
                {
                    game.Name = localized;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            Diagnostics.Trace($"Steam localized name refresh failed: {ex.Message}");
        }
    }

    private static void ReadShard(string file, HashSet<uint> wanted, string language, Dictionary<string, string> names)
    {
        using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using BinaryReader reader = new(stream, Encoding.UTF8, leaveOpen: true);
        uint magic = reader.ReadUInt32();
        int version = (int)(magic & 0xFFu);
        magic >>= 8;
        if (magic != 0x075644u || version < 42) return;

        reader.ReadUInt32(); // universe
        reader.ReadUInt32(); // shard index
        reader.ReadUInt32(); // shard count
        uint appCount = reader.ReadUInt32();
        uint indexSize = reader.ReadUInt32();
        uint stringCount = reader.ReadUInt32();
        uint stringTableSize = reader.ReadUInt32();
        reader.ReadUInt32(); // data size
        reader.ReadUInt32(); // index CRC
        reader.ReadUInt32(); // header CRC

        long indexOffset = stream.Position;
        long stringTableOffset = indexOffset + indexSize;
        long dataStart = stringTableOffset + stringTableSize;
        if (stringCount > 5_000_000 || indexOffset + indexSize + stringTableSize > stream.Length) return;

        stream.Position = stringTableOffset;
        StringTable stringTable = ReadStringTable(stream, (int)stringCount);
        KVSerializer deserializer = KVSerializer.Create(KVSerializationFormat.KeyValues1Binary);
        KVSerializerOptions options = new() { StringTable = stringTable };

        stream.Position = indexOffset;
        for (uint i = 0; i < appCount; ++i)
        {
            uint appId = reader.ReadUInt32();
            uint dataOffset = reader.ReadUInt32();
            uint dataSize = reader.ReadUInt32();
            uint summarySize = reader.ReadUInt32();
            long nextEntry = stream.Position + summarySize;
            if (wanted.Contains(appId))
            {
                long dataPosition = dataStart + dataOffset;
                if (dataSize > 20 && dataPosition + dataSize <= stream.Length)
                {
                    stream.Position = dataPosition + 20; // binary VDF SHA-1
                    KVObject root = deserializer.Deserialize(stream, options);
                    string? localized = ExtractLocalizedName(root, language);
                    if (!string.IsNullOrWhiteSpace(localized))
                    {
                        names[appId.ToString(CultureInfo.InvariantCulture)] = localized;
                    }
                }
            }
            stream.Position = nextEntry;
        }
    }

    private static void ReadSingleFile(string file, HashSet<uint> wanted, string language, Dictionary<string, string> names)
    {
        using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using BinaryReader reader = new(stream, Encoding.UTF8, leaveOpen: true);
        uint magic = reader.ReadUInt32();
        int version = (int)(magic & 0xFFu);
        magic >>= 8;
        if (magic != 0x075644u || version < 40) return;

        reader.ReadUInt32(); // universe
        KVSerializerOptions options = new();
        if (version >= 41)
        {
            long stringTableOffset = reader.ReadInt64();
            long resume = stream.Position;
            if (stringTableOffset > 0 && stringTableOffset < stream.Length)
            {
                stream.Position = stringTableOffset;
                uint stringCount = reader.ReadUInt32();
                if (stringCount <= 5_000_000)
                {
                    options.StringTable = ReadStringTable(stream, (int)stringCount);
                }
            }
            stream.Position = resume;
        }

        KVSerializer deserializer = KVSerializer.Create(KVSerializationFormat.KeyValues1Binary);
        while (stream.Position + 4 <= stream.Length)
        {
            uint appId = reader.ReadUInt32();
            if (appId == 0) break;
            uint size = reader.ReadUInt32();
            long end = stream.Position + size;
            reader.ReadUInt32(); // info state
            reader.ReadUInt32(); // last updated
            reader.ReadUInt64(); // PICS token
            reader.ReadBytes(20); // text appinfo SHA-1
            reader.ReadUInt32(); // change number
            if (version >= 40) reader.ReadBytes(20); // binary VDF SHA-1

            if (wanted.Contains(appId) && stream.Position < end)
            {
                KVObject root = deserializer.Deserialize(stream, options);
                string? localized = ExtractLocalizedName(root, language);
                if (!string.IsNullOrWhiteSpace(localized))
                {
                    names[appId.ToString(CultureInfo.InvariantCulture)] = localized;
                }
            }
            stream.Position = end;
        }
    }

    private static string? ExtractLocalizedName(KVObject root, string language)
    {
        KVObject? common = FindCommon(root);
        if (common is null) return null;

        KVObject? localized = common.Children.FirstOrDefault(child =>
            string.Equals(child.Name, "name_localized", StringComparison.OrdinalIgnoreCase));
        if (localized is not null)
        {
            KVObject? match = localized.Children.FirstOrDefault(child =>
                string.Equals(child.Name, language, StringComparison.OrdinalIgnoreCase));
            string? value = match?.Value?.ToString();
            if (!string.IsNullOrWhiteSpace(value) && value != "[Collection]") return value.Trim();
        }

        KVObject? plain = common.Children.FirstOrDefault(child =>
            string.Equals(child.Name, "name", StringComparison.OrdinalIgnoreCase));
        string? fallback = plain?.Value?.ToString();
        return string.IsNullOrWhiteSpace(fallback) || fallback == "[Collection]" ? null : fallback.Trim();
    }

    private static KVObject? FindCommon(KVObject root)
    {
        Queue<KVObject> pending = new();
        pending.Enqueue(root);
        while (pending.Count > 0)
        {
            KVObject current = pending.Dequeue();
            if (string.Equals(current.Name, "common", StringComparison.OrdinalIgnoreCase)) return current;
            foreach (KVObject child in current.Children) pending.Enqueue(child);
        }
        return null;
    }

    private static StringTable ReadStringTable(Stream stream, int count)
    {
        string[] strings = new string[count];
        for (int i = 0; i < count; ++i)
        {
            strings[i] = ReadNullTerminatedUtf8(stream);
        }
        return new StringTable(strings);
    }

    private static string ReadNullTerminatedUtf8(Stream stream)
    {
        using MemoryStream buffer = new();
        while (true)
        {
            int value = stream.ReadByte();
            if (value <= 0) break;
            buffer.WriteByte((byte)value);
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
