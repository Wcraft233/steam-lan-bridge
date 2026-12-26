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
        Size = new Size(360, 100);
        Font = Theme.Ui(9F);
        Cursor = Cursors.Default;

        _accent = new Panel { BackColor = Theme.Accent };
        _titleLabel = new Label
        {
            AutoSize = false,
            AutoEllipsis = true,
            BackColor = Color.Transparent,
            ForeColor = Color.White,
            Font = Theme.Ui(10.5F, FontStyle.Bold),
            UseMnemonic = false,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _bodyLabel = new Label
        {
            AutoSize = false,
            AutoEllipsis = true,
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
        };
        _hideTimer = new System.Windows.Forms.Timer { Interval = 4200 };
        _hideTimer.Tick += (_, _) => HideToast();

        Click += (_, _) => HideToast();
        _titleLabel.Click += (_, _) => HideToast();
        _bodyLabel.Click += (_, _) => HideToast();
        _closeLabel.Click += (_, _) => HideToast();
        Controls.AddRange(new Control[] { _accent, _titleLabel, _bodyLabel, _closeLabel });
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
        _closeLabel.AccessibleName = I18n.Get("CloseToast");
        _titleLabel.Text = title;
        _bodyLabel.Text = body;
        PositionToast(Screen.FromControl(owner).WorkingArea, owner.DeviceDpi);
        _hideTimer.Stop();
        _hideTimer.Start();
        if (!Visible) Show(owner);
        PositionToast(Screen.FromControl(owner).WorkingArea, DeviceDpi);
        BringToFront();
    }

    private void PositionToast(Rectangle area, int dpi)
    {
        int D(int value) => DpiScale.Dip(dpi, value);
        int margin = D(14);
        int width = Math.Min(D(360), area.Width - margin * 2);
        int titleHeight = Math.Max(D(24), _titleLabel.Font.Height);
        int bodyHeight = _bodyLabel.GetPreferredSize(new Size(width - D(36), 0)).Height;
        int height = Math.Min(area.Height - 2 * margin,
            D(32) + titleHeight + Math.Clamp(bodyHeight, _bodyLabel.Font.Height * 2, _bodyLabel.Font.Height * 6));
        Bounds = new Rectangle(area.Right - width - margin, area.Top + margin, width, height);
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
        if (Visible) PositionToast(Screen.FromControl(this).WorkingArea, DeviceDpi);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_titleLabel is null || _bodyLabel is null || _closeLabel is null || _accent is null) return;
        int D(int value) => DpiScale.Dip(DeviceDpi, value);
        _accent.SetBounds(0, 0, D(4), ClientSize.Height);
        _closeLabel.SetBounds(ClientSize.Width - D(36), D(9), D(26), D(26));
        _titleLabel.SetBounds(D(18), D(10), ClientSize.Width - D(60), Math.Max(D(24), _titleLabel.Font.Height));
        int bodyTop = _titleLabel.Bottom + D(6);
        _bodyLabel.SetBounds(D(18), bodyTop, ClientSize.Width - D(36), ClientSize.Height - bodyTop - D(12));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hideTimer.Dispose();
            _closeLabel.Image?.Dispose();
        }
        base.Dispose(disposing);
    }
}
