using System.Diagnostics;

namespace SteamLanBridge.Gui;

public sealed partial class MainForm
{
    private int _programRequest;
    private int _profilesRequest;

    private async Task StartupChecks()
    {
        // Start both requests now, but wait for the program prompt before showing the catalog.
        Task program = _preferences.CheckProgram ? CheckProgram(true) : Task.CompletedTask;
        Task profiles = _preferences.CheckProfiles ? CheckProfiles(true, program) : Task.CompletedTask;
        await Task.WhenAll(program, profiles);
    }

    private async Task CheckProgram(bool startup, UpdateProxy? proxy = null)
    {
        if (IsDisposed || Disposing) return;
        int request = ++_programRequest;
        var page = _settingsPage;
        bool Current() => request == _programRequest && !IsDisposed && !Disposing &&
            (startup ? _preferences.CheckProgram : page == _settingsPage);
        try {
            using var updates = new Updates(proxy: proxy);
            var release = await updates.Check(_closing.Token);
            if (!Current()) return;
            if (release.Version <= Version.Parse(ModVersioning.Current)) {
                if (!startup) UiDialogs.ShowError(this, T("CheckUpdates"),
                    I18n.Format("CurrentVersion", ModVersioning.Current), TaskDialogIcon.Information);
                return;
            }
            if (startup && !await CanShowStartupPrompt(Current)) return;
            ShowUpdate(updates, release);
        }
        catch (Exception ex) {
            if (!startup && Current()) ShowError(T("UpdateFailed"), ex.Message);
            else Diagnostics.Trace("Check program update: " + ex.Message);
        }
    }

    private async Task<bool> CanShowStartupPrompt(Func<bool> current)
    {
        if (!current()) return false;
        var token = _closing.Token;
        while (current() && (!Enabled || _settingsPage != null))
            await Task.Delay(300, token);
        return current() && !token.IsCancellationRequested;
    }

    private void ShowUpdate(Updates updates, GuiRelease release)
    {
        using var dialog = new OptionsDialog(T("CheckUpdates"), 490, 276);
        static string SizeText(long bytes) => $"{bytes / 1048576d:0.00} MiB";
        dialog.Caption($"SteamLanBridge   v{ModVersioning.Current}  →  {release.Tag}", true);
        dialog.Caption(I18n.Format("PackageSize", SizeText(release.Size)));
        var bar = dialog.Field(new ProgressBar { Minimum = 0, Maximum = 1000, Height = DpiScale.Dip(DeviceDpi, 15) });
        var metrics = dialog.Caption($"0%     0 / {SizeText(release.Size)}     0 KiB/s");
        var status = dialog.Caption(T("InstallNotice"));
        var start = dialog.Action(T("DownloadInstall"));
        start.BackColor = Theme.Accent;
        start.ForeColor = Theme.AccentText;
        var cancel = dialog.Action(T("Cancel"));
        dialog.CancelButton = cancel;
        dialog.AcceptButton = start;
        CancellationTokenSource? transfer = null;
        cancel.Click += (_, _) => dialog.Close();
        dialog.FormClosing += (_, args) => {
            if (transfer == null) return;
            args.Cancel = true;
            cancel.Enabled = false;
            transfer.Cancel();
            status.Text = T("Cancelling");
        };
        start.Click += async (_, _) => {
            if (transfer != null) return;
            start.Enabled = false;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
            transfer = cts;
            var progress = new Progress<TransferProgress>(p => {
                if (dialog.IsDisposed || transfer != cts) return;
                bar.Value = (int)(p.Bytes * 1000 / p.Total);
                string speed = p.BytesPerSecond >= 1048576
                    ? $"{p.BytesPerSecond / 1048576:0.00} MiB/s" : $"{p.BytesPerSecond / 1024:0} KiB/s";
                metrics.Text = $"{bar.Value / 10d:0.0}%     {SizeText(p.Bytes)} / {SizeText(p.Total)}" +
                    (p.Stage == UpdateStage.Download ? "     " + speed : "");
                status.Text = T(p.Stage switch {
                    UpdateStage.Verify => "Verifying", UpdateStage.Install => "Installing",
                    UpdateStage.Complete => "StartingNew", _ => "Downloading"
                });
            });
            bool close = false, cancelled = false;
            try {
                bar.Value = 0;
                metrics.Text = $"0%     0 / {SizeText(release.Size)}     0 KiB/s";
                status.Text = T("Downloading");
                string? executable = Environment.ProcessPath;
                if (executable == null || !string.Equals(Path.GetDirectoryName(executable),
                    Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase))
                    throw new IOException(T("InvalidUpdate"));
                await updates.Install(release, executable, info => {
                    using var process = Process.Start(info) ?? throw new IOException(T("UpdateLaunchFailed"));
                }, cts.Token, progress);
                close = true;
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { cancelled = true; }
            catch (Exception ex) {
                status.Text = T("UpdateFailed");
                UiDialogs.ShowError(dialog, status.Text, ex.Message);
                start.Text = T("Retry");
                start.Enabled = ex is not AggregateException;
                cancel.Enabled = true;
            }
            finally {
                transfer = null;
                if (close || cancelled)
                    dialog.DialogResult = close ? DialogResult.OK : DialogResult.Cancel;
            }
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) Close();
    }

    private static async Task<byte[]> FetchProfiles(CancellationToken token)
    {
        using var updates = new Updates(proxy: new UpdateProxy());
        return await updates.Manifest(token);
    }

    private async Task CheckProfiles(bool startup, Task? program = null, Action<string>? report = null)
    {
        if (IsDisposed || Disposing) return;
        int request = ++_profilesRequest;
        bool Current() => request == _profilesRequest && !IsDisposed && !Disposing &&
            (!startup || _preferences.CheckProfiles);
        try {
            var bytes = await FetchProfiles(_closing.Token);
            if (!Current()) return;
            var next = Compatibility.Parse(bytes);
            if (next.Revision <= Compatibility.Current.Revision) {
                report?.Invoke(T("ProfilesCurrent"));
                return;
            }
            if (program != null) await program;
            if (startup && !await CanShowStartupPrompt(Current)) return;
            if (next.Revision <= Compatibility.Current.Revision) return;
            if (startup && !Confirm(this, T("Profiles"), I18n.Format("ProfileFound", next.Revision), T("RefreshProfiles"))) return;
            bool changed = Compatibility.Apply(bytes);
            if (changed) UpdateDetails();
            report?.Invoke(T(changed ? "ProfilesUpdated" : "ProfilesCurrent"));
        }
        catch (Exception ex) {
            if (!IsDisposed) report?.Invoke(T("UpdateFailed") + " " + ex.Message);
            Diagnostics.Trace("Check profile update: " + ex.Message);
        }
    }
}
