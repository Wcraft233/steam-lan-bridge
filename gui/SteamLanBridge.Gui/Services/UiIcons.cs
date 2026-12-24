using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace SteamLanBridge.Gui;

public static class UiIcons
{
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        "refresh", "add", "search", "arrow_upward", "arrow_downward", "check_circle",
        "add_circle_outline", "error_outline", "block", "memory", "videogame_asset",
        "download", "play_arrow", "folder_open", "delete_outline", "upload", "close", "info_outline",
        "unity", "unreal", "godot", "steam", "epic", "uplay", "import", "download_white", "play_arrow_white",
    };

    public static Image Load(string name, int size)
    {
        if (!Names.Contains(name)) throw new ArgumentException("未知界面图标。", nameof(name));
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", name + ".png");
        if (!File.Exists(path))
        {
            Bitmap fallback = new(size, size, PixelFormat.Format32bppArgb);
            using Graphics placeholderGraphics = Graphics.FromImage(fallback);
            placeholderGraphics.Clear(Color.Transparent);
            using Icon icon = new(SystemIcons.Application, new Size(size, size));
            placeholderGraphics.DrawIcon(icon, new Rectangle(0, 0, size, size));
            return fallback;
        }
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using Image source = Image.FromStream(stream, useEmbeddedColorManagement: true, validateImageData: true);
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
