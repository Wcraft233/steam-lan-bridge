namespace SteamLanBridge.Gui;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(Theme.Ui(9.25F));
        MainForm form = new();
        if (args.Contains("--smoke-ui", StringComparer.Ordinal))
        {
            System.Windows.Forms.Timer timer = new() { Interval = 700 };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                form.Close();
            };
            form.Shown += (_, _) => timer.Start();
        }
        Application.Run(form);
    }
}
