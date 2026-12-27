using System.Drawing.Imaging;

namespace SteamLanBridge.Gui;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.FirstOrDefault() == "--watch-diagnostic") {
            DiagnosticSession.RunWatcher(args);
            return;
        }
        _ = Updates.CleanupPrevious(args);
        Diagnostics.Trace("program start");
        ApplicationConfiguration.Initialize();
        I18n.Load(AppPaths.LanguageFile);
        var preferences = ManagerPreferences.Load();
        Theme.Apply(preferences.Palette);
        Diagnostics.Trace("application initialized");
        Application.SetDefaultFont(Theme.Ui(9.25F));
        Diagnostics.Trace("default font set");
        Application.ThreadException += (_, eventArgs) => Diagnostics.Trace("UI thread exception: " + eventArgs.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) => Diagnostics.Trace("unhandled exception: " + eventArgs.ExceptionObject);
        MainForm form = new(preferences, !args.Contains("--smoke-ui", StringComparer.Ordinal));
        Diagnostics.Trace("main form constructed");
        if (args.Contains("--smoke-ui", StringComparer.Ordinal))
        {
            System.Windows.Forms.Timer timer = new() { Interval = 700 };
            timer.Tick += (_, _) =>
            {
                Diagnostics.Trace("smoke timer tick");
                string? screenshotPath = Environment.GetEnvironmentVariable("SLB_GUI_SCREENSHOT");
                if (!string.IsNullOrWhiteSpace(screenshotPath))
                {
                    try
                    {
                        using Bitmap bitmap = new(form.Width, form.Height);
                        form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
                        bitmap.Save(screenshotPath, ImageFormat.Png);
                        Diagnostics.Trace("smoke screenshot saved");
                    }
                    catch (Exception ex)
                    {
                        Diagnostics.Trace("smoke screenshot failed: " + ex);
                    }
                }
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
