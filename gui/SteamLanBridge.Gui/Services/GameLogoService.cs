using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace SteamLanBridge.Gui;

/// <summary>
/// Loads a game's logo from the local Steam library cache. If Steam has not
/// cached a logo yet, falls back to the executable's associated icon.
/// </summary>
public static class GameLogoService
{
    public const int LogoWidth = 52;
    public const int LogoHeight = 30;

    private static readonly Color TileColor = Color.FromArgb(29, 35, 44);

    public static string? FindSteamLogo(string? steamRoot, string? appId)
    {
        if (string.IsNullOrWhiteSpace(steamRoot) || string.IsNullOrWhiteSpace(appId)) return null;
        string appCache = Path.Combine(steamRoot, "appcache", "librarycache", appId);
        if (!Directory.Exists(appCache)) return null;
        try
        {
            return Directory.EnumerateFiles(appCache, "logo.png", SearchOption.AllDirectories)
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

    public static Image? CreateLogoImage(string? steamRoot, string? appId, string executablePath)
    {
        using Image? source = LoadSteamLogo(steamRoot, appId) ?? LoadExecutableIcon(executablePath);
        return source is null ? null : ComposeLogo(source);
    }

    private static Image? LoadSteamLogo(string? steamRoot, string? appId)
    {
        string? path = FindSteamLogo(steamRoot, appId);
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

    private static Image ComposeLogo(Image source)
    {
        Bitmap result = new(LogoWidth, LogoHeight, PixelFormat.Format32bppArgb);
        using Graphics graphics = Graphics.FromImage(result);
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.CompositingQuality = CompositingQuality.HighQuality;

        RectangleF bounds = new(0, 0, LogoWidth, LogoHeight);
        using GraphicsPath tile = RoundedRectangle(bounds, 4);
        using SolidBrush tileBrush = new(TileColor);
        graphics.FillPath(tileBrush, tile);

        const float padding = 3f;
        float scale = Math.Min((LogoWidth - padding * 2) / source.Width, (LogoHeight - padding * 2) / source.Height);
        float width = source.Width * scale;
        float height = source.Height * scale;
        RectangleF target = new((LogoWidth - width) / 2f, (LogoHeight - height) / 2f, width, height);
        graphics.DrawImage(source, target);
        return result;
    }

    private static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        float diameter = radius * 2;
        GraphicsPath path = new();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
