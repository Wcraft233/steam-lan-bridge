namespace SteamLanBridge.Gui;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(Theme.Ui(9.25F));
        Application.Run(new MainForm());
    }
}

