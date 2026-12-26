namespace SteamLanBridge.Gui;

internal sealed class DetailsView : UserControl
{
    private readonly Label _emptyLabel;
    private readonly Panel _scroll = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly Panel _content = new() { Dock = DockStyle.Top };
    private readonly Panel _actions = new() { Dock = DockStyle.Bottom };
    private readonly Label _nameLabel;
    private readonly PictureBox _sourceIcon;
    private readonly Label _sourceLabel;
    private readonly FlowLayoutPanel _metaPanel;
    private readonly Label _bitnessBadge;
    private readonly PictureBox _engineIcon;
    private readonly PictureBox _antiCheatIcon;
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
        Padding = Padding.Empty;
        TabStop = false;

        _emptyLabel = new Label
        {
            AutoSize = false,
            Font = Theme.Ui(10.25F),
            ForeColor = Theme.Muted,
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
        _metaPanel = CreateBadgeLine(out _bitnessBadge);
        _metaPanel.Controls.Add(CreateIconControl(out _engineIcon));
        _metaPanel.Controls.Add(CreateIconControl(out _antiCheatIcon));
        _metaPanel.Controls.Add(CreateIconControl(out _sourceIcon));
        _sourceLabel = new Label
        {
            AutoSize = true,
            Font = Theme.Ui(8.75F),
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 2, 0, 0),
            UseMnemonic = false,
        };
        _metaPanel.Controls.Add(_sourceLabel);
        _metaPanel.WrapContents = true;
        _versionPanel = CreateIconLine(out _versionIcon, out _versionLabel);
        _rule = new Panel { BackColor = Theme.Border, Height = 1 };
        _pathHeader = CreateFieldHeader();
        _installHeader = CreateFieldHeader();
        _pathText = CreatePathBox();
        _installText = CreatePathBox();
        _primaryButton = CreateButton(primary: true);
        _upgradeButton = CreateButton();
        _openFolderButton = CreateButton();
        _uninstallButton = CreateButton();
        _uninstallButton.ForeColor = Theme.Danger;
        _uninstallButton.FlatAppearance.BorderSize = 0;
        _uninstallButton.BackColor = Theme.Surface;

        _primaryButton.Click += (_, _) => PrimaryActionRequested?.Invoke(this, EventArgs.Empty);
        _upgradeButton.Click += (_, _) => UpgradeRequested?.Invoke(this, EventArgs.Empty);
        _openFolderButton.Click += (_, _) => OpenFolderRequested?.Invoke(this, EventArgs.Empty);
        _uninstallButton.Click += (_, _) => UninstallRequested?.Invoke(this, EventArgs.Empty);

