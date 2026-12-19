namespace SteamLanBridge.Gui;

internal static class Diagnostics
{
    private static readonly object Gate = new();

    public static void Trace(string message)
    {
        string? path = Environment.GetEnvironmentVariable("SLB_GUI_TRACE");
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            lock (Gate)
            {
                File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
