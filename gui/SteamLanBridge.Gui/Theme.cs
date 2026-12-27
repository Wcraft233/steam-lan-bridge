using System.Drawing;

namespace SteamLanBridge.Gui;

internal static class Theme
{
    private sealed record Palette(Color Window, Color Surface, Color SurfaceMuted, Color RowAlternate,
        Color Text, Color Muted, Color Border, Color Hover, Color Pressed, Color Accent, Color AccentHover,
        Color AccentPressed, Color Selection, Color SelectionText, Color Badge, Color Link, Color Success, Color Danger);
    private static Color Rgb(int value) => Color.FromArgb(0xff, Color.FromArgb(value));
    private static readonly Palette Blue = new(
        Rgb(0xf4f7fb), Rgb(0xffffff), Rgb(0xf8fafd), Rgb(0xf7f9fc), Rgb(0x172033), Rgb(0x526078),
        Rgb(0xd6e0ec), Rgb(0xe7f0fa), Rgb(0xd7e5f4), Rgb(0x2767b1), Rgb(0x1f5798), Rgb(0x18477d),
        Rgb(0xd9e9fa), Rgb(0x123b65), Rgb(0xe8f1fb), Rgb(0x205c9f), Rgb(0x157d4c), Rgb(0xb42318));
    private static readonly Palette Teal = new(
        Rgb(0xf0f7f6), Rgb(0xffffff), Rgb(0xf5fbfa), Rgb(0xf5f9f8), Rgb(0x142e30), Rgb(0x496467),
        Rgb(0xc9dedd), Rgb(0xe1f4f0), Rgb(0xcde7e0), Rgb(0x08786c), Rgb(0x086157), Rgb(0x074c45),
        Rgb(0xd1efe8), Rgb(0x10443f), Rgb(0xe5f5f2), Rgb(0x096b61), Rgb(0x157d4c), Rgb(0xb42318));
    private static readonly Palette Dark = new(
        Rgb(0x141922), Rgb(0x202733), Rgb(0x252e3b), Rgb(0x242b37), Rgb(0xe8eff8), Rgb(0xacbbcf),
        Rgb(0x404e61), Rgb(0x2d4159), Rgb(0x354e6a), Rgb(0x316fb6), Rgb(0x3876bc), Rgb(0x245b98),
        Rgb(0x304d70), Rgb(0xf3f8ff), Rgb(0x2b3f56), Rgb(0x93c6ff), Rgb(0x68db9e), Rgb(0xff9589));

    private static Palette _current = Blue;
    public static Color Window => _current.Window;
    public static Color Surface => _current.Surface;
    public static Color SurfaceMuted => _current.SurfaceMuted;
    public static Color RowAlternate => _current.RowAlternate;
    public static Color Text => _current.Text;
    public static Color Muted => _current.Muted;
    public static Color Border => _current.Border;
    public static Color Hover => _current.Hover;
    public static Color Pressed => _current.Pressed;
    public static Color Advanced => Color.FromArgb(102, 63, 196);
    public static Color Accent => _current.Accent;
    public static Color AccentHover => _current.AccentHover;
    public static Color AccentPressed => _current.AccentPressed;
    public static Color AccentText => Color.White;
    public static Color Selection => _current.Selection;
    public static Color SelectionText => _current.SelectionText;
    public static Color Badge => _current.Badge;
    public static Color Link => _current.Link;
    public static Color Success => _current.Success;
    public static Color Danger => _current.Danger;
    public static readonly Color DangerSurface = Color.FromArgb(153, 27, 27);
    public static readonly Color DangerSurfaceHover = Color.FromArgb(127, 22, 22);
    public static readonly Color DangerSurfacePressed = Color.FromArgb(102, 18, 18);

    public static void Apply(string name, params Control[] roots)
    {
        var old = _current;
        _current = name switch { "dark" => Dark, "teal" => Teal, _ => Blue };
        if (old == _current) return;
        var colors = new Dictionary<Color, Color> {
            [old.Window] = Window, [old.Surface] = Surface, [old.SurfaceMuted] = SurfaceMuted,
            [old.Text] = Text, [old.Muted] = Muted, [old.Border] = Border, [old.Badge] = Badge,
            [old.Accent] = Accent, [old.Link] = Link, [old.Danger] = Danger, [old.Success] = Success,
            [old.Hover] = Hover, [old.Pressed] = Pressed, [old.AccentHover] = AccentHover,
            [old.AccentPressed] = AccentPressed
        };
        void Recolor(Control control)
        {
            if (colors.TryGetValue(control.BackColor, out var background)) control.BackColor = background;
            if (colors.TryGetValue(control.ForeColor, out var foreground)) control.ForeColor = foreground;
            if (control is Button button) {
                var flat = button.FlatAppearance;
                if (colors.TryGetValue(flat.BorderColor, out var border)) flat.BorderColor = border;
                if (colors.TryGetValue(flat.MouseOverBackColor, out var hover)) flat.MouseOverBackColor = hover;
                if (colors.TryGetValue(flat.MouseDownBackColor, out var pressed)) flat.MouseDownBackColor = pressed;
            }
            foreach (Control child in control.Controls) Recolor(child);
            control.Invalidate();
        }
        foreach (var root in roots) Recolor(root);
    }

    public static Font Ui(float size, FontStyle style = FontStyle.Regular) =>
        new("Microsoft YaHei UI", size, style, GraphicsUnit.Point);

    public static int ButtonHeight(Control button, int minimum = 34) =>
        Math.Max(DpiScale.Dip(button.DeviceDpi, minimum), button.Font.Height + DpiScale.Dip(button.DeviceDpi, 12));
}
