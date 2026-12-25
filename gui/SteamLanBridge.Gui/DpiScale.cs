namespace SteamLanBridge.Gui;

public static class DpiScale
{
    private const double InterfaceScale = 0.75;

    public static int For(Control control, int value) => For(control.DeviceDpi, value);

    public static int For(int dpi, int value) =>
        Math.Max(1, (int)Math.Round(value * (dpi > 0 ? dpi : 96) / 96.0 * InterfaceScale, MidpointRounding.AwayFromZero));

    // Logical pixels for window geometry. For() retains the compact icon sizes.
    public static int Dip(int dpi, int value) =>
        (int)Math.Round(value * (dpi > 0 ? dpi : 96) / 96.0, MidpointRounding.AwayFromZero);

    public static Size Fit(int dpi, Size logical, Size available) => new(
        Math.Min(Dip(dpi, logical.Width), available.Width),
        Math.Min(Dip(dpi, logical.Height), available.Height));

    internal static void CenterDialog(Form dialog)
    {
        Rectangle work = Screen.FromControl(dialog.Owner ?? dialog).WorkingArea;
        Rectangle anchor = dialog.Owner?.Bounds ?? work;
        int x = anchor.Left + (anchor.Width - dialog.Width) / 2;
        int y = anchor.Top + (anchor.Height - dialog.Height) / 2;
        dialog.Location = new Point(
            Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - dialog.Width)),
            Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - dialog.Height)));
    }
}
