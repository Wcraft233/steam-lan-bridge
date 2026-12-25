namespace SteamLanBridge.Gui;

// Keep each backup on the same drive as the file being uninstalled.
internal sealed class UninstallTransaction : IDisposable
{
    private readonly List<(string Path, string Backup)> _removed = new();
    private bool _committed;

    public void Remove(string path)
    {
        if (!File.Exists(path)) return;
        string backup = path + "." + Guid.NewGuid().ToString("N") + ".bak";
        File.Move(path, backup);
        _removed.Add((path, backup));
    }

    public void Commit() => _committed = true;

    public void Dispose()
    {
        List<Exception> errors = new();
        foreach (var (path, backup) in _removed)
        {
            try
            {
                if (_committed) File.Delete(backup);
                else File.Move(backup, path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!_committed) errors.Add(ex);
            }
        }
        if (errors.Count > 0)
            throw new IOException("恢复原安装时出错，请检查安装目录和游戏目录中的 .bak 备份文件。", new AggregateException(errors));
    }

    public static void DeleteIfEmpty(string directory)
    {
        try
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                Directory.Delete(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover empty directory does not invalidate the completed file operations.
        }
    }
}