        _content.Controls.AddRange(new Control[]
        {
            _emptyLabel, _nameLabel, _metaPanel, _versionPanel, _rule, _pathHeader,
            _installHeader, _pathText, _installText,
        });
        _actions.Controls.AddRange([_primaryButton, _upgradeButton, _openFolderButton, _uninstallButton]);
        _scroll.Controls.Add(_content);
        Controls.AddRange([_scroll, _actions]);
        _content.Resize += (_, _) => LayoutInfo();
        ShowGame(null);
    }

    public void ApplyLanguage()
    {
        _pathHeader.Text = I18n.Get("Executable");
        _installHeader.Text = I18n.Get("InstallLocation");
        _pathText.AccessibleName = I18n.Get("ExecutablePath");
        _installText.AccessibleName = I18n.Get("InstallPath");
        _openFolderButton.Text = I18n.Get("OpenInstallFolder");
        _uninstallButton.Text = I18n.Get("Uninstall");
        _uninstallButton.AccessibleName = I18n.Get("UninstallMod");
    }

    public void ShowGame(GameEntry? game, bool noMatches = false)
    {
        SuspendLayout();
        if (_game?.Id != game?.Id) _scroll.AutoScrollPosition = Point.Empty;
        _game = game;
        bool hasGame = game is not null;
        _emptyLabel.Visible = !hasGame;
        _actions.Visible = hasGame;
        foreach (Control control in _content.Controls.Cast<Control>().Where(c => c != _emptyLabel)) control.Visible = hasGame;
        if (game is null)
        {
            _emptyLabel.Text = noMatches
                ? I18n.Get("NoMatches")
                : I18n.Get("EmptyLibrary");
            ResumeLayout(true);
            PerformLayout();
            return;
        }

        _nameLabel.Text = game.Name;
        _toolTip.SetToolTip(_nameLabel, game.Name);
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
        _bitnessBadge.AccessibleName = I18n.Format("Architecture", game.BitnessLabel);
        _engineIcon.AccessibleName = I18n.Format("Engine", game.EngineLabel);
        _toolTip.SetToolTip(_bitnessBadge, _bitnessBadge.AccessibleName);
        _toolTip.SetToolTip(_engineIcon, _engineIcon.AccessibleName);
        _versionPanel.Visible = game.IsInstalled;
        _versionLabel.Text = I18n.Format("ModVersion", ModVersioning.Installed(game));
        _upgradeButton.Visible = game.IsInstalled && ModVersioning.IsUpgradeAvailable(game);
        _upgradeButton.Text = I18n.Format("UpgradeTo", ModVersioning.Current);

        _pathText.Text = game.ExecutablePath;
        _toolTip.SetToolTip(_pathText, game.ExecutablePath);
        _installHeader.Visible = game.IsInstalled;
        _installText.Visible = game.IsInstalled;
        _installText.Text = game.InstallDir ?? string.Empty;
        _toolTip.SetToolTip(_installText, _installText.Text);
        _openFolderButton.Visible = game.IsInstalled;
        _uninstallButton.Visible = game.IsInstalled;

        if (game.IsInstalled)
        {
            _primaryButton.Text = I18n.Get("LaunchGame");
            _primaryButton.Enabled = game.IsAvailable && File.Exists(game.LauncherPath);
            _openFolderButton.Enabled = Directory.Exists(game.InstallDir);
        }
        else
        {
            _primaryButton.Text = I18n.Get("InstallMod");
            _primaryButton.Enabled = game.CanInstall;
        }
        _primaryButton.AccessibleName = _primaryButton.Text;
        UpdateIcons();
        ResumeLayout(true);
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_emptyLabel is null) return;
        if (_iconDpi != DeviceDpi) UpdateIcons();
        LayoutInfo();
        if (_game is null) return;
        int D(int value) => DpiScale.Dip(DeviceDpi, value);
        int x = D(16);
        int width = Math.Max(1, ClientSize.Width - 2 * x);
        int y = D(10);
        int gap = D(8);
        int height = Theme.ButtonHeight(_primaryButton, 38);
        _primaryButton.SetBounds(x, y, width, height);
        y += height;
        if (_game.IsInstalled)
        {
            height = Theme.ButtonHeight(_openFolderButton, 36);
            if (ModVersioning.IsUpgradeAvailable(_game))
            {
                _upgradeButton.SetBounds(x, y + gap, width, height);
                y += gap + height;
            }
            int uninstallWidth = TextRenderer.MeasureText(_uninstallButton.Text, _uninstallButton.Font).Width + D(36);
            int folderWidth = width - uninstallWidth - gap;
            if (folderWidth < TextRenderer.MeasureText(_openFolderButton.Text, _openFolderButton.Font).Width + D(32))
            {
                _openFolderButton.SetBounds(x, y + gap, width, height);
                y += gap + height;
                _uninstallButton.SetBounds(x, y + gap, width, height);
            }
            else
            {
                _openFolderButton.SetBounds(x, y + gap, folderWidth, height);
                _uninstallButton.SetBounds(x + folderWidth + gap, y + gap, uninstallWidth, height);
            }
            y += gap + height;
        }
        _actions.Height = y + D(14);
    }

    private void LayoutInfo()
    {
        int D(int value) => DpiScale.Dip(DeviceDpi, value);
        int x = D(16);
        int width = Math.Max(1, _content.ClientSize.Width - 2 * x);
        bool compact = _scroll.ClientSize.Height < D(150);
        int y = compact ? D(8) : x;

        void Place(Control control, int height, int gap)
        {
            control.SetBounds(x, y, width, height);
            y += height + D(gap);
        }

        void PlacePath(Label header, TextBox path)
        {
            Place(header, header.Font.Height + D(2), 3);
            path.Width = width;
            int lines = path.GetLineFromCharIndex(path.TextLength) + 1;
            Place(path, Math.Max(1, lines) * path.Font.Height + D(3), 14);
        }

        if (_game is null)
        {
            Place(_emptyLabel, _emptyLabel.GetPreferredSize(new Size(width, 0)).Height + D(8), 0);
        }
        else
        {
            int titleHeight = _nameLabel.GetPreferredSize(new Size(width, 0)).Height;
            Place(_nameLabel, Math.Clamp(titleHeight, _nameLabel.Font.Height, _nameLabel.Font.Height * 2) + D(4), compact ? 3 : 7);
            Place(_metaPanel, _metaPanel.GetPreferredSize(new Size(width, 0)).Height + D(2), compact ? 4 : 8);
            if (_game.IsInstalled)
                Place(_versionPanel, _versionPanel.GetPreferredSize(new Size(width, 0)).Height + D(2), 8);

            Place(_rule, D(1), 13);
            PlacePath(_pathHeader, _pathText);
            if (_game.IsInstalled) PlacePath(_installHeader, _installText);
        }
        _content.Height = y;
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
        string? antiCheat = AntiCheatDetector.Detect(_game);
        _antiCheatIcon.Visible = antiCheat is not null;
        if (antiCheat is not null)
        {
            SetPictureImage(_antiCheatIcon, AntiCheatDetector.IconNameFor(antiCheat));
            _antiCheatIcon.AccessibleName = I18n.Get("AntiCheat") + antiCheat;
            _toolTip.SetToolTip(_antiCheatIcon, _antiCheatIcon.AccessibleName);
        }
        else
        {
            _antiCheatIcon.AccessibleName = string.Empty;
            _toolTip.SetToolTip(_antiCheatIcon, string.Empty);
        }
        SetPictureImage(_sourceIcon, GameLibraryQuery.SourceIconName(_game?.Source ?? GameSource.Manual));
        SetPictureImage(_versionIcon, "info_outline");
        SetButtonImage(_primaryButton, _game?.IsInstalled == true ? "play_arrow_white" : "download_white");
        SetButtonImage(_upgradeButton, "upload");
        SetButtonImage(_openFolderButton, "folder_open");
        SetButtonImage(_uninstallButton, "delete_outline");
        StylePrimaryButton(_game is { IsInstalled: false } && antiCheat is not null);
    }

    private void StylePrimaryButton(bool riskyInstall)
    {
        Color background = !_primaryButton.Enabled ? Theme.Badge : riskyInstall ? Theme.DangerSurface : Theme.Accent;
        _primaryButton.BackColor = background;
        _primaryButton.ForeColor = Theme.AccentText;
        _primaryButton.FlatAppearance.BorderColor = background;
        _primaryButton.FlatAppearance.MouseOverBackColor = riskyInstall ? Theme.DangerSurfaceHover : Theme.AccentHover;
        _primaryButton.FlatAppearance.MouseDownBackColor = riskyInstall ? Theme.DangerSurfacePressed : Theme.AccentPressed;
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

    private static Label CreateFieldHeader() => new()
    {
        AutoSize = false,
        Font = Theme.Ui(8.5F),
        ForeColor = Theme.Muted,
        UseMnemonic = false,
    };

    private static TextBox CreatePathBox() => new()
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
    };

    private static Button CreateButton(bool primary = false)
    {
        Button button = new()
        {
            FlatStyle = FlatStyle.Flat,
            Font = Theme.Ui(9.25F, primary ? FontStyle.Bold : FontStyle.Regular),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TextImageRelation = TextImageRelation.ImageBeforeText,
            ImageAlign = ContentAlignment.MiddleCenter,
            TextAlign = ContentAlignment.MiddleCenter,
            TabStop = true,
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
        int size = DpiScale.Dip(picture.DeviceDpi, 16);
        picture.Size = new Size(size, size);
        picture.Image = UiIcons.Load(name, size);
        previous?.Dispose();
    }

    private static void SetButtonImage(Button button, string name)
    {
        Image? previous = button.Image;
        button.Image = UiIcons.Load(name, DpiScale.Dip(button.DeviceDpi, 16));
        previous?.Dispose();
    }
}
