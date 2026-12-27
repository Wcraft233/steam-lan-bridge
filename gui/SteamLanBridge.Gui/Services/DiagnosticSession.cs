using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace SteamLanBridge.Gui;

// The short-lived watcher runs independently of the manager window. Steam's URI handler
// is not the game process, so prefer the bridge status PID and fall back to the exact EXE.
public sealed record DiagnosticSession(string Id, string Exe, long Started, long NativeStart, long ManagedStart)
{
    private string Install => ModInstaller.InstallDirectoryFor(AppPaths.InstallsRoot, Id);
    public string DirectoryPath => Path.Combine(ModInstaller.InstallDirectoryFor(
        Path.Combine(AppPaths.Root, "diagnostics"), Id),
        new DateTime(Started, DateTimeKind.Utc).ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture));

    public static DiagnosticSession Create(GameEntry game, LaunchOptions options)
    {
        long Size(string file) {
            var info = new FileInfo(Path.Combine(game.InstallDir!, file));
            return info.Exists ? info.Length : 0;
        }
        var session = new DiagnosticSession(game.Id, game.ExecutablePath, DateTime.UtcNow.Ticks,
            Size("slb.log"), Size("slb_calls.log"));
        Directory.CreateDirectory(session.DirectoryPath);
        var profile = options.Profile(game);
        var rating = options.Imported?.Suitability ?? Compatibility.Current.Lookup(game)?.Suitability;
        Compatibility.SaveDraft(game, profile, Path.Combine(session.DirectoryPath, "profile.json"), rating);
        return session;
    }

    public void WriteCalls()
    {
        var calls = DiagnosticReport.ReadCalls(Install, NativeStart, ManagedStart).Order(StringComparer.Ordinal).ToArray();
        File.WriteAllLines(Path.Combine(DirectoryPath, "calls.log"), calls);
        var analysis = new DiagnosticAnalysis(calls);
        var files = new Dictionary<string, string>();
        var candidates = analysis.Candidates();
        if (candidates.Count > 0) {
            try {
                var game = new GameEntry { ExecutablePath = Exe, SteamAppId = Id.StartsWith("steam:", StringComparison.Ordinal) ? Id[6..] : null };
                var draft = Compatibility.Import(game, Path.Combine(DirectoryPath, "profile.json"));
                game.Name = draft.Name;
                game.SteamAppId = draft.AppId;
                foreach (var (transport, points) in candidates) {
                    string file = candidates.Count == 1 ? "candidate.json" : $"candidate-{transport}.json";
                    var candidate = draft with {
                        Transport = transport, EntryPoints = points,
                        RoleTriggers = transport == draft.Transport ? draft.RoleTriggers : null,
                        Loader = transport == "PhotonPUN" ? "BepInEx 5" : draft.Loader
                    };
                    Compatibility.SaveDraft(game, candidate, Path.Combine(DirectoryPath, file));
                    files.Add(transport, file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                InvalidDataException or System.Text.Json.JsonException) {
                Diagnostics.Trace("Diagnostic candidate: " + ex.Message);
            }
        }
        File.WriteAllText(Path.Combine(DirectoryPath, "analysis.txt"), analysis.Report(files));
    }

    public void Watch(int directPid)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string arg in new[] { "--watch-diagnostic", Id, Exe, Started.ToString(CultureInfo.InvariantCulture),
            NativeStart.ToString(CultureInfo.InvariantCulture), ManagedStart.ToString(CultureInfo.InvariantCulture),
            directPid.ToString(CultureInfo.InvariantCulture) }) start.ArgumentList.Add(arg);
        try {
            using var watcher = Process.Start(start) ?? throw new InvalidOperationException();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) {
            Diagnostics.Trace("Diagnostic watcher: " + ex.Message);
            _ = Task.Run(() => WaitAndOpen(directPid));
        }
    }

    public static void RunWatcher(string[] args)
    {
        if (args.Length != 7 || !long.TryParse(args[3], out var started) ||
            !long.TryParse(args[4], out var native) || !long.TryParse(args[5], out var managed) ||
            !int.TryParse(args[6], out var pid) || started <= 0 || started > DateTime.UtcNow.Ticks ||
            native < 0 || managed < 0) return;
        var session = new DiagnosticSession(args[1], args[2], started, native, managed);
        if (File.Exists(Path.Combine(session.DirectoryPath, "profile.json"))) {
            I18n.Load(AppPaths.LanguageFile);
            session.WaitAndOpen(pid);
        }
    }

    public bool WaitForGame(int directPid)
    {
        string status = Path.Combine(Install, "slb_status.txt");
        string name = Path.GetFileNameWithoutExtension(Exe);
        var start = new DateTime(Started, DateTimeKind.Utc);
        var pending = Path.Combine(AppPaths.InstallsRoot, "runtime", ModInstaller.RuntimeConfigFileNameFor(Id) + ".slb-launch");
        int claimed = 0;
        while (DateTime.UtcNow < start.AddMinutes(5)) {
            int pid = File.GetLastWriteTimeUtc(status) >= start ? BridgeStatusReader.Read(status).Pid : 0;
            if (pid > 0 || directPid > 0) {
                try {
                    using var target = Process.GetProcessById(pid > 0 ? pid : directPid);
                    if (target.StartTime.ToUniversalTime() >= start) {
                        target.WaitForExit();
                        return true;
                    }
                }
                catch (ArgumentException) { return true; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
            }
            foreach (var process in Process.GetProcessesByName(name)) {
                using (process) {
                    try {
                        if (process.StartTime.ToUniversalTime() >= start &&
                            string.Equals(process.MainModule?.FileName, Exe, StringComparison.OrdinalIgnoreCase)) {
                            process.WaitForExit();
                            return true;
                        }
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
                }
            }
            // A fast exit may predate the first status write. Give launchers time to hand off.
            if (!File.Exists(pending) && ++claimed >= 15) return true;
            Thread.Sleep(400);
        }
        return false;
    }

    private void WaitAndOpen(int directPid)
    {
        try {
            if (!WaitForGame(directPid)) return;
            try { WriteCalls(); }
            finally { Process.Start(new ProcessStartInfo(DirectoryPath) { UseShellExecute = true })?.Dispose(); }
        }
        catch (Exception ex) { Diagnostics.Trace("Diagnostic output: " + ex.Message); }
    }
}
