using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace SteamLanBridge.Gui;

public static class GameIconService
{
    public const int IconWidth = 20;
    public const int IconHeight = 20;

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

    public static Image? CreateIconImage(string? steamRoot, string? appId, string executablePath, int size = IconWidth)
    {
        using Image? source = LoadSteamIcon(steamRoot, appId) ?? LoadExecutableIcon(executablePath);
        return source is null ? null : ComposeIcon(source, size);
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

    private static Image ComposeIcon(Image source, int size)
    {
        using Bitmap cleaned = RemoveBlackBackground(source);
        Bitmap result = new(size, size, PixelFormat.Format32bppArgb);
        using Graphics graphics = Graphics.FromImage(result);
        graphics.Clear(Color.Transparent);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.CompositingQuality = CompositingQuality.HighQuality;

        float scale = Math.Min((float)size / cleaned.Width, (float)size / cleaned.Height);
        float width = cleaned.Width * scale;
        float height = cleaned.Height * scale;
        RectangleF target = new((size - width) / 2f, (size - height) / 2f, width, height);
        graphics.DrawImage(cleaned, target);
        return result;
    }

    private static Bitmap RemoveBlackBackground(Image source)
    {
        Bitmap result = new(source.Width, source.Height, PixelFormat.Format32bppArgb);
        using (Graphics graphics = Graphics.FromImage(result))
        {
            graphics.DrawImage(source, new Rectangle(0, 0, result.Width, result.Height));
        }

        bool[,] removed = new bool[result.Width, result.Height];
        Queue<Point> pending = new();
        void TryAdd(int x, int y)
        {
            if (removed[x, y] || !IsBlackBackground(result.GetPixel(x, y))) return;
            removed[x, y] = true;
            pending.Enqueue(new Point(x, y));
        }

        for (int x = 0; x < result.Width; ++x)
        {
            TryAdd(x, 0);
            TryAdd(x, result.Height - 1);
        }
        for (int y = 1; y < result.Height - 1; ++y)
        {
            TryAdd(0, y);
            TryAdd(result.Width - 1, y);
        }
        while (pending.Count > 0)
        {
            Point point = pending.Dequeue();
            result.SetPixel(point.X, point.Y, Color.Transparent);
            if (point.X > 0) TryAdd(point.X - 1, point.Y);
            if (point.X + 1 < result.Width) TryAdd(point.X + 1, point.Y);
            if (point.Y > 0) TryAdd(point.X, point.Y - 1);
            if (point.Y + 1 < result.Height) TryAdd(point.X, point.Y + 1);
        }
        return result;
    }

    private static bool IsBlackBackground(Color color) =>
        color.A > 0 && color.R < 56 && color.G < 56 && color.B < 56;
}
