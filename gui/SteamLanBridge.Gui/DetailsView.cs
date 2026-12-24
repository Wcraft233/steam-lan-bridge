namespace SteamLanBridge.Gui;

internal sealed class DetailsView : UserControl
{
    private readonly Label _emptyLabel;
    private readonly Label _nameLabel;
    private readonly FlowLayoutPanel _sourcePanel;
    private readonly PictureBox _sourceIcon;
    private readonly Label _sourceLabel;
    private readonly FlowLayoutPanel _metaPanel;
    private readonly Label _bitnessBadge;
    private readonly PictureBox _engineIcon;
    private readonly ToolTip _toolTip = new();
    private readonly FlowLayoutPanel _versionPanel;
    private readonly PictureBox _versionIcon;
    private readonly Label _versionLabel;
    private readonly Label _pathHeader;
    private readonly Label _installHeader;
    private readonly TextBox _pathText;
    private readonly TextBox _installText;
    private readonly Panel _rule;
    private readonly Button _primaryButton;
    private readonly Button _upgradeButton;
    private readonly Button _openFolderButton;
    private readonly Button _uninstallButton;
    private GameEntry? _game;
    private int _iconDpi = -1;

    public event EventHandler? PrimaryActionRequested;
    public event EventHandler? UpgradeRequested;
    public event EventHandler? OpenFolderRequested;
    public event EventHandler? UninstallRequested;

    public DetailsView()
    {
        DoubleBuffered = true;
        BackColor = Theme.Surface;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Inherit;
        Padding = new Padding(24, 20, 24, 20);
        TabStop = false;

        _emptyLabel = new Label
        {
            AutoSize = false,
            Font = Theme.Ui(10.25F),
            ForeColor = Theme.Muted,
            Text = "从左侧列表选择游戏，或使用上方按钮扫描 Steam、添加可执行文件。",
            UseMnemonic = false,
        };
        _nameLabel = new Label
        {
            AutoSize = false,
            AutoEllipsis = true,
            Font = Theme.Ui(15F, FontStyle.Bold),
            ForeColor = Theme.Text,
            UseMnemonic = false,
        };
        _sourcePanel = CreateIconOnlyLine(out _sourceIcon);
        _sourceLabel = new Label
        {
            AutoSize = true,
            Font = Theme.Ui(8.75F),
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 2, 12, 0),
            UseMnemonic = false,
        };
        _sourcePanel.Controls.Add(_sourceLabel);
        _metaPanel = CreateBadgeLine(out _bitnessBadge);
        _metaPanel.Controls.Add(CreateIconControl(out _engineIcon));
        _versionPanel = CreateIconLine(out _versionIcon, out _versionLabel);
        _rule = new Panel { BackColor = Theme.Border, Height = 1 };
        _pathHeader = CreateFieldHeader("可执行文件");
        _installHeader = CreateFieldHeader("安装位置");
        _pathText = CreatePathBox("可执行文件路径");
        _installText = CreatePathBox("安装位置路径");
        _primaryButton = CreateButton("安装模组", primary: true);
        _upgradeButton = CreateButton("升级模组");
        _openFolderButton = CreateButton("打开安装目录");
        _uninstallButton = CreateButton("卸载模组");
        _uninstallButton.ForeColor = Theme.Danger;
        _uninstallButton.TextAlign = ContentAlignment.MiddleLeft;
        _uninstallButton.FlatAppearance.BorderSize = 0;
        _uninstallButton.BackColor = Theme.Surface;

        _primaryButton.Click += (_, _) => PrimaryActionRequested?.Invoke(this, EventArgs.Empty);
        _upgradeButton.Click += (_, _) => UpgradeRequested?.Invoke(this, EventArgs.Empty);
        _openFolderButton.Click += (_, _) => OpenFolderRequested?.Invoke(this, EventArgs.Empty);
        _uninstallButton.Click += (_, _) => UninstallRequested?.Invoke(this, EventArgs.Empty);

