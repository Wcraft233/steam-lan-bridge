using System.Diagnostics;

namespace SteamLanBridge.Gui;

public sealed class MainForm : Form
{
    private readonly StateStore _store = new();
    private readonly SteamScanner _scanner = new();
    private readonly EngineDetector _engineDetector = new();
    private readonly Button _scanButton;
    private readonly Button _addButton;
    private readonly SearchBox _searchBox;
    private readonly Button _sortDirectionButton;
    private readonly ComboBox _groupComboBox;
    private readonly ToolTip _toolTip = new();
    private readonly ListView _gameList;
    private readonly ImageList _gameIconList;
    private readonly DetailsView _details;
    private readonly SplitContainer _split;
    private readonly Label _statusLabel;
    private readonly ToastForm _toast = new();
    private readonly System.Windows.Forms.Timer _activityTimer;
    private readonly Dictionary<string, bool> _activeStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _iconImageIndexes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Image> _rowIconImages = new(StringComparer.Ordinal);
    private readonly Dictionary<int, RowHitLayout> _rowLayouts = new();
    private readonly ContextMenuStrip _gameContextMenu;
    private readonly ToolStripMenuItem _openFileLocationItem;
    private GuiState _state = new();
    private bool _scanning;
    private bool _sortDescending;
    private string _sortDirectionImageKey = string.Empty;
    private bool _initialWindowLayoutApplied;
    private string? _hoverTipKey;

    private sealed record EnumOption<T>(T Value, string Text)
    {
        public override string ToString() => Text;
    }

    private readonly record struct RowHitLayout(
        Rectangle GameIcon,
        Rectangle Name,
        Rectangle SourceIcon,
        Rectangle EngineIcon);

    public MainForm()
    {
        Diagnostics.Trace("MainForm ctor start");
        Text = "SteamLanBridge";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1120, 700);
        MinimumSize = new Size(920, 560);
        BackColor = Theme.Window;
        Font = Theme.Ui(9.25F);

        _scanButton = CreateToolbarButton("扫描 Steam");
        _addButton = CreateToolbarButton("添加游戏");
        _scanButton.Margin = new Padding(0, 0, 8, 0);
        _addButton.Margin = new Padding(0, 0, 12, 0);
        _scanButton.Click += async (_, _) => await ScanSteamAsync();
        _addButton.Click += (_, _) => AddGameFromDialog();

