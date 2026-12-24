using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace SteamLanBridge.Gui;

public static class GameIconService
{
    public const int IconWidth = 32;
    public const int IconHeight = 32;

    public static string? FindSteamIcon(string? steamRoot, string? appId)
    {
        if (string.IsNullOrWhiteSpace(steamRoot) || string.IsNullOrWhiteSpace(appId)) return null;
        string appCache = Path.Combine(steamRoot, "appcache", "librarycache", appId);
        if (!Directory.Exists(appCache)) return null;
        try
        {
            return Directory.EnumerateFiles(appCache, "*.*", SearchOption.TopDirectoryOnly)
                .Where(path => IsIconFile(path, appId))
                .Select(path => new FileInfo(path))
                .OrderByDescending(info => info.LastWriteTimeUtc)
                .ThenByDescending(info => info.Length)
                .Select(info => info.FullName)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public static Image? CreateIconImage(string? steamRoot, string? appId, string executablePath)
    {
        using Image? source = LoadSteamIcon(steamRoot, appId) ?? LoadExecutableIcon(executablePath);
        return source is null ? null : ComposeIcon(source);
    }

    private static bool IsIconFile(string path, string appId)
    {
        string extension = Path.GetExtension(path);
        if (!extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string name = Path.GetFileNameWithoutExtension(path);
        if (name.Equals("icon", StringComparison.OrdinalIgnoreCase) ||
            name.Equals(appId + "_icon", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return name.Length == 40 && name.All(Uri.IsHexDigit);
    }

    private static Image? LoadSteamIcon(string? steamRoot, string? appId)
    {
        string? path = FindSteamIcon(steamRoot, appId);
        if (path is null) return null;
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using Image image = Image.FromStream(stream, useEmbeddedColorManagement: true, validateImageData: true);
            return new Bitmap(image);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException)
        {
            return null;
        }
    }

    private static Image? LoadExecutableIcon(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath)) return null;
        try
        {
            using Icon? icon = Icon.ExtractAssociatedIcon(executablePath);
            return icon?.ToBitmap();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static Image ComposeIcon(Image source)
    {
        Bitmap result = new(IconWidth, IconHeight, PixelFormat.Format32bppArgb);
        using Graphics graphics = Graphics.FromImage(result);
        graphics.Clear(Color.Transparent);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.CompositingQuality = CompositingQuality.HighQuality;

        float scale = Math.Min((float)IconWidth / source.Width, (float)IconHeight / source.Height);
        float width = source.Width * scale;
        float height = source.Height * scale;
        RectangleF target = new((IconWidth - width) / 2f, (IconHeight - height) / 2f, width, height);
        graphics.DrawImage(source, target);
        return result;
    }
}
