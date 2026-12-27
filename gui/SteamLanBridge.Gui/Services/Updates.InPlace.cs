using System.Diagnostics;

namespace SteamLanBridge.Gui;

public sealed partial class Updates
{
    private const string ManagerExe = "SteamLanBridge.Gui.exe";
    private const string CleanupArgument = "--cleanup-update";

    private static string PreviousExe(string root, string id) => Path.Combine(root, $".slb-previous-{id}.exe");

    // Windows lets us rename a running image on the same volume. Only the old
    // image needs deferred deletion. Never accept a cleanup path on the command line.
    public static async Task CleanupPrevious(string[] args)
    {
        if (args is not [CleanupArgument, var id] || !Guid.TryParseExact(id, "N", out _)) return;
        string previous = PreviousExe(AppContext.BaseDirectory, id);
        for (int attempt = 0; attempt < 60; ++attempt) {
            try { File.Delete(previous); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                await Task.Delay(500).ConfigureAwait(false);
            }
        }
        Diagnostics.Trace("Previous manager still in use: " + previous);
    }

    private static void ApplyUpdate(string unpack, string executable, string id,
        Action<ProcessStartInfo> restart, CancellationToken ct, out bool keepBackup)
    {
        keepBackup = false;
        string root = Path.GetDirectoryName(executable)!;
        string backup = Path.Combine(Path.GetDirectoryName(unpack)!, "backup");
        string previous = PreviousExe(root, id);
        var changes = new Stack<(string Target, string? Original)>();
        var created = new Stack<string>();

        void Replace(string source, string target, string saved)
        {
            ct.ThrowIfCancellationRequested();
            bool exists = File.Exists(target);
            if (exists) {
                if (File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint)) throw Invalid();
                Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
                File.Move(target, saved);
                changes.Push((target, saved));
            }
            File.Move(source, target);
            if (!exists) changes.Push((target, null));
        }

        try {
            foreach (string source in Directory.EnumerateFiles(unpack, "*", SearchOption.AllDirectories)) {
                string relative = Path.GetRelativePath(unpack, source);
                if (relative.Equals(ManagerExe, StringComparison.OrdinalIgnoreCase)) continue;
                string[] parts = relative.Split(Path.DirectorySeparatorChar);
                if (parts.Length == 1 ? relative is not ("LICENSE" or "README.md")
                    : parts[0] is not ("Assets" or "payload" or "locales" or "docs" or "examples")) throw Invalid();
                string parent = root;
                foreach (string part in parts[..^1]) {
                    parent = Path.Combine(parent, part);
                    if (!Directory.Exists(parent)) {
                        Directory.CreateDirectory(parent);
                        created.Push(parent);
                    }
                    if (File.GetAttributes(parent).HasFlag(FileAttributes.ReparsePoint)) throw Invalid();
                }
                Replace(source, Path.Combine(root, relative), Path.Combine(backup, relative));
            }
            // Switch the entry point last, keeping even a user-renamed executable at its original path.
            Replace(Path.Combine(unpack, ManagerExe), executable, previous);
            ct.ThrowIfCancellationRequested();
            restart(new ProcessStartInfo(executable) {
                WorkingDirectory = root, UseShellExecute = false, ArgumentList = { CleanupArgument, id }
            });
        }
        catch (Exception failure) {
            List<Exception> errors = [];
            foreach (var (target, original) in changes) {
                try {
                    if (original == null) File.Delete(target);
                    else File.Move(original, target, overwrite: true);
                }
                catch (Exception ex) { errors.Add(ex); }
            }
            foreach (string directory in created) {
                try { Directory.Delete(directory); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    Diagnostics.Trace("Update directory cleanup: " + ex.Message);
                }
            }
            if (errors.Count == 0) throw;
            keepBackup = true;
            throw new AggregateException(I18n.Format("UpdateRollbackFailed", backup, previous), [failure, .. errors]);
        }
    }
}
