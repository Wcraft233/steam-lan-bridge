namespace SteamLanBridge.Gui;

internal sealed class DetailsView : UserControl
{
    private readonly Label _emptyLabel;
    private readonly Label _nameLabel;
    private readonly Label _sourceLabel;
    private readonly Label _metaLabel;
    private readonly Label _pathHeader;
    private readonly Label _installHeader;
    private readonly TextBox _pathText;
    private readonly TextBox _installText;
    private readonly Panel _rule;
    private readonly Button _primaryButton;
    private readonly Button _editConfigButton;
    private readonly Button _openFolderButton;
    private readonly Button _uninstallButton;
    private GameEntry? _game;

    public event EventHandler? PrimaryActionRequested;
    public event EventHandler? EditConfigRequested;
    public event EventHandler? OpenFolderRequested;
    public event EventHandler? UninstallRequested;

    public DetailsView()
    {
        DoubleBuffered = true;
        BackColor = Theme.Surface;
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
        _sourceLabel = new Label
        {
            AutoSize = false,
            Font = Theme.Ui(8.75F),
            ForeColor = Theme.Muted,
            UseMnemonic = false,
        };
        _metaLabel = new Label
        {
            AutoSize = false,
            Font = Theme.Ui(9.5F),
            ForeColor = Theme.Text,
            UseMnemonic = false,
        };
        _rule = new Panel { BackColor = Theme.Border, Height = 1 };
        _pathHeader = CreateFieldHeader("可执行文件");
        _installHeader = CreateFieldHeader("安装位置");
        _pathText = CreatePathBox("可执行文件路径");
        _installText = CreatePathBox("安装位置路径");
        _primaryButton = CreateButton("安装模组", primary: true);
        _editConfigButton = CreateButton("编辑配置");
        _openFolderButton = CreateButton("打开安装目录");
        _uninstallButton = CreateButton("卸载模组");
        _uninstallButton.ForeColor = Theme.Danger;
        _uninstallButton.TextAlign = ContentAlignment.MiddleLeft;
        _uninstallButton.FlatAppearance.BorderSize = 0;
        _uninstallButton.BackColor = Theme.Surface;

        _primaryButton.Click += (_, _) => PrimaryActionRequested?.Invoke(this, EventArgs.Empty);
        _editConfigButton.Click += (_, _) => EditConfigRequested?.Invoke(this, EventArgs.Empty);
        _openFolderButton.Click += (_, _) => OpenFolderRequested?.Invoke(this, EventArgs.Empty);
        _uninstallButton.Click += (_, _) => UninstallRequested?.Invoke(this, EventArgs.Empty);

        Controls.AddRange(new Control[]
        {
            _emptyLabel, _nameLabel, _sourceLabel, _metaLabel, _rule, _pathHeader, _installHeader,
            _pathText, _installText, _primaryButton, _editConfigButton, _openFolderButton, _uninstallButton,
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
            ? $"Steam  ·  AppID {game.SteamAppId}"
            : "手动添加";

        List<string> meta = new() { "位数 " + game.BitnessLabel, "引擎 " + game.EngineLabel };
        if (game.IsInstalled) meta.Add("已安装");
        else if (!game.IsAvailable) meta.Add("可执行文件不存在");
        else if (!game.CanInstall) meta.Add("当前安装包仅支持 x86 / x64");
        else meta.Add("未安装");
        _metaLabel.Text = string.Join("  ·  ", meta);
        _metaLabel.ForeColor = !game.IsInstalled && (!game.IsAvailable || !game.CanInstall) ? Theme.Danger : Theme.Text;

        _pathText.Text = game.ExecutablePath;
        _installHeader.Visible = game.IsInstalled;
        _installText.Visible = game.IsInstalled;
        _installText.Text = game.InstallDir ?? string.Empty;
        _editConfigButton.Visible = game.IsInstalled;
        _openFolderButton.Visible = game.IsInstalled;
        _uninstallButton.Visible = game.IsInstalled;

        if (game.IsInstalled)
        {
            _primaryButton.Text = "启动游戏";
            _primaryButton.Enabled = game.IsAvailable && File.Exists(game.LauncherPath) && File.Exists(game.ConfigPath);
            _editConfigButton.Enabled = File.Exists(game.ConfigPath);
            _openFolderButton.Enabled = Directory.Exists(game.InstallDir);
        }
        else
        {
            _primaryButton.Text = "安装模组";
            _primaryButton.Enabled = game.CanInstall;
        }
        _primaryButton.AccessibleName = _primaryButton.Text;
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        // Setting Padding in the constructor raises OnLayout before the child
        // controls have been created. There is nothing to position until then.
        if (_emptyLabel is null) return;
        int x = Padding.Left;
        int width = Math.Max(80, ClientSize.Width - Padding.Horizontal);
        int y = Padding.Top;

        if (_game is null)
        {
            _emptyLabel.Bounds = new Rectangle(x, y, width, Math.Max(80, ClientSize.Height - Padding.Vertical));
            return;
        }

        _nameLabel.SetBounds(x, y, width, 44);
        y += 46;
        _sourceLabel.SetBounds(x, y, width, 22);
        y += 26;
        _metaLabel.SetBounds(x, y, width, 26);
        y += 38;
        _rule.SetBounds(x, y, width, 1);
        y += 20;
        _pathHeader.SetBounds(x, y, width, 20);
        y += 22;
        _pathText.SetBounds(x, y, width, 42);
        y += 56;
        if (_game.IsInstalled)
        {
            _installHeader.SetBounds(x, y, width, 20);
            y += 22;
            _installText.SetBounds(x, y, width, 42);
            y += 56;
        }
        _primaryButton.SetBounds(x, y, width, 40);
        y += 50;
        if (_game.IsInstalled)
        {
            int gap = 8;
            int half = Math.Max(70, (width - gap) / 2);
            _editConfigButton.SetBounds(x, y, half, 34);
            _openFolderButton.SetBounds(x + half + gap, y, width - half - gap, 34);
            y += 42;
            _uninstallButton.SetBounds(x, y, width, 30);
        }
    }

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
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(225, 229, 235);
        }
        return button;
    }
}
