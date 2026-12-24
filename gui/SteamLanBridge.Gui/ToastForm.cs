namespace SteamLanBridge.Gui;

internal sealed class ToastForm : Form
{
    private readonly Panel _accent;
    private readonly Label _titleLabel;
    private readonly Label _bodyLabel;
    private readonly Label _closeLabel;
    private readonly System.Windows.Forms.Timer _hideTimer;

    public ToastForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.FromArgb(32, 37, 43);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Size = new Size(380, 94);
        Font = Theme.Ui(9F);
        Cursor = Cursors.Default;

        _accent = new Panel { BackColor = Theme.Accent };
        _titleLabel = new Label
        {
            AutoSize = false,
            BackColor = Color.Transparent,
            ForeColor = Color.White,
            Font = Theme.Ui(10.5F, FontStyle.Bold),
            UseMnemonic = false,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _bodyLabel = new Label
        {
            AutoSize = false,
            BackColor = Color.Transparent,
            ForeColor = Color.FromArgb(218, 225, 235),
            Font = Theme.Ui(9F),
            UseMnemonic = false,
            TextAlign = ContentAlignment.TopLeft,
        };
        _closeLabel = new Label
        {
            AutoSize = false,
            BackColor = Color.FromArgb(218, 225, 235),
            ForeColor = Color.FromArgb(180, 190, 203),
            Font = Theme.Ui(12F),
            Image = UiIcons.Load("close", DpiScale.For(96, 18)),
            ImageAlign = ContentAlignment.MiddleCenter,
            Cursor = Cursors.Hand,
            AccessibleName = "关闭提示",
        };
        _hideTimer = new System.Windows.Forms.Timer { Interval = 4200 };
        _hideTimer.Tick += (_, _) => HideToast();

        Click += (_, _) => HideToast();
        _titleLabel.Click += (_, _) => HideToast();
        _bodyLabel.Click += (_, _) => HideToast();
        _closeLabel.Click += (_, _) => HideToast();
        Controls.AddRange(new Control[] { _accent, _titleLabel, _bodyLabel, _closeLabel });
        Scale(new SizeF(0.75F, 0.75F));
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        PerformAutoScale();
        if (_closeLabel is not null)
        {
            Image? previous = _closeLabel.Image;
            _closeLabel.Image = UiIcons.Load("close", DpiScale.For(this, 18));
            previous?.Dispose();
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
            parameters.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
            return parameters;
        }
    }

    public void ShowMessage(Form owner, string title, string body)
    {
        _titleLabel.Text = title;
        _bodyLabel.Text = body;
        Rectangle area = Screen.FromControl(owner).WorkingArea;
        int margin = DpiScale.For(this, 18);
        Location = new Point(area.Right - Width - margin, area.Top + margin);
        _hideTimer.Stop();
        _hideTimer.Start();
        if (!Visible) Show(owner);
        BringToFront();
    }

    public void HideToast()
    {
        _hideTimer.Stop();
        if (Visible) Hide();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_closeLabel is null) return;
        Image? previous = _closeLabel.Image;
        _closeLabel.Image = UiIcons.Load("close", DpiScale.For(this, 18));
        previous?.Dispose();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_titleLabel is null || _bodyLabel is null || _closeLabel is null || _accent is null) return;
        int D(int value) => DpiScale.For(this, value);
        _accent.SetBounds(0, 0, D(4), ClientSize.Height);
        _closeLabel.SetBounds(ClientSize.Width - D(32), D(8), D(24), D(24));
        _titleLabel.SetBounds(D(18), D(12), ClientSize.Width - D(52), D(24));
        _bodyLabel.SetBounds(D(18), D(37), ClientSize.Width - D(36), ClientSize.Height - D(46));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hideTimer.Dispose();
        base.Dispose(disposing);
    }
}
