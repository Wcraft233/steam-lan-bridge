using System.Diagnostics;

namespace SteamLanBridge.Gui;

public sealed class MainForm : Form
{
    private readonly StateStore _store = new();
    private readonly SteamScanner _scanner = new();
    private readonly EngineDetector _engineDetector = new();
    private readonly Button _scanButton;
    private readonly Button _addButton;
    private readonly ListView _gameList;
    private readonly ImageList _gameLogoList;
    private readonly DetailsView _details;
    private readonly SplitContainer _split;
    private readonly Label _statusLabel;
    private readonly Label _summaryLabel;
    private readonly ToastForm _toast = new();
    private readonly System.Windows.Forms.Timer _activityTimer;
    private readonly Dictionary<string, bool> _activeStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _logoImageIndexes = new(StringComparer.Ordinal);
    private GuiState _state = new();
    private bool _scanning;

    public MainForm()
    {
        Diagnostics.Trace("MainForm ctor start");
        Text = "SteamLanBridge";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1120, 700);
        MinimumSize = new Size(920, 560);
        BackColor = Theme.Window;
        Font = Theme.Ui(9.25F);
        AutoScaleMode = AutoScaleMode.Dpi;

        _scanButton = CreateToolbarButton("扫描 Steam 游戏");
        _addButton = CreateToolbarButton("添加游戏…");
        _scanButton.Click += async (_, _) => await ScanSteamAsync();
        _addButton.Click += (_, _) => AddGameFromDialog();

        _gameLogoList = new ImageList
        {
            ImageSize = new Size(GameLogoService.LogoWidth, GameLogoService.LogoHeight),
            ColorDepth = ColorDepth.Depth32Bit,
        };

