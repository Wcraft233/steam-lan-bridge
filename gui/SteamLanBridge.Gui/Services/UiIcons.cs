using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace SteamLanBridge.Gui;

public static class UiIcons
{
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        "play_advanced", "advanced_info", "refresh", "add", "search", "arrow_upward", "arrow_downward", "check_circle",
        "add_circle_outline", "error_outline", "block", "memory", "videogame_asset",
        "download", "play_arrow", "folder_open", "delete_outline", "upload", "close", "info_outline",
        "unity", "unreal", "godot", "chrome", "java",
        "steam", "epic", "uplay", "import", "download_white", "play_arrow_white",
        "easyanticheat", "battleye", "vanguard", "anticheat",
    };

    public static Image Load(string name, int size)
    {
        Image? image = TryLoad(name, size);
        if (image is not null) return image;
        Bitmap fallback = new(size, size, PixelFormat.Format32bppArgb);
        using Graphics graphics = Graphics.FromImage(fallback);
        graphics.Clear(Color.Transparent);
        using Icon icon = new(SystemIcons.Application, new Size(size, size));
        graphics.DrawIcon(icon, new Rectangle(0, 0, size, size));
        return fallback;
    }

    public static Image? TryLoad(string name, int size)
    {
        if (!Names.Contains(name)) return null;
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", name + ".png");
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using Image source = Image.FromStream(stream, useEmbeddedColorManagement: true, validateImageData: true);
            return Resize(source, size);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException)
        {
            // GDI+ can report invalid image data as OutOfMemoryException.
            Diagnostics.Trace($"Cannot load icon {name}: {ex.Message}");
            return null;
        }
    }

    private static Bitmap Resize(Image source, int size)
    {
        Bitmap result = new(size, size, PixelFormat.Format32bppArgb);
        using Graphics graphics = Graphics.FromImage(result);
        graphics.Clear(Color.Transparent);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.CompositingQuality = CompositingQuality.HighQuality;
        graphics.DrawImage(source, new Rectangle(0, 0, size, size));
        return result;
    }
}
