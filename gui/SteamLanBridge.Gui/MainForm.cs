using System.Diagnostics;

namespace SteamLanBridge.Gui;

public sealed class MainForm : Form
{
    private readonly StateStore _store = new();
    private readonly SteamScanner _scanner = new();
    private readonly EngineDetector _engineDetector = new();
    private readonly Button _scanButton;
    private readonly Button _addButton;
    private readonly TextBox _searchBox;
    private readonly ComboBox _sortComboBox;
    private readonly Button _sortDirectionButton;
    private readonly ComboBox _groupComboBox;
    private readonly ToolTip _toolTip = new();
    private readonly ListView _gameList;
    private readonly ImageList _gameIconList;
    private readonly DetailsView _details;
    private readonly SplitContainer _split;
    private readonly Label _statusLabel;
    private readonly Label _summaryLabel;
    private readonly ToastForm _toast = new();
    private readonly System.Windows.Forms.Timer _activityTimer;
    private readonly Dictionary<string, bool> _activeStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _iconImageIndexes = new(StringComparer.Ordinal);
    private GuiState _state = new();
    private bool _scanning;
    private bool _sortDescending;

    private sealed record EnumOption<T>(T Value, string Text)
    {
        public override string ToString() => Text;
    }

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

        _scanButton = CreateToolbarButton("↻  扫描 Steam");
        _addButton = CreateToolbarButton("＋  添加游戏");
        _scanButton.Click += async (_, _) => await ScanSteamAsync();
        _addButton.Click += (_, _) => AddGameFromDialog();

