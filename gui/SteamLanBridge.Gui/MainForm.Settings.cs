using System.Diagnostics;

namespace SteamLanBridge.Gui;

public sealed partial class MainForm
{
    private static string T(string key) => I18n.Get(key);
    private static bool Confirm(Form owner, string title, string body, string action)
    {
        var ok = new TaskDialogButton(action);
        var cancel = new TaskDialogButton(T("Cancel"));
        return TaskDialog.ShowDialog(owner, new TaskDialogPage {
            Caption = title, Text = body, Icon = TaskDialogIcon.Information,
            Buttons = { ok, cancel }, DefaultButton = cancel, AllowCancel = true
        }) == ok;
    }

    private void GameOptions()
    {
        var game = SelectedGame;
        if (game is null) return;
        var profile = Compatibility.Current.Match(game);
        bool photon = profile?.Transport == "PhotonPUN";
        using var dialog = new OptionsDialog(T("GameOptions"), 560, photon ? 520 : 360);
        dialog.Caption(game.Name + "   ·   " + game.BitnessLabel, true);
        dialog.Caption(profile == null ? T("DefaultProfile") :
            $"{profile.Transport}   ·   {profile.Loader}   ·   {profile.Executable}");
        dialog.Caption(T("AdvancedHint"));
        CheckBox? direct = null;
        TextBox? address = null;
        NumericUpDown? port = null, pairEvent = null;
        if (photon) {
            direct = dialog.Field(new CheckBox { Text = T("PhotonDirect"), Checked = game.PhotonDirect, AutoSize = true });
            dialog.Caption(T("PhotonHint"));
            dialog.Caption(T("HostAddress"));
            address = dialog.Field(new TextBox { PlaceholderText = "192.168.1.50:30001", Text = game.PhotonAddress });
            dialog.Caption(T("PhotonPort"));
            port = dialog.Field(new NumericUpDown { Minimum = 1, Maximum = 65535, Value = Math.Clamp(game.PhotonPort, 1, 65535) });
            void FillEndpoint() {
                if (!ConnectionSettings.SplitEndpoint(address.Text, out string name, out int number)) return;
                address.Text = name;
                address.SelectionStart = name.Length;
                port.Value = number;
            }
            string previous = address.Text;
            address.TextChanged += (_, _) => {
                bool bulk = address.Text.Length > previous.Length + 1 || ModifierKeys.HasFlag(Keys.Control) ||
                    !address.Text.StartsWith(previous, StringComparison.Ordinal);
                previous = address.Text;
                if (bulk) FillEndpoint();
            };
            address.Leave += (_, _) => FillEndpoint();
            dialog.Caption(T("PasteEndpoint"));
            dialog.Caption(T("PhotonPairEvent"));
            pairEvent = dialog.Field(new NumericUpDown { Minimum = 1, Maximum = 199, Value = Math.Clamp(game.PhotonPairEvent, 1, 199) });
            void Enable() {
                address.Enabled = port.Enabled = pairEvent.Enabled = direct.Checked;
            }
            direct.CheckedChanged += (_, _) => Enable();
            Enable();
        }
        var export = dialog.Action(T("ExportReport"));
        export.Enabled = game.IsInstalled;
        export.Click += (_, _) => ExportReport(dialog, game);
        dialog.Save(() => {
            string host = address?.Text.Trim() ?? "";
            if (port != null && ConnectionSettings.SplitEndpoint(host, out var name, out var number)) {
                host = name;
                port.Value = number;
            }
            if (host.Length > 0 && Uri.CheckHostName(host) is not (UriHostNameType.IPv4 or UriHostNameType.Dns))
                throw new InvalidDataException(T("InvalidJoin"));
            if (direct?.Checked == true && (game.IsInstalled ? ModLoaderDetector.Installed(game) : ModLoaderDetector.Detect(game))?.Kind != ModLoaderKind.BepInEx5)
                throw new InvalidOperationException(T("NeedBep"));
            if (direct?.Checked == true && ModVersioning.IsUpgradeAvailable(game))
                throw new InvalidOperationException(I18n.Format("UpgradeTo", ModVersioning.Current));
            var old = (game.PhotonDirect, game.PhotonAddress, game.PhotonPort, game.PhotonPairEvent);
            game.PhotonDirect = direct?.Checked == true;
            game.PhotonAddress = host;
            game.PhotonPort = (int)(port?.Value ?? 30001);
            game.PhotonPairEvent = (int)(pairEvent?.Value ?? 191);
            bool changedConfig = false;
            try {
                if (game.IsInstalled) {
                    ModInstaller.PrepareRuntimeConfig(game);
                    changedConfig = true;
                }
                _store.Save(_state);
                _statusLabel.Text = T("RestartGame");
            } catch {
                (game.PhotonDirect, game.PhotonAddress, game.PhotonPort, game.PhotonPairEvent) = old;
                if (changedConfig) ModInstaller.PrepareRuntimeConfig(game);
                throw;
            }
        });
        dialog.ShowDialog(this);
    }

