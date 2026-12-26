namespace SteamLanBridge.Gui;

// Explicit button captions keep the app language independent of Windows.
internal static class UiDialogs
{
    public static bool ConfirmUninstall(Form owner, string name)
    {
        var uninstall = new TaskDialogButton(I18n.Get("Uninstall"));
        var cancel = new TaskDialogButton(I18n.Get("Cancel"));
        var page = new TaskDialogPage
        {
            Caption = I18n.Get("UninstallMod"),
            Text = I18n.Format("UninstallPrompt", name),
            Icon = TaskDialogIcon.Warning,
            Buttons = { uninstall, cancel },
            DefaultButton = cancel,
            AllowCancel = true,
        };
        return TaskDialog.ShowDialog(owner, page) == uninstall;
    }

    public static void ShowError(Form owner, string title, string message, TaskDialogIcon? icon = null)
    {
        TaskDialog.ShowDialog(owner, new TaskDialogPage
        {
            Caption = title,
            Text = message,
            Icon = icon ?? TaskDialogIcon.Error,
            Buttons = { new TaskDialogButton(I18n.Get("Ok")) },
            AllowCancel = true,
        });
    }
}