        _searchBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "搜索游戏、AppID 或路径…",
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.Ui(9.25F),
            Margin = new Padding(0, 4, 6, 4),
            AccessibleName = "搜索游戏",
        };
        _sortComboBox = CreateToolComboBox<GameSortField>("排序方式", 94);
        _sortComboBox.Items.AddRange(new object[]
        {
            new EnumOption<GameSortField>(GameSortField.Name, "按名称"),
            new EnumOption<GameSortField>(GameSortField.InstallStatus, "按状态"),
            new EnumOption<GameSortField>(GameSortField.Source, "按来源"),
            new EnumOption<GameSortField>(GameSortField.Engine, "按引擎"),
        });
        _sortComboBox.SelectedIndex = 0;
        _sortDirectionButton = CreateToolbarButton("↑");
        _sortDirectionButton.AutoSize = false;
        _sortDirectionButton.Size = new Size(34, 30);
        _sortDirectionButton.MinimumSize = new Size(34, 30);
        _sortDirectionButton.Padding = new Padding(0);
        _sortDirectionButton.Margin = new Padding(4, 0, 6, 0);
        _sortDirectionButton.AccessibleName = "升序";
        _groupComboBox = CreateToolComboBox<GameGroupField>("分组方式", 100);
        _groupComboBox.Items.AddRange(new object[]
        {
            new EnumOption<GameGroupField>(GameGroupField.None, "不分组"),
            new EnumOption<GameGroupField>(GameGroupField.InstallStatus, "按状态分组"),
            new EnumOption<GameGroupField>(GameGroupField.Source, "按来源分组"),
            new EnumOption<GameGroupField>(GameGroupField.Engine, "按引擎分组"),
        });
        _groupComboBox.SelectedIndex = 0;
        _toolTip.SetToolTip(_searchBox, "搜索名称、AppID、路径、引擎或加载器");
        _toolTip.SetToolTip(_sortComboBox, "选择排序字段");
        _toolTip.SetToolTip(_sortDirectionButton, "切换升序和降序");
        _toolTip.SetToolTip(_groupComboBox, "选择分组方式");

        _gameIconList = new ImageList
        {
            ImageSize = new Size(GameIconService.IconWidth, GameIconService.IconHeight),
            ColorDepth = ColorDepth.Depth32Bit,
        };

        _gameList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            HeaderStyle = ColumnHeaderStyle.Clickable,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.Ui(9.25F),
            ShowGroups = true,
            ShowItemToolTips = true,
            UseCompatibleStateImageBehavior = false,
            SmallImageList = _gameIconList,
            AccessibleName = "游戏列表",
        };
        _gameList.Columns.Add("游戏", 320);
        _gameList.Columns.Add("状态", 52);
        _gameList.SelectedIndexChanged += (_, _) => UpdateDetails();
        _gameList.ColumnClick += (_, e) => SortByColumn(e.Column);
        _gameList.Resize += (_, _) => ResizeListColumns();
        _searchBox.TextChanged += (_, _) => RefreshList();
        _sortComboBox.SelectedIndexChanged += (_, _) =>
        {
            _sortDescending = false;
            RefreshList();
        };
        _sortDirectionButton.Click += (_, _) =>
        {
            _sortDescending = !_sortDescending;
            RefreshList();
        };
        _groupComboBox.SelectedIndexChanged += (_, _) => RefreshList();

        TableLayoutPanel listTools = new()
        {
            Dock = DockStyle.Top,
            Height = 46,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = Theme.Surface,
            Padding = new Padding(10, 6, 10, 6),
            Margin = new Padding(0),
        };
        listTools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        listTools.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        listTools.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        listTools.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        listTools.Controls.Add(_searchBox, 0, 0);
        listTools.Controls.Add(_sortComboBox, 1, 0);
        listTools.Controls.Add(_sortDirectionButton, 2, 0);
        listTools.Controls.Add(_groupComboBox, 3, 0);

        Panel listHost = new() { Dock = DockStyle.Fill, BackColor = Theme.Surface };
        listHost.Controls.Add(_gameList);
        listHost.Controls.Add(listTools);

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
        _split.Panel1.Controls.Add(listHost);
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
            _toolTip.Dispose();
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

        List<GameEntry> sorted = GameLibraryQuery.Apply(
            _state.Games,
            _searchBox.Text,
            SelectedSort,
            _sortDescending);
        UpdateGameIcons(_state.Games);
        _gameList.BeginUpdate();
        try
        {
            _gameList.Items.Clear();
            _gameList.Groups.Clear();
            Dictionary<string, ListViewGroup> groups = new(StringComparer.CurrentCultureIgnoreCase);
            ListViewItem? toSelect = null;
            foreach (GameEntry game in sorted)
            {
                ListViewItem item = new(game.Name)
                {
                    Tag = game,
                    ToolTipText = $"{GameLibraryQuery.StatusLabel(game)} · {game.BitnessLabel} · {game.EngineLabel}\n{game.ExecutablePath}",
                    ImageIndex = _iconImageIndexes.TryGetValue(game.Id, out int iconIndex) ? iconIndex : -1,
                    UseItemStyleForSubItems = false,
                };
                item.SubItems.Add(GameLibraryQuery.StatusIcon(game));
                item.SubItems[1].ForeColor = game.IsInstalled
                    ? Color.FromArgb(32, 125, 74)
                    : !game.IsAvailable || !game.CanInstall
                        ? Theme.Danger
                        : Theme.Muted;

                if (SelectedGroup != GameGroupField.None)
                {
                    string groupName = GameLibraryQuery.GroupName(game, SelectedGroup);
                    if (!groups.TryGetValue(groupName, out ListViewGroup? group))
                    {
                        group = new ListViewGroup(groupName, groupName);
                        groups.Add(groupName, group);
                        _gameList.Groups.Add(group);
                    }
                    item.Group = group;
                }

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
        UpdateSortHeaders();
        UpdateDetails();
        UpdateSummary();
    }

    private void UpdateGameIcons(IReadOnlyList<GameEntry> games)
    {
        string? steamRoot = SteamScanner.FindSteamRoot();
        foreach (GameEntry game in games)
        {
            if (_iconImageIndexes.ContainsKey(game.Id)) continue;
            Image? icon = GameIconService.CreateIconImage(steamRoot, game.SteamAppId, game.ExecutablePath);
            if (icon is null) continue;
            _iconImageIndexes[game.Id] = _gameIconList.Images.Count;
            _gameIconList.Images.Add(icon);
        }
    }

    private void ResizeListColumns()
    {
        int width = _gameList.ClientSize.Width;
        if (width <= 0) return;
        _gameList.Columns[1].Width = 52;
        _gameList.Columns[0].Width = Math.Max(160, width - 52);
    }

    private GameSortField SelectedSort =>
        (_sortComboBox.SelectedItem as EnumOption<GameSortField>)?.Value ?? GameSortField.Name;

    private GameGroupField SelectedGroup =>
        (_groupComboBox.SelectedItem as EnumOption<GameGroupField>)?.Value ?? GameGroupField.None;

    private void SortByColumn(int column)
    {
        GameSortField field = column == 1 ? GameSortField.InstallStatus : GameSortField.Name;
        if (SelectedSort == field)
        {
            _sortDescending = !_sortDescending;
            RefreshList();
            return;
        }
        _sortDescending = false;
        _sortComboBox.SelectedIndex = field == GameSortField.InstallStatus ? 1 : 0;
    }

    private void UpdateSortHeaders()
    {
        string arrow = _sortDescending ? "↓" : "↑";
        _gameList.Columns[0].Text = SelectedSort == GameSortField.Name ? $"游戏 {arrow}" : "游戏";
        _gameList.Columns[1].Text = SelectedSort == GameSortField.InstallStatus ? $"状态 {arrow}" : "状态";
        _sortDirectionButton.Text = arrow;
        _sortDirectionButton.AccessibleName = _sortDescending ? "降序" : "升序";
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
        _summaryLabel.Text = _gameList.Items.Count == _state.Games.Count
            ? $"{_state.Games.Count} 个游戏  ·  已安装 {installed} 个"
            : $"显示 {_gameList.Items.Count} / {_state.Games.Count} 个游戏  ·  已安装 {installed} 个";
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

    private static ComboBox CreateToolComboBox<T>(string accessibleName, int width) => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Flat,
        BackColor = Theme.Surface,
        ForeColor = Theme.Text,
        Font = Theme.Ui(9F),
        Width = width,
        DropDownWidth = Math.Max(width, 132),
        MaxDropDownItems = 8,
        Margin = new Padding(0),
        Anchor = AnchorStyles.Left,
        AccessibleName = accessibleName,
    };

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