    private static void ExportReport(Form owner, GameEntry game)
    {
        using var save = new SaveFileDialog { FileName = $"SteamLanBridge-{DateTime.Now:yyyyMMdd-HHmmss}.zip", Filter = "ZIP|*.zip" };
        if (save.ShowDialog(owner) != DialogResult.OK) return;
        string? log = null;
        if (Confirm(owner, T("ExportReport"), T("IncludeLog"), T("ChooseLog"))) {
            using var file = new OpenFileDialog { Filter = "Log|*.log;*.txt" };
            if (file.ShowDialog(owner) == DialogResult.OK) log = file.FileName;
        }
        string temp = save.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            DiagnosticReport.Export(game, temp, log);
            File.Move(temp, save.FileName, true);
            UiDialogs.ShowError(owner, T("ExportReport"), save.FileName, TaskDialogIcon.Information);
        } catch (Exception ex) { UiDialogs.ShowError(owner, T("ExportReport"), ex.Message); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

internal sealed class OptionsDialog : Form
{
    private readonly TableLayoutPanel _body = new() { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 1 };
    private readonly FlowLayoutPanel _footer = new() { AutoSize = true, Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft };
    private readonly CancellationTokenSource _closed = new();
    public CancellationToken Token => _closed.Token;

    public OptionsDialog(string title, int width, int height)
    {
        Text = title;
        Font = Theme.Ui(9.25F);
        ForeColor = Theme.Text;
        BackColor = Theme.Surface;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        Padding = new Padding(16, 12, 16, 12);
        ClientSize = new Size(width, height);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        _body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        scroll.Controls.Add(_body);
        Controls.Add(scroll);
        Controls.Add(_footer);
        Load += (_, _) => {
            var area = Screen.FromControl(Owner ?? this).WorkingArea;
            int frameWidth = Width - ClientSize.Width;
            int frameHeight = Height - ClientSize.Height;
            Width = Math.Min(area.Width, DpiScale.Dip(DeviceDpi, width) + frameWidth);
            PerformLayout();
            _body.PerformLayout();
            int content = _body.Height + _footer.Height + Padding.Vertical + DpiScale.Dip(DeviceDpi, 10);
            Height = Math.Min(area.Height, Math.Max(content, DpiScale.Dip(DeviceDpi, height)) + frameHeight);
            var bounds = Owner?.Bounds ?? area;
            Location = new Point(
                Math.Clamp(bounds.Left + (bounds.Width - Width) / 2, area.Left, area.Right - Width),
                Math.Clamp(bounds.Top + (bounds.Height - Height) / 2, area.Top, area.Bottom - Height));
        };
        FormClosed += (_, _) => { _closed.Cancel(); _closed.Dispose(); };
    }

    public T Field<T>(T control) where T : Control
    {
        if (control is ComboBox or TextBox or ListBox or NumericUpDown) {
            control.BackColor = Theme.SurfaceMuted;
            control.ForeColor = Theme.Text;
        }
        control.Dock = DockStyle.Top;
        control.Margin = new Padding(4, 5, 4, 6);
        _body.Controls.Add(control, 0, _body.RowCount++);
        return control;
    }

    public Label Caption(string text, bool heading = false) => Field(new Label {
        AutoSize = true, Text = text, UseMnemonic = false,
        ForeColor = heading ? Theme.Text : Theme.Muted, Font = heading ? Theme.Ui(11, FontStyle.Bold) : Font
    });

    public Button Action(string label)
    {
        var button = new Button { Text = label, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlatStyle = FlatStyle.Flat, Padding = new Padding(9, 4, 9, 4), Cursor = Cursors.Hand,
            BackColor = Theme.Surface, ForeColor = Theme.Link };
        button.FlatAppearance.BorderColor = Theme.Border;
        _footer.Controls.Add(button);
        return button;
    }

    public void CloseButton()
    {
        var button = Action(I18n.Get("Ok"));
        button.DialogResult = DialogResult.Cancel;
        CancelButton = button;
    }

    public Button Save(Action? save, string? action = null)
    {
        var confirm = Action(action ?? I18n.Get("SaveOptions"));
        confirm.BackColor = Theme.Accent;
        confirm.ForeColor = Theme.AccentText;
        confirm.Click += (_, _) => {
            try { save?.Invoke(); DialogResult = DialogResult.OK; }
            catch (Exception ex) { UiDialogs.ShowError(this, Text, ex.Message); }
        };
        AcceptButton = confirm;
        var cancel = Action(I18n.Get("Cancel"));
        cancel.DialogResult = DialogResult.Cancel;
        CancelButton = cancel;
        return confirm;
    }
}
