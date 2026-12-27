namespace SteamLanBridge.Gui;

internal sealed class InstallWarningForm : Form
{
    private readonly Button _continueButton;
    private readonly Button _cancelButton;
    private readonly Label _title;
    private readonly Label _body;
    private readonly Panel _message;
    private readonly string _confirmText;
    private readonly System.Windows.Forms.Timer? _countdownTimer;
    private long _deadline;

    public static InstallWarningForm AntiCheat(string gameName, string antiCheatName) =>
        new(I18n.Get("WarningTitle"), I18n.Get("AntiCheatDetected"),
            I18n.Format("WarningGame", gameName, antiCheatName) + I18n.Get("WarningRisk") + I18n.Get("WarningConsent"),
            I18n.Get("AcceptRisk"), countdown: true);

    public static InstallWarningForm Incompatible(string gameName, string reason) =>
        new(I18n.Get("Profiles"), I18n.Get("Incompatible"),
            I18n.Format("IncompatibleWarning", gameName, reason), I18n.Get("ContinueInstall"), countdown: false);

    private InstallWarningForm(string caption, string title, string body, string confirmText, bool countdown)
    {
        _confirmText = confirmText;
        Text = caption;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = Theme.Ui(9.25F);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(460, 280);

        _title = new()
        {
            AutoSize = true,
            Text = title,
            Font = Theme.Ui(13F, FontStyle.Bold),
            ForeColor = Theme.Danger,
            Margin = new Padding(0, 0, 0, 10),
            UseMnemonic = false,
        };
        _body = new()
        {
            AutoSize = true,
            Text = body,
            ForeColor = Theme.Text,
            Margin = new Padding(0),
            UseMnemonic = false,
        };
        _cancelButton = CreateButton(I18n.Get("Cancel"), primary: false);
        _cancelButton.DialogResult = DialogResult.Cancel;
        _continueButton = CreateButton(confirmText, primary: true);
        _continueButton.Click += (_, _) =>
        {
            if (_continueButton.Enabled) DialogResult = DialogResult.OK;
        };

        _message = new Panel { AutoScroll = true };
        _message.Controls.Add(_body);
        Controls.AddRange([_title, _message, _cancelButton, _continueButton]);

        CancelButton = _cancelButton;
        ActiveControl = _cancelButton;
        if (!countdown) return;
        _continueButton.Text = I18n.Format("ReadWarning", 5);
        _continueButton.Enabled = false;
        _continueButton.BackColor = Theme.Surface;
        _continueButton.FlatAppearance.BorderColor = Theme.Border;
        _countdownTimer = new() { Interval = 100 };
        _countdownTimer.Tick += (_, _) => UpdateCountdown();
        Shown += (_, _) =>
        {
            _deadline = Environment.TickCount64 + 5000;
            UpdateCountdown();
            _countdownTimer.Start();
        };
        FormClosed += (_, _) => _countdownTimer.Dispose();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitWarning();
        DpiScale.CenterDialog(this);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        FitWarning();
    }

    private void FitWarning()
    {
        int D(int value) => DpiScale.Dip(DeviceDpi, value);
        int pad = D(20);
        int gap = D(10);
        Size available = Screen.FromControl(this).WorkingArea.Size - (Size - ClientSize);
        int width = Math.Min(D(460), available.Width);
        int content = width - 2 * pad;
        int buttonHeight = Theme.ButtonHeight(_continueButton, 36);
        int confirmWidth = Math.Min(content, Math.Max(D(190),
            TextRenderer.MeasureText(_confirmText, _continueButton.Font).Width + D(30)));
        int cancelWidth = D(90);
        bool stack = confirmWidth + gap + cancelWidth > content;
        int footer = stack ? 2 * buttonHeight + gap : buttonHeight;
        _title.Location = new Point(pad, pad);
        int top = _title.Bottom + D(12);
        _body.MaximumSize = new Size(content, 0);
        int maxHeight = Math.Min(available.Height, D(520));
        int height = Math.Min(maxHeight, top + _body.PreferredHeight + 2 * pad + footer);
        ClientSize = new Size(width, height);
        int buttonTop = height - pad - footer;
        _message.SetBounds(pad, top, content, Math.Max(1, buttonTop - pad - top));
        if (_body.PreferredHeight > _message.Height)
            _body.MaximumSize = new Size(content - SystemInformation.VerticalScrollBarWidth, 0);
        _continueButton.SetBounds(width - pad - confirmWidth, height - pad - buttonHeight, confirmWidth, buttonHeight);
        _cancelButton.SetBounds(stack ? width - pad - cancelWidth : _continueButton.Left - gap - cancelWidth,
            buttonTop, cancelWidth, buttonHeight);
    }

    private void UpdateCountdown()
    {
        long remaining = _deadline - Environment.TickCount64;
        if (remaining <= 0)
        {
            _countdownTimer?.Stop();
            _continueButton.BackColor = Theme.DangerSurface;
            _continueButton.FlatAppearance.BorderColor = Theme.DangerSurface;
            _continueButton.Enabled = true;
            _continueButton.Text = _confirmText;
            AcceptButton = _continueButton;
            return;
        }
        int seconds = (int)((remaining + 999) / 1000);
        _continueButton.Text = I18n.Format("ReadWarning", seconds);
    }

    private static Button CreateButton(string text, bool primary)
    {
        Button button = new()
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            Font = Theme.Ui(9.25F, primary ? FontStyle.Bold : FontStyle.Regular),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            Margin = new Padding(8, 0, 0, 0),
        };
        button.FlatAppearance.BorderSize = 1;
        if (primary)
        {
            button.BackColor = Theme.DangerSurface;
            button.ForeColor = Color.White;
            button.FlatAppearance.BorderColor = Theme.DangerSurface;
            button.FlatAppearance.MouseOverBackColor = Theme.DangerSurfaceHover;
            button.FlatAppearance.MouseDownBackColor = Theme.DangerSurfacePressed;
        }
        else
        {
            button.BackColor = Theme.Surface;
            button.ForeColor = Theme.Text;
            button.FlatAppearance.BorderColor = Theme.Border;
            button.FlatAppearance.MouseOverBackColor = Theme.Hover;
            button.FlatAppearance.MouseDownBackColor = Theme.Pressed;
        }
        return button;
    }
}
