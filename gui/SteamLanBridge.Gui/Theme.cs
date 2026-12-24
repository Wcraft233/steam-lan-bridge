using System.Drawing;

namespace SteamLanBridge.Gui;

internal static class Theme
{
    public static readonly Color Window = Color.FromArgb(245, 246, 248);
    public static readonly Color Surface = Color.White;
    public static readonly Color Text = Color.FromArgb(31, 35, 40);
    public static readonly Color Muted = Color.FromArgb(96, 105, 116);
    public static readonly Color Border = Color.FromArgb(216, 220, 226);
    public static readonly Color Hover = Color.FromArgb(236, 239, 243);
    public static readonly Color Accent = Color.FromArgb(36, 92, 158);
    public static readonly Color AccentHover = Color.FromArgb(28, 75, 132);
    public static readonly Color AccentPressed = Color.FromArgb(22, 62, 112);
    public static readonly Color AccentText = Color.White;
    public static readonly Color Danger = Color.FromArgb(176, 42, 32);

    public static Font Ui(float size, FontStyle style = FontStyle.Regular) =>
        new("Segoe UI", size * 0.75F, style, GraphicsUnit.Point);
}