        Controls.AddRange(new Control[]
        {
            _emptyLabel, _nameLabel, _sourcePanel, _metaPanel, _versionPanel, _rule, _pathHeader,
            _installHeader, _pathText, _installText, _primaryButton, _upgradeButton, _openFolderButton,
            _uninstallButton,
        });
        ShowGame(null);
    }

    public void ShowGame(GameEntry? game)
    {
        _game = game;
        bool hasGame = game is not null;
        _emptyLabel.Visible = !hasGame;
        foreach (Control control in Controls.Cast<Control>().Where(c => c != _emptyLabel)) control.Visible = hasGame;
        if (game is null)
        {
            PerformLayout();
            return;
        }

        _nameLabel.Text = game.Name;
        _sourceLabel.Text = game.Source == GameSource.Steam
            ? string.IsNullOrWhiteSpace(game.SteamAppId) ? "Steam" : game.SteamAppId
            : GameLibraryQuery.SourceLabel(game.Source);
        _bitnessBadge.Text = game.Bitness switch
        {
            GameBitness.X86 => "x86",
            GameBitness.X64 => "x64",
            GameBitness.Arm64 => "ARM64",
            _ => "?",
        };
        _bitnessBadge.AccessibleName = $"架构：{game.BitnessLabel}";
        _engineIcon.AccessibleName = $"引擎：{game.EngineLabel}";
        _toolTip.SetToolTip(_bitnessBadge, _bitnessBadge.AccessibleName);
        _toolTip.SetToolTip(_engineIcon, _engineIcon.AccessibleName);
        _versionPanel.Visible = game.IsInstalled;
        _versionLabel.Text = $"模组版本 {ModVersioning.Installed(game)}";
        _upgradeButton.Visible = game.IsInstalled && ModVersioning.IsUpgradeAvailable(game);
        _upgradeButton.Text = $"升级到 {ModVersioning.Current}";

        _pathText.Text = game.ExecutablePath;
        _installHeader.Visible = game.IsInstalled;
        _installText.Visible = game.IsInstalled;
        _installText.Text = game.InstallDir ?? string.Empty;
        _openFolderButton.Visible = game.IsInstalled;
        _uninstallButton.Visible = game.IsInstalled;

        if (game.IsInstalled)
        {
            _primaryButton.Text = "启动游戏";
            _primaryButton.Enabled = game.IsAvailable && File.Exists(game.LauncherPath);
            _openFolderButton.Enabled = Directory.Exists(game.InstallDir);
        }
        else
        {
            _primaryButton.Text = "安装模组";
            _primaryButton.Enabled = game.CanInstall;
        }
        _primaryButton.AccessibleName = _primaryButton.Text;
        UpdateIcons();
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_emptyLabel is null) return;
        if (_iconDpi != DeviceDpi) UpdateIcons();
        int x = Padding.Left;
        int width = Math.Max(80, ClientSize.Width - Padding.Horizontal);
        int y = Padding.Top;

        if (_game is null)
        {
            _emptyLabel.Bounds = new Rectangle(x, y, width, Math.Max(80, ClientSize.Height - Padding.Vertical));
            return;
        }

        int D(int value) => DpiScale.For(this, value);

        _nameLabel.SetBounds(x, y, width, D(44));
        y += D(46);
        _sourcePanel.SetBounds(x, y, width, D(22));
        y += D(26);
        _metaPanel.SetBounds(x, y, width, D(30));
        y += D(34);
        if (_game.IsInstalled)
        {
            _versionPanel.SetBounds(x, y, width, D(26));
            y += D(30);
        }
        _rule.SetBounds(x, y, width, D(1));
        y += D(20);
        _pathHeader.SetBounds(x, y, width, D(20));
        y += D(22);
        _pathText.SetBounds(x, y, width, D(42));
        y += D(56);
        if (_game.IsInstalled)
        {
            _installHeader.SetBounds(x, y, width, D(20));
            y += D(22);
            _installText.SetBounds(x, y, width, D(42));
            y += D(56);
        }
        _primaryButton.SetBounds(x, y, width, D(40));
        y += D(50);
        if (_upgradeButton.Visible)
        {
            _upgradeButton.SetBounds(x, y, width, D(34));
            y += D(42);
        }
        if (_game.IsInstalled)
        {
            _openFolderButton.SetBounds(x, y, width, D(34));
            y += D(42);
            _uninstallButton.SetBounds(x, y, width, D(30));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }

    private void UpdateIcons()
    {
        _iconDpi = DeviceDpi;
        string engineIconName = GameLibraryQuery.EngineIconName(_game?.EngineName);
        _engineIcon.Visible = engineIconName.Length > 0;
        if (engineIconName.Length > 0) SetPictureImage(_engineIcon, engineIconName);
        SetPictureImage(_sourceIcon, GameLibraryQuery.SourceIconName(_game?.Source ?? GameSource.Manual));
        SetPictureImage(_versionIcon, "info_outline");
        SetButtonImage(_primaryButton, _game?.IsInstalled == true ? "play_arrow_white" : "download_white");
        SetButtonImage(_upgradeButton, "upload");
        SetButtonImage(_openFolderButton, "folder_open");
        SetButtonImage(_uninstallButton, "delete_outline");
    }

    private static FlowLayoutPanel CreateBadgeLine(out Label badge)
    {
        FlowLayoutPanel panel = new()
        {
            AutoSize = false,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Surface,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        badge = new Label
        {
            AutoSize = true,
            BackColor = Theme.Badge,
            ForeColor = Theme.Accent,
            BorderStyle = BorderStyle.None,
            Font = Theme.Ui(8.5F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Padding = new Padding(6, 2, 6, 2),
            Margin = new Padding(0, 0, 10, 0),
            UseMnemonic = false,
        };
        panel.Controls.Add(badge);
        return panel;
    }

    private static FlowLayoutPanel CreateIconLine(out PictureBox icon, out Label label)
    {
        FlowLayoutPanel panel = CreateIconOnlyLine(out icon);
        label = CreateTextLabel();
        panel.Controls.Add(label);
        return panel;
    }

    private static FlowLayoutPanel CreateIconOnlyLine(out PictureBox icon)
    {
        FlowLayoutPanel panel = new()
        {
            AutoSize = false,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Surface,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        panel.Controls.Add(CreateIconControl(out icon));
        return panel;
    }

    private static PictureBox CreateIconControl(out PictureBox icon)
    {
        icon = new PictureBox
        {
            SizeMode = PictureBoxSizeMode.Zoom,
            Margin = new Padding(0, 2, 3, 0),
            BackColor = Color.Transparent,
        };
        return icon;
    }

    private static Label CreateTextLabel() => new()
    {
        AutoSize = true,
        Font = Theme.Ui(9.5F),
        ForeColor = Theme.Text,
        Margin = new Padding(0, 2, 12, 0),
        UseMnemonic = false,
    };

    private static Label CreateFieldHeader(string text) => new()
    {
        AutoSize = false,
        Font = Theme.Ui(8.5F),
        ForeColor = Theme.Muted,
        Text = text,
        UseMnemonic = false,
    };

    private static TextBox CreatePathBox(string accessibleName) => new()
    {
        ReadOnly = true,
        BorderStyle = BorderStyle.None,
        BackColor = Theme.Surface,
        ForeColor = Theme.Muted,
        Font = Theme.Ui(9F),
        Multiline = true,
        WordWrap = true,
        ScrollBars = ScrollBars.None,
        TabStop = true,
        AccessibleName = accessibleName,
    };

    private static Button CreateButton(string text, bool primary = false)
    {
        Button button = new()
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            Font = Theme.Ui(9.25F, primary ? FontStyle.Bold : FontStyle.Regular),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TextImageRelation = TextImageRelation.ImageBeforeText,
            ImageAlign = ContentAlignment.MiddleLeft,
            TextAlign = ContentAlignment.MiddleLeft,
            TabStop = true,
            AccessibleName = text,
        };
        button.FlatAppearance.BorderSize = 1;
        if (primary)
        {
            button.BackColor = Theme.Accent;
            button.ForeColor = Theme.AccentText;
            button.FlatAppearance.BorderColor = Theme.Accent;
            button.FlatAppearance.MouseOverBackColor = Theme.AccentHover;
            button.FlatAppearance.MouseDownBackColor = Theme.AccentPressed;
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

    private static void SetPictureImage(PictureBox picture, string name)
    {
        Image? previous = picture.Image;
        int size = DpiScale.For(picture, 18);
        picture.Size = new Size(size, size);
        picture.Image = UiIcons.Load(name, size);
        previous?.Dispose();
    }

    private static void SetButtonImage(Button button, string name)
    {
        Image? previous = button.Image;
        button.Image = UiIcons.Load(name, DpiScale.For(button, 18));
        previous?.Dispose();
    }
}