        _gameList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.Ui(9.25F),
            ShowItemToolTips = true,
            UseCompatibleStateImageBehavior = false,
            SmallImageList = _gameLogoList,
            AccessibleName = "游戏列表",
        };
        _gameList.Columns.Add("游戏", 260);
        _gameList.Columns.Add("版本", 70);
        _gameList.Columns.Add("引擎", 116);
        _gameList.Columns.Add("状态", 86);
        _gameList.Columns.Add("可执行文件", 300);
        _gameList.SelectedIndexChanged += (_, _) => UpdateDetails();
        _gameList.Resize += (_, _) => ResizeListColumns();

        _details = new DetailsView { Dock = DockStyle.Fill };
        _details.PrimaryActionRequested += (_, _) => OnPrimaryAction();
        _details.OpenFolderRequested += (_, _) => OpenFolderForSelected();
        _details.UninstallRequested += (_, _) => UninstallSelected();

        _split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            FixedPanel = FixedPanel.Panel2,
            SplitterWidth = 1,
            BackColor = Theme.Border,
        };
        _split.Panel1.BackColor = Theme.Surface;
        _split.Panel2.BackColor = Theme.Surface;
        _split.Panel1.Controls.Add(_gameList);
        _split.Panel2.Controls.Add(_details);

        Panel mainHost = new()
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Window,
            Padding = new Padding(18, 16, 18, 12),
        };
        mainHost.Controls.Add(_split);

        _statusLabel = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Theme.Muted,
            Font = Theme.Ui(8.75F),
            UseMnemonic = false,
            AutoEllipsis = true,
        };
        _summaryLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = Theme.Muted,
            Font = Theme.Ui(8.75F),
            UseMnemonic = false,
            Margin = new Padding(12, 0, 0, 0),
        };
        TableLayoutPanel footer = new()
        {
            Dock = DockStyle.Fill,
            Height = 34,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.Surface,
            Padding = new Padding(18, 4, 18, 4),
            Margin = new Padding(0),
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(_statusLabel, 0, 0);
        footer.Controls.Add(_summaryLabel, 1, 0);

        Label title = new()
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            Text = "SteamLanBridge",
            Font = Theme.Ui(14F, FontStyle.Bold),
            ForeColor = Theme.Text,
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false,
        };
        TableLayoutPanel header = new()
        {
            Dock = DockStyle.Fill,
            Height = 60,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Theme.Surface,
            Padding = new Padding(18, 10, 18, 10),
            Margin = new Padding(0),
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.Dock = DockStyle.Fill;
        header.Controls.Add(title, 0, 0);
        header.Controls.Add(_scanButton, 1, 0);
        header.Controls.Add(_addButton, 2, 0);

        Panel headerRule = new() { Dock = DockStyle.Fill, Height = 1, BackColor = Theme.Border, Margin = new Padding(0) };
        Panel footerRule = new() { Dock = DockStyle.Fill, Height = 1, BackColor = Theme.Border, Margin = new Padding(0) };

        TableLayoutPanel root = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = Theme.Window,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(header, 0, 0);
        root.Controls.Add(headerRule, 0, 1);
        root.Controls.Add(mainHost, 0, 2);
        root.Controls.Add(footerRule, 0, 3);
        root.Controls.Add(footer, 0, 4);
        Controls.Add(root);
        Diagnostics.Trace("MainForm ctor controls ready");

        _activityTimer = new System.Windows.Forms.Timer { Interval = 700 };
        _activityTimer.Tick += (_, _) => PollBridgeActivity();
        Shown += async (_, _) => await OnShownAsync();
        FormClosed += (_, _) =>
        {
            _activityTimer.Stop();
            _toast.HideToast();
            _toast.Dispose();
        };
    }

    private async Task OnShownAsync()
    {
        Diagnostics.Trace("OnShownAsync enter");
        try
        {
            int splitWidth = _split.ClientSize.Width;
            if (splitWidth > 800)
            {
                _split.SplitterDistance = Math.Max(480, splitWidth - 360);
                _split.Panel1MinSize = 480;
                _split.Panel2MinSize = 300;
            }
            Diagnostics.Trace("splitter set " + _split.SplitterDistance);
        }
        catch (InvalidOperationException)
        {
            Diagnostics.Trace("splitter set failed");
        }

        LoadState();
        Diagnostics.Trace("state loaded");
        RefreshList();
        ResizeListColumns();
        _activityTimer.Start();
        Diagnostics.Trace("list refreshed");
        await ScanSteamAsync();
        Diagnostics.Trace("OnShownAsync done");
    }

    private void LoadState()
    {
        _state = _store.Load(out string? error);
        if (error is not null)
        {
            _statusLabel.Text = "无法读取上次的游戏库，已从空列表开始。";
        }
        bool changed = false;
        foreach (GameEntry game in _state.Games)
        {
            if (game.IsInstalled && !Directory.Exists(game.InstallDir))
            {
                game.InstallDir = null;
                game.InstalledAtUtc = null;
                game.InstallArch = null;
                changed = true;
            }
        }
        SteamLocalMetadata.RefreshStateNames(_state);
        if (changed) SaveState();
    }

    private void SaveState()
    {
        try
        {
            _store.Save(_state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError("无法保存游戏库", ex.Message);
        }
    }

    private async Task ScanSteamAsync()
    {
        if (_scanning) return;
        _scanning = true;
        _scanButton.Enabled = false;
        _statusLabel.Text = "正在扫描 Steam 游戏…";
        Diagnostics.Trace("ScanSteamAsync begin");
        try
        {
            SteamScanResult result = await Task.Run(() => _scanner.ScanAll());
            Diagnostics.Trace("ScanSteamAsync scan returned; disposed=" + IsDisposed);
            if (IsDisposed) return;
            GameLibrary.MergeSteam(_state, result.Games, _engineDetector);
            SaveState();
            RefreshList();
            if (result.SteamRoot is null)
            {
                _statusLabel.Text = "未找到 Steam。可使用“添加游戏…”选择可执行文件。";
            }
            else if (result.Games.Count == 0)
            {
                _statusLabel.Text = "没有找到可扫描的 Steam 游戏。可使用“添加游戏…”选择可执行文件。";
            }
            else
            {
                _statusLabel.Text = $"已从 Steam 读取 {result.Games.Count} 个游戏。";
            }
            Diagnostics.Trace("ScanSteamAsync updated UI");
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _statusLabel.Text = "扫描 Steam 游戏失败。";
                ShowError("扫描 Steam 游戏失败", ex.Message);
            }
        }
        finally
        {
            _scanning = false;
            if (!IsDisposed) _scanButton.Enabled = true;
            Diagnostics.Trace("ScanSteamAsync finally");
        }
    }

    private void AddGameFromDialog()
    {
        using OpenFileDialog dialog = new()
        {
            Title = "选择游戏可执行文件",
            Filter = "Windows 可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            RestoreDirectory = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        string path = dialog.FileName;
        GameBitness bitness = PeInspector.Inspect(path);
        if (bitness == GameBitness.Unknown)
        {
            ShowError("无法识别可执行文件", "请选择游戏的 .exe 主程序。");
            return;
        }

        GameEntry game = GameLibrary.AddManual(_state, path, _engineDetector, out bool alreadyExists);
        SaveState();
        RefreshList(game);
        if (alreadyExists)
        {
            _statusLabel.Text = "已在游戏库中，已选中该游戏。";
        }
        else if (!game.CanInstall)
        {
            _statusLabel.Text = "已添加游戏；当前模组仅支持 x64 / Win32。";
        }
        else
        {
            _statusLabel.Text = $"已添加 {game.Name}。";
        }
    }

    private void RefreshList(GameEntry? select = null)
    {
        string? selectedId = select?.Id;
        if (selectedId is null && _gameList.SelectedItems.Count > 0 &&
            _gameList.SelectedItems[0].Tag is GameEntry selected)
        {
            selectedId = selected.Id;
        }

        List<GameEntry> sorted = _state.Games
            .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        _gameList.BeginUpdate();
        try
        {
            UpdateGameLogos(sorted);
            _gameList.Items.Clear();
            ListViewItem? toSelect = null;
            foreach (GameEntry game in sorted)
            {
                string status = game.IsInstalled ? "已安装" : !game.IsAvailable ? "文件缺失" : !game.CanInstall ? "不支持" : "未安装";
                ListViewItem item = new(new[]
                {
                    game.Name,
                    game.BitnessLabel,
                    game.EngineLabel,
                    status,
                    game.ExecutablePath,
                })
                {
                    Tag = game,
                    ToolTipText = game.ExecutablePath,
                    ImageIndex = _logoImageIndexes.TryGetValue(game.Id, out int logoIndex) ? logoIndex : -1,
                };
                _gameList.Items.Add(item);
                if (game.Id == selectedId) toSelect = item;
            }
            if (toSelect is not null)
            {
                toSelect.Selected = true;
                toSelect.EnsureVisible();
            }
            else if (_gameList.Items.Count > 0)
            {
                _gameList.Items[0].Selected = true;
            }
        }
        finally
        {
            _gameList.EndUpdate();
        }
        UpdateDetails();
        UpdateSummary();
    }

    private void UpdateGameLogos(IReadOnlyList<GameEntry> games)
    {
        _logoImageIndexes.Clear();
        _gameLogoList.Images.Clear();
        string? steamRoot = SteamScanner.FindSteamRoot();
        foreach (GameEntry game in games)
        {
            Image? logo = GameLogoService.CreateLogoImage(steamRoot, game.SteamAppId, game.ExecutablePath);
            if (logo is null) continue;
            _logoImageIndexes[game.Id] = _gameLogoList.Images.Count;
            _gameLogoList.Images.Add(logo);
        }
    }

    private void ResizeListColumns()
    {
        int width = _gameList.ClientSize.Width;
        if (width <= 0) return;
        int fixedWidth = _gameList.Columns[1].Width + _gameList.Columns[2].Width + _gameList.Columns[3].Width;
        int remaining = Math.Max(300, width - fixedWidth);
        int nameWidth = Math.Clamp((int)(remaining * 0.44), 180, 340);
        int pathWidth = Math.Max(100, remaining - nameWidth);
        _gameList.Columns[0].Width = nameWidth;
        _gameList.Columns[4].Width = pathWidth;
    }

    private GameEntry? SelectedGame =>
        _gameList.SelectedItems.Count > 0 ? _gameList.SelectedItems[0].Tag as GameEntry : null;

    private void UpdateDetails()
    {
        _details.ShowGame(SelectedGame);
    }

    private void UpdateSummary()
    {
        int installed = _state.Games.Count(game => game.IsInstalled);
        _summaryLabel.Text = $"{_state.Games.Count} 个游戏  ·  已安装 {installed} 个";
    }

    private void PollBridgeActivity()
    {
        foreach (GameEntry game in _state.Games)
        {
            if (!game.IsInstalled || !Directory.Exists(game.InstallDir)) continue;
            string statusPath = Path.Combine(game.InstallDir!, "slb_status.txt");
            BridgeActivitySnapshot activity = BridgeStatusReader.Read(statusPath);
            bool processRunning = false;
            if (activity.Pid > 0)
            {
                try
                {
                    using Process process = Process.GetProcessById(activity.Pid);
                    processRunning = !process.HasExited;
                }
                catch (ArgumentException)
                {
                    processRunning = false;
                }
                catch (InvalidOperationException)
                {
                    processRunning = false;
                }
            }
            bool wasActive = _activeStates.TryGetValue(game.Id, out bool previous) && previous;
            bool active = activity.IsActive && processRunning;
            _activeStates[game.Id] = active;
            if (active && !wasActive)
            {
                _toast.ShowMessage(this, "已接管联机转发", $"{game.Name} 正在通过直连桥传输（{activity.Describe()}）。");
            }
        }
    }

    private void OnPrimaryAction()
    {
        GameEntry? game = SelectedGame;
        if (game is null) return;
        if (game.IsInstalled) LaunchSelected();
        else InstallSelected();
    }

    private void InstallSelected()
    {
        GameEntry? game = SelectedGame;
        if (game is null) return;
        try
        {
            ModInstaller.Install(game, AppPaths.PayloadRoot, AppPaths.InstallsRoot);
            SaveState();
            RefreshList(game);
            _statusLabel.Text = $"已安装 {game.Name} 的模组，已启用自动注入；可直接从 Steam 或桌面启动。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError("安装失败", ex.Message);
        }
    }

    private void LaunchSelected()
    {
        GameEntry? game = SelectedGame;
        if (game is null) return;
        try
        {
            ModInstaller.PrepareRuntimeConfig(game);
            ModInstaller.Launch(game);
            _activeStates.Remove(game.Id);
            _statusLabel.Text = $"已通过模组启动 {game.Name}，等待模组加载。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowError("无法启动游戏", ex.Message);
        }
    }

    private void OpenFolderForSelected()
    {
        GameEntry? game = SelectedGame;
        if (game is null) return;
        try
        {
            ModInstaller.OpenInstallFolder(game);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowError("无法打开安装目录", ex.Message);
        }
    }

    private void UninstallSelected()
    {
        GameEntry? game = SelectedGame;
        if (game is null || !game.IsInstalled) return;
        DialogResult confirmation = MessageBox.Show(
            this,
            $"卸载“{game.Name}”的模组？\n\n将删除安装目录中的模组、配置和状态文件；游戏本体不受影响。",
            "卸载模组",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (confirmation != DialogResult.Yes) return;

        try
        {
            ModInstaller.Uninstall(game, AppPaths.InstallsRoot);
            _activeStates.Remove(game.Id);
            SaveState();
            RefreshList(game);
            _statusLabel.Text = $"已卸载 {game.Name} 的模组。游戏文件未改动。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError("卸载失败", ex.Message);
        }
    }

    private static Button CreateToolbarButton(string text)
    {
        Button button = new()
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, 34),
            Padding = new Padding(12, 0, 12, 0),
            Margin = new Padding(8, 0, 0, 0),
            Anchor = AnchorStyles.None,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.Ui(9.25F),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TabStop = true,
            AccessibleName = text,
        };
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Theme.Border;
        button.FlatAppearance.MouseOverBackColor = Theme.Hover;
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(225, 229, 235);
        return button;
    }

    private void ShowError(string title, string message)
    {
        MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
