namespace SteamLanBridge.Gui;

internal sealed class AntiCheatWarningForm : Form
{
    private readonly Button _continueButton;
    private readonly Button _cancelButton;
    private readonly System.Windows.Forms.Timer _countdownTimer = new() { Interval = 100 };
    private DateTime _deadlineUtc;

    public AntiCheatWarningForm(string gameName, string antiCheatName)
    {
        Text = "反作弊警告";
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
        ClientSize = new Size(620, 340);

        Label title = new()
        {
            AutoSize = true,
            Text = "检测到反作弊组件",
            Font = Theme.Ui(13F, FontStyle.Bold),
            ForeColor = Theme.Danger,
            Margin = new Padding(0, 0, 0, 10),
            UseMnemonic = false,
        };
        Label body = new()
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            Text = $"“{gameName}” 的文件名包含反作弊组件：{antiCheatName}。\n\n" +
                   "安装或升级模组会修改游戏目录，可能被反作弊检测，导致无法联机、封禁或账号限制。\n\n" +
                   "继续操作即表示你已了解上述风险。",
            ForeColor = Theme.Text,
            Margin = new Padding(0),
            UseMnemonic = false,
        };
        _cancelButton = CreateButton("取消", primary: false);
        _cancelButton.Size = new Size(96, 34);
        _cancelButton.DialogResult = DialogResult.Cancel;
        _continueButton = CreateButton("请阅读警告（5 秒）", primary: true);
        _continueButton.Size = new Size(250, 34);
        _continueButton.Enabled = false;
        _continueButton.Click += (_, _) =>
        {
            if (_continueButton.Enabled) DialogResult = DialogResult.OK;
        };

        FlowLayoutPanel buttons = new()
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Right,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = Theme.Window,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        buttons.Controls.Add(_continueButton);
        buttons.Controls.Add(_cancelButton);

        TableLayoutPanel root = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Theme.Window,
            Padding = new Padding(22, 20, 22, 18),
            Margin = new Padding(0),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(title, 0, 0);
        root.Controls.Add(body, 0, 1);
        root.Controls.Add(buttons, 0, 2);
        Controls.Add(root);

        CancelButton = _cancelButton;
        ActiveControl = _cancelButton;
        _countdownTimer.Tick += (_, _) => UpdateCountdown();
        Shown += (_, _) =>
        {
            _deadlineUtc = DateTime.UtcNow.AddSeconds(5);
            UpdateCountdown();
            _countdownTimer.Start();
        };
        FormClosed += (_, _) => _countdownTimer.Dispose();

        Scale(new SizeF(0.75F, 0.75F));
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        PerformAutoScale();
    }

    private void UpdateCountdown()
    {
        TimeSpan remaining = _deadlineUtc - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            _countdownTimer.Stop();
            _continueButton.Enabled = true;
            _continueButton.Text = "我已了解风险，继续安装";
            AcceptButton = _continueButton;
            return;
        }
        int seconds = Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
        _continueButton.Text = $"请阅读警告（{seconds} 秒）";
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
