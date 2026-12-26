using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SteamLanBridge.Gui;

public sealed record UpdateProxy(string Mode = "system", string Address = "")
{
    private static string SettingsPath => Path.Combine(AppPaths.Root, "updates.json");

    public HttpClientHandler Handler()
    {
        if (Mode == "system") return new HttpClientHandler();
        if (Mode == "direct") return new HttpClientHandler { UseProxy = false };
        if (Mode != "custom" || !Uri.TryCreate(Address, UriKind.Absolute, out var proxy) ||
            proxy.Scheme is not ("http" or "https" or "socks5") || proxy.Host.Length == 0 ||
            proxy.Port is < 1 or > 65535 || proxy.UserInfo != "" || proxy.PathAndQuery != "/" || proxy.Fragment != "")
            throw new InvalidDataException(I18n.Get("ProxyInvalid"));
        return new HttpClientHandler { UseProxy = true, Proxy = new WebProxy(proxy) };
    }

    public static UpdateProxy Load()
    {
        if (!File.Exists(SettingsPath)) return new();
        return JsonSerializer.Deserialize<UpdateProxy>(File.ReadAllBytes(SettingsPath))
            ?? throw new InvalidDataException(I18n.Get("ProxyInvalid"));
    }

    public void Save()
    {
        using var handler = Handler();
        Compatibility.SaveFile(SettingsPath, JsonSerializer.SerializeToUtf8Bytes(this));
    }
}

public sealed record GuiRelease(Version Version, string Tag, string? Digest);

public sealed class Updates : IDisposable
{
    private const string Repo = "Wcraft233/steam-lan-bridge";
    private const string Archive = "SteamLanBridge-Gui-win-x64.zip";
    private const int MaxArchive = 180 * 1024 * 1024;
    private readonly HttpClient _client;

    public Updates(HttpMessageHandler? handler = null)
    {
        _client = new HttpClient(handler ?? UpdateProxy.Load().Handler()) { Timeout = TimeSpan.FromSeconds(90) };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("SteamLanBridge/" + ModVersioning.Current);
    }

    private async Task<byte[]> Read(string url, int limit, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(100));
        using var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw Invalid();
        await response.Content.LoadIntoBufferAsync(limit).WaitAsync(timeout.Token);
        return await response.Content.ReadAsByteArrayAsync(timeout.Token);
    }

    public Task<byte[]> Manifest(CancellationToken ct) =>
        Read($"https://raw.githubusercontent.com/{Repo}/main/compatibility/games.json", 2_000_000, ct);

    public async Task<GuiRelease> Check(CancellationToken ct)
    {
        using var data = JsonDocument.Parse(await Read($"https://api.github.com/repos/{Repo}/releases/latest", 1_000_000, ct));
        var root = data.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) || tag != "v" + version ||
            root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()) throw Invalid();
        var files = root.GetProperty("assets").EnumerateArray().ToDictionary(a => a.GetProperty("name").GetString()!);
        if (!files.TryGetValue(Archive, out var archive) || !files.ContainsKey(Archive + ".sha256")) throw Invalid();
        return new GuiRelease(version, tag, archive.TryGetProperty("digest", out var digest) ? digest.GetString() : null);
    }

    public async Task<string> Install(GuiRelease release, string root, CancellationToken ct)
    {
        if (release.Tag != "v" + release.Version || release.Version <= Version.Parse(ModVersioning.Current)) throw Invalid();
        string baseUrl = $"https://github.com/{Repo}/releases/download/{release.Tag}/{Archive}";
        var checksum = Encoding.ASCII.GetString(await Read(baseUrl + ".sha256", 512, ct)).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (checksum.Length != 2 || checksum[1] != Archive || checksum[0].Length != 64) throw Invalid();
        byte[] content = await Read(baseUrl, MaxArchive, ct);
        ct.ThrowIfCancellationRequested();
        return await Task.Run(() => {
            string hash = Convert.ToHexString(SHA256.HashData(content));
            if (!hash.Equals(checksum[0], StringComparison.OrdinalIgnoreCase) ||
                (release.Digest != null && !("sha256:" + hash).Equals(release.Digest, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException(I18n.Get("ChecksumMismatch"));
            string stage = Path.Combine(root, ".stage-" + Guid.NewGuid().ToString("N"));
            string dest = Path.Combine(root, release.Tag);
            Directory.CreateDirectory(stage);
            try
            {
                using var zip = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
                if (zip.Entries.Count > 4096 || zip.Entries.Sum(e => e.Length) > 600L * 1024 * 1024 ||
                    zip.Entries.Any(e => e.FullName.Contains(':'))) throw Invalid();
                zip.ExtractToDirectory(stage);
                const string exe = "SteamLanBridge.Gui.exe";
                if (!File.Exists(Path.Combine(stage, exe)) || !File.Exists(Path.Combine(stage, "Assets/Icons/close.png")))
                    throw Invalid();
                foreach (var arch in new[] { "x86", "x64" })
                    foreach (var file in new[] { "SteamLanBridge.dll", "slb_launch.exe", "version.dll",
                        "loaders/SteamLanBridge.BepInEx5.dll", "loaders/SteamLanBridge.MelonLoader.dll" })
                        if (!File.Exists(Path.Combine(stage, "payload", arch, file))) throw Invalid();
                ct.ThrowIfCancellationRequested();
                if (Directory.Exists(dest)) dest += "-" + Guid.NewGuid().ToString("N")[..8];
                Directory.Move(stage, dest);
                return Path.Combine(dest, exe);
            }
            finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
        }, ct);
    }

    private static InvalidDataException Invalid() => new(I18n.Get("InvalidUpdate"));
    public void Dispose() => _client.Dispose();
}
