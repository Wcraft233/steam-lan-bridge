using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SteamLanBridge.Gui;

public static class DiagnosticReport
{
    public static void Export(GameEntry game, string destination, string? gameLog = null)
    {
        if (!game.IsInstalled) throw new InvalidOperationException(I18n.Get("InstallFirst"));
        string dir = game.InstallDir!;
        var entries = new List<string>();
        var status = new Dictionary<string, string>();
        string statusPath = Path.Combine(dir, "slb_status.txt");
        if (File.Exists(statusPath))
            foreach (string line in Tail(statusPath, 32768))
            {
                string[] pair = line.Split('=', 2);
                if (pair.Length == 2 && pair[0] is "updated" or "bridge.mode" or "steam.adapter" or
                    "detected.tcp" or "detected.udp" or "detected.tcp_other_connections" or "detected.summary")
                    if (Regex.IsMatch(pair[1], @"^[A-Za-z0-9 :\-]{1,64}$")) status[pair[0]] = pair[1];
            }
        entries.AddRange(ReadCalls(dir));
        if (gameLog != null)
        {
            // Import only known networking stack frames, never arguments, raw message bodies or file locations.
            var frame = new Regex(@"^\s*(?:at\s+)?((?:Photon|ExitGames|Steamworks|Epic\.OnlineServices|UnityEngine\.Networking|Unity\.Netcode|Mirror|FishNet)\.[\w.<>+]{1,160}(?::[\w<>]+)?)\s*\(");
            int lineNumber = 0;
            foreach (var line in Tail(gameLog, 2_000_000)) {
                ++lineNumber;
                var m = frame.Match(line);
                if (m.Success && m.Groups[1].Length <= 180)
                    entries.Add($"GameLog {lineNumber:D6} > {m.Groups[1].Value.Replace(':', '.')}");
            }
        }
        if (entries.Count == 0) throw new InvalidDataException(I18n.Get("NoTrace"));
        var manifest = new {
            game.SteamAppId, game.BitnessLabel, game.EngineName, game.InstalledVersion, game.LoaderName,
            Manager = ModVersioning.Current, Profile = Compatibility.Current.Match(game)?.Transport,
            Revision = Compatibility.Current.Revision, Status = status, TimeUtc = DateTime.UtcNow
        };
        using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        using (var json = zip.CreateEntry("session.json").Open())
            JsonSerializer.Serialize(json, manifest, new JsonSerializerOptions { WriteIndented = true });
        entries.Sort(StringComparer.Ordinal);
        using (var text = new StreamWriter(zip.CreateEntry("calls.log").Open(), new UTF8Encoding(false)))
            foreach (string line in entries) text.WriteLine(line);
        using var report = new StreamWriter(zip.CreateEntry("analysis.txt").Open(), new UTF8Encoding(false));
        report.Write(new DiagnosticAnalysis(entries).Report());
    }

    public static IEnumerable<string> ReadCalls(string dir, long nativeStart = 0, long managedStart = 0)
    {
        foreach (string file in new[] { "slb.log", "slb_calls.log" })
        {
            string path = Path.Combine(dir, file);
            if (!File.Exists(path)) continue;
            foreach (var line in Tail(path, 2_000_000, file == "slb.log" ? nativeStart : managedStart))
            {
                int marker = line.IndexOf("SLB-DIAG ", StringComparison.Ordinal);
                if (marker < 0 || line.Length > 2048) continue;
                string chain = line[(marker + 9)..];
                if (!Regex.IsMatch(chain, @"^(BridgeRuntime\.StatusLoop > SocketDetector\.Poll > Steam=[01] EOS=[01] TCPListeners=\d+ TCPConnections=\d+ UDPBindings=\d+|(?:Unity|PUN|PEAK)(?: > [\w.<>+]{1,180}){1,25})$")) continue;
                string timestamp = Regex.Match(line, @"^\[?(\d{4}-\d\d-\d\d[ T]\d\d:\d\d:\d\d[.,]\d{3})").Groups[1].Value;
                yield return (timestamp + " " + chain).TrimStart();
            }
        }
    }

    private static IEnumerable<string> Tail(string path, int length, long start = 0)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (start > input.Length) start = 0;
        input.Position = Math.Max(start, input.Length - length);
        using var reader = new StreamReader(input);
        if (input.Position > start) reader.ReadLine();
        while (reader.ReadLine() is string line) yield return line;
    }
}
