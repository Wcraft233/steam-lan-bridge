namespace SteamLanBridge.Gui;

public static class DpiScale
{
    private const double InterfaceScale = 0.75;

    public static int For(Control control, int value) => For(control.DeviceDpi, value);

    public static int For(int dpi, int value) =>
        Math.Max(1, (int)Math.Round(value * (dpi > 0 ? dpi : 96) / 96.0 * InterfaceScale, MidpointRounding.AwayFromZero));
}
