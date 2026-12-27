using System.Diagnostics;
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

public sealed record GuiRelease(Version Version, string Tag, string? Digest, long Size);
public enum UpdateStage { Download, Verify, Install, Complete }
public readonly record struct TransferProgress(UpdateStage Stage, long Bytes, long Total, double BytesPerSecond);

public sealed partial class Updates : IDisposable
{
    private const string Repo = "Wcraft233/steam-lan-bridge";
    private const string Archive = "SteamLanBridge-Gui-win-x64.zip";
    private const int MaxArchive = 180 * 1024 * 1024;
    private readonly HttpClient _client;

    public Updates(HttpMessageHandler? handler = null, UpdateProxy? proxy = null)
    {
        _client = new HttpClient(handler ?? (proxy ?? UpdateProxy.Load()).Handler()) { Timeout = TimeSpan.FromSeconds(90) };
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
        Read($"https://raw.githubusercontent.com/{Repo}/main/compatibility/v2/games.json", 2_000_000, ct);

    public async Task<GuiRelease> Check(CancellationToken ct)
    {
        using var data = JsonDocument.Parse(await Read($"https://api.github.com/repos/{Repo}/releases/latest", 1_000_000, ct));
        var root = data.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) || tag != "v" + version ||
            root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()) throw Invalid();
        var files = root.GetProperty("assets").EnumerateArray().ToDictionary(a => a.GetProperty("name").GetString()!);
        if (!files.TryGetValue(Archive, out var archive) || !files.ContainsKey(Archive + ".sha256")) throw Invalid();
        if (!archive.TryGetProperty("size", out var size) || !size.TryGetInt64(out long length) ||
            length is <= 0 or > MaxArchive) throw Invalid();
        return new GuiRelease(version, tag, archive.TryGetProperty("digest", out var digest) ? digest.GetString() : null, length);
    }

    public async Task Install(GuiRelease release, string executable, Action<ProcessStartInfo> restart,
        CancellationToken ct, IProgress<TransferProgress>? progress = null)
    {
        if (release.Tag != "v" + release.Version || release.Version <= Version.Parse(ModVersioning.Current)
            || release.Size is <= 0 or > MaxArchive) throw Invalid();
        executable = Path.GetFullPath(executable);
        string root = Path.GetDirectoryName(executable)!;
        if (!File.Exists(executable) || !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw Invalid();
        string baseUrl = $"https://github.com/{Repo}/releases/download/{release.Tag}/{Archive}";
        var checksum = Encoding.ASCII.GetString(await Read(baseUrl + ".sha256", 512, ct).ConfigureAwait(false))
            .Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (checksum.Length != 2 || checksum[1] != Archive || checksum[0].Length != 64) throw Invalid();
        string id = Guid.NewGuid().ToString("N");
        string stage = Path.Combine(root, ".slb-update-" + id);
        string unpack = Path.Combine(stage, "unpacked");
        bool keepBackup = false;
        using var updateLock = new FileStream(Path.Combine(root, ".slb-update.lock"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        Directory.CreateDirectory(stage);
        try
        {
            await using var file = new FileStream(Path.Combine(stage, Archive), FileMode.CreateNew, FileAccess.ReadWrite,
                FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await Download(baseUrl, file, release.Size, progress, ct).ConfigureAwait(false);
            progress?.Report(new(UpdateStage.Verify, file.Length, release.Size, 0));
            file.Position = 0;
            string hash = Convert.ToHexString(await SHA256.HashDataAsync(file, ct).ConfigureAwait(false));
            if (!hash.Equals(checksum[0], StringComparison.OrdinalIgnoreCase) ||
                (release.Digest != null && !("sha256:" + hash).Equals(release.Digest, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException(I18n.Get("ChecksumMismatch"));

            progress?.Report(new(UpdateStage.Install, file.Length, release.Size, 0));
            file.Position = 0;
            await Task.Run(() => {
                using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
                if (zip.Entries.Count > 4096 || zip.Entries.Sum(e => e.Length) > 600L * 1024 * 1024 ||
                    zip.Entries.Any(e => e.FullName.Contains(':'))) throw Invalid();
                zip.ExtractToDirectory(unpack);
                if (!File.Exists(Path.Combine(unpack, ManagerExe)) || !File.Exists(Path.Combine(unpack, "Assets/Icons/close.png")))
                    throw Invalid();
                foreach (var arch in new[] { "x86", "x64" })
                    foreach (var name in new[] { "SteamLanBridge.dll", "slb_launch.exe", "version.dll",
                        "loaders/SteamLanBridge.BepInEx5.dll", "loaders/SteamLanBridge.MelonLoader.dll" })
                        if (!File.Exists(Path.Combine(unpack, "payload", arch, name))) throw Invalid();
                ApplyUpdate(unpack, executable, id, restart, ct, out keepBackup);
            }, ct).ConfigureAwait(false);
            progress?.Report(new(UpdateStage.Complete, release.Size, release.Size, 0));
        }
        finally {
            if (!keepBackup) {
                try { Directory.Delete(stage, true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    Diagnostics.Trace("Update cleanup: " + ex.Message);
                }
            }
        }
    }

    private async Task Download(string url, FileStream destination, long size,
        IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(TimeSpan.FromSeconds(90));
        using var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != size) throw Invalid();
        await using var input = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        long received = 0, previous = 0;
        byte[] buffer = new byte[81920];
        progress?.Report(new(UpdateStage.Download, 0, size, 0));
        while (true)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(90));
            int read = await input.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
            if (read == 0) break;
            received += read;
            if (received > size) throw Invalid();
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            if (watch.ElapsedMilliseconds >= 250 || received == size) {
                double speed = (received - previous) / Math.Max(watch.Elapsed.TotalSeconds, .001);
                progress?.Report(new(UpdateStage.Download, received, size, speed));
                previous = received;
                watch.Restart();
            }
        }
        if (received != size) throw Invalid();
        await destination.FlushAsync(ct).ConfigureAwait(false);
    }

    private static InvalidDataException Invalid() => new(I18n.Get("InvalidUpdate"));
    public void Dispose() => _client.Dispose();
}