        _searchBox = new SearchBox
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 8, 0),
        };
        _sortDirectionButton = CreateToolbarButton(string.Empty);
        _sortDirectionButton.AutoSize = false;
        _sortDirectionButton.Size = new Size(34, 30);
        _sortDirectionButton.MinimumSize = new Size(34, 30);
        _sortDirectionButton.Padding = new Padding(0);
        _sortDirectionButton.Margin = new Padding(0, 0, 6, 0);
        _sortDirectionButton.AccessibleName = "升序";
        _groupComboBox = CreateToolComboBox<GameGroupField>("分组方式", 116);
        _groupComboBox.Items.AddRange(new object[]
        {
            new EnumOption<GameGroupField>(GameGroupField.None, "不分组"),
            new EnumOption<GameGroupField>(GameGroupField.InstallStatus, "按状态分组"),
            new EnumOption<GameGroupField>(GameGroupField.Source, "按来源分组"),
            new EnumOption<GameGroupField>(GameGroupField.Engine, "按引擎分组"),
        });
        _groupComboBox.SelectedIndex = 1;
        _openFileLocationItem = new ToolStripMenuItem("打开文件位置");
        _openFileLocationItem.Click += (_, _) => OpenFileLocationForSelected();
        _gameContextMenu = new ContextMenuStrip();
        _gameContextMenu.Items.Add(_openFileLocationItem);
        _toolTip.SetToolTip(_searchBox, "搜索名称、AppID、路径、引擎或加载器");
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
            ShowItemToolTips = false,
            OwnerDraw = true,
            UseCompatibleStateImageBehavior = false,
            SmallImageList = _gameIconList,
            AccessibleName = "游戏列表",
        };
        _gameList.Columns.Add("游戏", 320);
        _gameList.SelectedIndexChanged += (_, _) => UpdateDetails();
        _gameList.ColumnClick += (_, _) => SortByColumn();
        _gameList.DrawColumnHeader += (_, e) => e.DrawDefault = true;
        _gameList.DrawSubItem += DrawGameSubItem;
        _gameList.Resize += (_, _) => ResizeListColumns();
        _gameList.MouseMove += OnGameListMouseMove;
        _gameList.MouseLeave += (_, _) => HideRowToolTip();
        _gameList.MouseUp += OnGameListMouseUp;
        _searchBox.TextChanged += (_, _) => RefreshList();
        _sortDirectionButton.Click += (_, _) =>
        {
            _sortDescending = !_sortDescending;
            RefreshList();
        };
        _groupComboBox.SelectedIndexChanged += (_, _) => RefreshList();

        TableLayoutPanel topBar = new()
        {
            Dock = DockStyle.Top,
            Height = 46,
            ColumnCount = 5,
            RowCount = 1,
            BackColor = Theme.Window,
            Padding = new Padding(0, 6, 0, 6),
            Margin = new Padding(0),
        };
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.Controls.Add(_scanButton, 0, 0);
        topBar.Controls.Add(_addButton, 1, 0);
        topBar.Controls.Add(_searchBox, 2, 0);
        topBar.Controls.Add(_sortDirectionButton, 3, 0);
        topBar.Controls.Add(_groupComboBox, 4, 0);

        Panel listHost = new() { Dock = DockStyle.Fill, BackColor = Theme.Surface };
        listHost.Controls.Add(_gameList);

        _details = new DetailsView { Dock = DockStyle.Fill };
        _details.PrimaryActionRequested += (_, _) => OnPrimaryAction();
        _details.UpgradeRequested += (_, _) => UpgradeSelected();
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
            Padding = new Padding(18, 10, 18, 8),
        };
        mainHost.Controls.Add(_split);
        mainHost.Controls.Add(topBar);

        _statusLabel = new Label { Visible = false };
        Controls.Add(mainHost);
        Scale(new SizeF(0.75F, 0.75F));
        MinimumSize = new Size(690, 420);
        UpdateToolbarIcons();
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
            _gameContextMenu.Dispose();
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_initialWindowLayoutApplied) return;
        _initialWindowLayoutApplied = true;

        // AutoScaleMode.Dpi can run before the handle (and therefore the real
        // monitor DPI) exists in a hand-written form constructor. Re-apply it
        // once the handle has the final DPI, then use the reference window
        // size of 850x480 device-independent pixels.
        PerformAutoScale();
        int width = (int)Math.Round(850.0 * DeviceDpi / 96.0);
        int height = (int)Math.Round(480.0 * DeviceDpi / 96.0);
        Size = new Size(width, height);
        MinimumSize = Size;
        UpdateToolbarIcons();
    }

    private async Task OnShownAsync()
    {
        Diagnostics.Trace("OnShownAsync enter");
        ReloadGameIcons();
        try
        {
            int splitWidth = _split.ClientSize.Width;
            if (splitWidth > DpiScale.For(this, 800))
            {
                _split.SplitterDistance = Math.Max(DpiScale.For(this, 480), splitWidth - DpiScale.For(this, 360));
                _split.Panel1MinSize = DpiScale.For(this, 480);
                _split.Panel2MinSize = DpiScale.For(this, 300);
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
        Control? toolbarHost = _scanButton.Parent;
        Diagnostics.Trace(
            $"toolbar host={toolbarHost?.GetType().Name} hostBounds={toolbarHost?.Bounds} hostVisible={toolbarHost?.Visible} " +
            $"scan={_scanButton.Bounds} scanVisible={_scanButton.Visible} add={_addButton.Bounds} addVisible={_addButton.Visible} " +
            $"search={_searchBox.Bounds} searchVisible={_searchBox.Visible} sort={_sortDirectionButton.Bounds} sortVisible={_sortDirectionButton.Visible} " +
            $"group={_groupComboBox.Bounds} groupVisible={_groupComboBox.Visible}");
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
            GameSortField.Name,
            _sortDescending);
        UpdateGameIcons(_state.Games);
        _rowLayouts.Clear();
        HideRowToolTip();
        _gameList.BeginUpdate();
        try
        {
            _gameList.Items.Clear();
            _gameList.Groups.Clear();
            Dictionary<string, ListViewGroup> groups = new(StringComparer.CurrentCultureIgnoreCase);
            if (SelectedGroup == GameGroupField.InstallStatus)
            {
                foreach (string name in new[] { "已安装", "有更新", "未安装" })
                {
                    ListViewGroup group = new(name, name);
                    groups.Add(name, group);
                    _gameList.Groups.Add(group);
                }
            }
            ListViewItem? toSelect = null;
            foreach (GameEntry game in sorted)
            {
                ListViewItem item = new(game.Name)
                {
                    Tag = game,
                    ImageIndex = _iconImageIndexes.TryGetValue(game.Id, out int iconIndex) ? iconIndex : -1,
                };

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
    }

    private void UpdateGameIcons(IReadOnlyList<GameEntry> games)
    {
        string? steamRoot = SteamScanner.FindSteamRoot();
        foreach (GameEntry game in games)
        {
            if (_iconImageIndexes.ContainsKey(game.Id)) continue;
            Image? icon = GameIconService.CreateIconImage(
                steamRoot,
                game.SteamAppId,
                game.ExecutablePath,
                DpiScale.For(this, GameIconService.IconWidth));
            if (icon is null) continue;
            _iconImageIndexes[game.Id] = _gameIconList.Images.Count;
            _gameIconList.Images.Add(icon);
        }
    }

    private void DrawGameSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (e.Item?.Tag is not GameEntry game)
        {
            e.DrawDefault = true;
            return;
        }

        Rectangle bounds = e.Bounds;
        Color background = e.Item.Selected
            ? Theme.Selection
            : e.ItemIndex % 2 == 0
                ? Theme.Surface
                : Theme.RowAlternate;
        using (SolidBrush brush = new(background)) e.Graphics.FillRectangle(brush, bounds);
        int D(int value) => DpiScale.For(this, value);
        int x = bounds.Left + D(4);
        Rectangle gameIconBounds = Rectangle.Empty;
        if (e.Item.ImageIndex >= 0 && e.Item.ImageIndex < _gameIconList.Images.Count)
        {
            Image gameIcon = _gameIconList.Images[e.Item.ImageIndex];
            Rectangle target = new(x, bounds.Top + (bounds.Height - gameIcon.Height) / 2, gameIcon.Width, gameIcon.Height);
            e.Graphics.DrawImage(gameIcon, target);
            gameIconBounds = target;
            x += gameIcon.Width + D(4);
        }

        string engineIconName = GameLibraryQuery.EngineIconName(game.EngineName);
        int trailingWidth = D(20) + (engineIconName.Length > 0 ? D(20) : 0);
        int nameWidth = Math.Max(0, Math.Min(
            TextRenderer.MeasureText(game.Name, e.Item.Font).Width,
            bounds.Right - x - trailingWidth - D(4)));
        Color textColor = e.Item.Selected ? Theme.SelectionText : Theme.Text;
        Rectangle nameBounds = new(x, bounds.Top, nameWidth, bounds.Height);
        if (nameWidth > 0)
        {
            TextRenderer.DrawText(
                e.Graphics,
                game.Name,
                e.Item.Font,
                new Rectangle(x, bounds.Top, nameWidth, bounds.Height),
                textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        x += nameWidth + D(4);

        int iconSize = D(16);
        int iconTop = bounds.Top + (bounds.Height - iconSize) / 2;
        Rectangle sourceIconBounds = new(x, iconTop, iconSize, iconSize);
        DrawRowIcon(e.Graphics, GameLibraryQuery.SourceIconName(game.Source), x, bounds);
        x += D(20);
        Rectangle engineIconBounds = Rectangle.Empty;
        if (engineIconName.Length > 0)
        {
            engineIconBounds = new Rectangle(x, iconTop, iconSize, iconSize);
            DrawRowIcon(e.Graphics, engineIconName, x, bounds);
        }
        _rowLayouts[e.ItemIndex] = new RowHitLayout(gameIconBounds, nameBounds, sourceIconBounds, engineIconBounds);
    }

    private void DrawRowIcon(Graphics graphics, string name, int x, Rectangle bounds)
    {
        if (!_rowIconImages.TryGetValue(name, out Image? icon))
        {
            icon = UiIcons.Load(name, DpiScale.For(this, 16));
            _rowIconImages.Add(name, icon);
        }
        Rectangle target = new(x, bounds.Top + (bounds.Height - icon.Height) / 2, icon.Width, icon.Height);
        graphics.DrawImage(icon, target);
    }

    private void OnGameListMouseMove(object? sender, MouseEventArgs e)
    {
        ListViewHitTestInfo hit = _gameList.HitTest(e.Location);
        if (hit.Item?.Tag is not GameEntry game || !_rowLayouts.TryGetValue(hit.Item.Index, out RowHitLayout layout))
        {
            HideRowToolTip();
            return;
        }

        string key;
        string text;
        if (!layout.GameIcon.IsEmpty && layout.GameIcon.Contains(e.Location))
        {
            key = "game:" + game.Id;
            text = "游戏图标";
        }
        else if (layout.Name.Contains(e.Location))
        {
            key = "name:" + game.Id;
            text = $"{game.Name}\n{game.ExecutablePath}";
        }
        else if (layout.SourceIcon.Contains(e.Location))
        {
            key = "source:" + game.Id;
            text = $"来源：{GameLibraryQuery.SourceLabel(game.Source)}";
        }
        else if (!layout.EngineIcon.IsEmpty && layout.EngineIcon.Contains(e.Location))
        {
            key = "engine:" + game.Id;
            text = $"引擎：{game.EngineLabel}";
        }
        else
        {
            HideRowToolTip();
            return;
        }

        if (key == _hoverTipKey) return;
        _hoverTipKey = key;
        _toolTip.Show(text, _gameList, e.X + DpiScale.For(this, 14), e.Y + DpiScale.For(this, 20), 20000);
    }

    private void HideRowToolTip()
    {
        if (_hoverTipKey is null) return;
        _hoverTipKey = null;
        _toolTip.Hide(_gameList);
    }

    private void OnGameListMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right) return;
        ListViewHitTestInfo hit = _gameList.HitTest(e.Location);
        if (hit.Item?.Tag is not GameEntry game) return;
        if (!hit.Item.Selected)
        {
            _gameList.SelectedItems.Clear();
            hit.Item.Selected = true;
        }
        hit.Item.Focused = true;
        _openFileLocationItem.Enabled = File.Exists(game.ExecutablePath);
        HideRowToolTip();
        _gameContextMenu.Show(_gameList, e.Location);
    }

    private void ReloadGameIcons()
    {
        _iconImageIndexes.Clear();
        _gameIconList.Images.Clear();
        foreach (Image icon in _rowIconImages.Values) icon.Dispose();
        _rowIconImages.Clear();
        int size = DpiScale.For(this, GameIconService.IconWidth);
        _gameIconList.ImageSize = new Size(size, size);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_gameList is null || _gameIconList is null || _details is null) return;
        ReloadGameIcons();
        UpdateToolbarIcons();
        ResizeListColumns();
        RefreshList();
    }

    private void ResizeListColumns()
    {
        int width = _gameList.ClientSize.Width;
        if (width <= 0) return;
        _gameList.Columns[0].Width = Math.Max(DpiScale.For(this, 160), width);
    }

    private GameGroupField SelectedGroup =>
        (_groupComboBox.SelectedItem as EnumOption<GameGroupField>)?.Value ?? GameGroupField.InstallStatus;

    private void SortByColumn()
    {
        _sortDescending = !_sortDescending;
        RefreshList();
    }

    private void UpdateSortHeaders()
    {
        _gameList.Columns[0].Text = "游戏";
        string iconName = _sortDescending ? "arrow_downward" : "arrow_upward";
        string imageKey = $"{iconName}:{DeviceDpi}";
        if (imageKey != _sortDirectionImageKey)
        {
            SetButtonImage(_sortDirectionButton, iconName);
            _sortDirectionImageKey = imageKey;
        }
        _sortDirectionButton.AccessibleName = _sortDescending ? "降序" : "升序";
    }

    private void UpdateToolbarIcons()
    {
        SetButtonImage(_scanButton, "refresh");
        SetButtonImage(_addButton, "add");
        _sortDirectionImageKey = string.Empty;
    }

    private static void SetButtonImage(Button button, string iconName)
    {
        Image? previous = button.Image;
        button.Image = UiIcons.Load(iconName, DpiScale.For(button, 18));
        previous?.Dispose();
    }

    private GameEntry? SelectedGame =>
        _gameList.SelectedItems.Count > 0 ? _gameList.SelectedItems[0].Tag as GameEntry : null;

    private void UpdateDetails()
    {
        _details.ShowGame(SelectedGame);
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

    private void InstallSelected() => InstallOrUpgradeSelected(upgrade: false);

    private void UpgradeSelected() => InstallOrUpgradeSelected(upgrade: true);

    private void InstallOrUpgradeSelected(bool upgrade)
    {
        GameEntry? game = SelectedGame;
        if (game is null || (upgrade && !game.IsInstalled)) return;
        try
        {
            ModInstaller.Install(game, AppPaths.PayloadRoot, AppPaths.InstallsRoot);
            SaveState();
            RefreshList(game);
            _statusLabel.Text = upgrade
                ? $"已将 {game.Name} 的模组升级到 v{ModVersioning.Current}。"
                : $"已安装 {game.Name} 的模组，已启用自动注入；可直接从 Steam 或桌面启动。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(upgrade ? "升级失败" : "安装失败", ex.Message);
        }
    }

    private void LaunchSelected()
    {
        GameEntry? game = SelectedGame;
        if (game is null) return;
        try
        {
            ModInstaller.PrepareRuntimeConfig(game);
            bool throughSteam = game.Source == GameSource.Steam && !string.IsNullOrWhiteSpace(game.SteamAppId);
            if (throughSteam)
            {
                if (!(ModInstaller.IsAutoInjectReady(game) || ModInstaller.IsLoaderFormReady(game)))
                {
                    throw new InvalidOperationException("自动注入文件缺失，请重新安装或升级模组。");
                }
                ProcessStartInfo steamStart = new($"steam://rungameid/{Uri.EscapeDataString(game.SteamAppId!)}")
                {
                    UseShellExecute = true,
                };
                if (Process.Start(steamStart) is null) throw new InvalidOperationException("无法请求 Steam 启动游戏。");
            }
            else
            {
                ModInstaller.Launch(game);
            }
            _activeStates.Remove(game.Id);
            _statusLabel.Text = throughSteam
                ? $"已请求 Steam 启动 {game.Name}，等待模组加载。"
                : $"已通过模组启动 {game.Name}，等待模组加载。";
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

    private void OpenFileLocationForSelected()
    {
        GameEntry? game = SelectedGame;
        if (game is null || !File.Exists(game.ExecutablePath)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{game.ExecutablePath}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowError("无法打开文件位置", ex.Message);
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
            TextImageRelation = TextImageRelation.ImageBeforeText,
            ImageAlign = ContentAlignment.MiddleLeft,
            TextAlign = ContentAlignment.MiddleLeft,
            TabStop = true,
            AccessibleName = text,
        };
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Theme.Border;
        button.FlatAppearance.MouseOverBackColor = Theme.Hover;
        button.FlatAppearance.MouseDownBackColor = Theme.Pressed;
        return button;
    }

    private void ShowError(string title, string message)
    {
        MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
