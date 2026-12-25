using System.Drawing;

namespace SteamLanBridge.Gui;

internal static class Theme
{
    public static readonly Color Window = Color.FromArgb(244, 247, 251);
    public static readonly Color Surface = Color.White;
    public static readonly Color SurfaceMuted = Color.FromArgb(248, 250, 253);
    public static readonly Color RowAlternate = Color.FromArgb(247, 250, 253);
    public static readonly Color Text = Color.FromArgb(23, 32, 51);
    public static readonly Color Muted = Color.FromArgb(82, 98, 120);
    public static readonly Color Border = Color.FromArgb(214, 224, 236);
    public static readonly Color Hover = Color.FromArgb(231, 240, 250);
    public static readonly Color Pressed = Color.FromArgb(215, 229, 244);
    public static readonly Color Accent = Color.FromArgb(39, 103, 177);
    public static readonly Color AccentHover = Color.FromArgb(31, 87, 152);
    public static readonly Color AccentPressed = Color.FromArgb(24, 71, 125);
    public static readonly Color AccentText = Color.White;
    public static readonly Color Selection = Color.FromArgb(217, 233, 250);
    public static readonly Color SelectionText = Color.FromArgb(18, 59, 101);
    public static readonly Color Badge = Color.FromArgb(232, 241, 251);
    public static readonly Color Danger = Color.FromArgb(180, 35, 24);
    public static readonly Color DangerSurface = Color.FromArgb(153, 27, 27);
    public static readonly Color DangerSurfaceHover = Color.FromArgb(127, 22, 22);
    public static readonly Color DangerSurfacePressed = Color.FromArgb(102, 18, 18);

    public static Font Ui(float size, FontStyle style = FontStyle.Regular) =>
        new("Microsoft YaHei UI", size, style, GraphicsUnit.Point);

    public static int ButtonHeight(Control button, int minimum = 34) =>
        Math.Max(DpiScale.Dip(button.DeviceDpi, minimum), button.Font.Height + DpiScale.Dip(button.DeviceDpi, 12));
}
