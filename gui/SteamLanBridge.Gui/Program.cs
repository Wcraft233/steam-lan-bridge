namespace SteamLanBridge.Gui;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Diagnostics.Trace("program start");
        ApplicationConfiguration.Initialize();
        Diagnostics.Trace("application initialized");
        Application.SetDefaultFont(Theme.Ui(9.25F));
        Diagnostics.Trace("default font set");
        Application.ThreadException += (_, eventArgs) => Diagnostics.Trace("UI thread exception: " + eventArgs.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) => Diagnostics.Trace("unhandled exception: " + eventArgs.ExceptionObject);
        MainForm form = new();
        Diagnostics.Trace("main form constructed");
        if (args.Contains("--smoke-ui", StringComparer.Ordinal))
        {
            System.Windows.Forms.Timer timer = new() { Interval = 700 };
            timer.Tick += (_, _) =>
            {
                Diagnostics.Trace("smoke timer tick");
                timer.Stop();
                form.Close();
            };
            form.Shown += (_, _) =>
            {
                Diagnostics.Trace("main form shown");
                timer.Start();
            };
        }
        Application.Run(form);
        Diagnostics.Trace("application run returned");
    }
}
