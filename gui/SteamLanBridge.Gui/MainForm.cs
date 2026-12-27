using System.Diagnostics;

namespace SteamLanBridge.Gui;

public sealed partial class MainForm : Form
{
    private readonly StateStore _store = new();
    private readonly SteamScanner _scanner = new();
    private readonly EngineDetector _engineDetector = new();
    private readonly Button _scanButton;
    private readonly Button _addButton;
    private readonly Button _settingsButton;
    private readonly ToolStripMenuItem _contextOptions = new();
    private readonly Panel _library;
    private Control? _settingsPage;
    private ManagerPreferences _preferences;
    private readonly bool _checkOnStartup;
    private readonly CancellationTokenSource _closing = new();
    private readonly SearchBox _searchBox;
    private readonly TableLayoutPanel _toolbar;
    private readonly ToolTip _toolTip = new();
    private readonly ListView _gameList;
    private readonly ImageList _gameIconList;
    private readonly DetailsView _details;
    private readonly SplitContainer _split;
    private readonly Label _statusLabel;
    private readonly ToastForm _toast = new();
    private readonly System.Windows.Forms.Timer _activityTimer;
    private readonly Dictionary<string, (LaunchOptions Options, DateTime Started)> _advancedSessions = new();
    private readonly Dictionary<string, bool> _activeStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _iconImageIndexes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Image?> _rowIconImages = new(StringComparer.Ordinal);
    private readonly Dictionary<int, RowHitLayout> _rowLayouts = new();
    private readonly ContextMenuStrip _gameContextMenu;
    private readonly ToolStripMenuItem _openFileLocationItem;
    private GuiState _state = new();
    private List<GameEntry> _listedGames = new();
    private bool _scanning;
    private bool _initialWindowLayoutApplied;
    private bool _columnResizePending;
    private string? _hoverTipKey;

    private readonly record struct RowHitLayout(
        Rectangle GameIcon,
        Rectangle Name,
        Rectangle SourceIcon,
        Rectangle EngineIcon);

    public MainForm() : this(ManagerPreferences.Load(), true) { }

    internal MainForm(ManagerPreferences preferences, bool checkOnStartup)
    {
        _preferences = preferences;
        _checkOnStartup = checkOnStartup;
        Diagnostics.Trace("MainForm ctor start");
        Text = "SteamLanBridge";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(850, 520);
        BackColor = Theme.Window;
        Font = Theme.Ui(9.25F);

        _scanButton = CreateToolbarButton();
        _addButton = CreateToolbarButton();
        _settingsButton = new GearButton();
        _settingsButton.Click += (_, _) => OpenSettings();
        _contextOptions.Click += (_, _) => GameOptions();
        _scanButton.Click += async (_, _) => await ScanSteamAsync();
        _addButton.Click += (_, _) => AddGameFromDialog();

        _searchBox = new SearchBox
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 8, 0),
        };
        _openFileLocationItem = new ToolStripMenuItem();
        _openFileLocationItem.Click += (_, _) => OpenFileLocationForSelected();
        _gameContextMenu = new ContextMenuStrip();
        _gameContextMenu.Items.Add(_contextOptions);
        _gameContextMenu.Items.Add(_openFileLocationItem);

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
            HeaderStyle = ColumnHeaderStyle.None,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.Ui(9.25F),
            ShowGroups = true,
            ShowItemToolTips = false,
            OwnerDraw = true,
            UseCompatibleStateImageBehavior = false,
            SmallImageList = _gameIconList,
        };
        _gameList.Columns.Add(string.Empty, 320);
        _gameList.SelectedIndexChanged += (_, _) => UpdateDetails();
        _gameList.DrawSubItem += DrawGameSubItem;
        _gameList.ClientSizeChanged += (_, _) => QueueColumnResize();
        _gameList.MouseMove += OnGameListMouseMove;
        _gameList.MouseLeave += (_, _) => HideRowToolTip();
        _gameList.MouseUp += OnGameListMouseUp;
        _searchBox.TextChanged += (_, _) => RefreshList();

        _toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = Theme.Window,
            Padding = new Padding(0, 0, 0, 10),
            Margin = new Padding(0),
        };
        _toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _toolbar.Controls.Add(_searchBox, 0, 0);
        _toolbar.Controls.Add(_scanButton, 1, 0);
        _toolbar.Controls.Add(_addButton, 2, 0);
        _toolbar.Controls.Add(_settingsButton, 3, 0);

        Panel listHost = new() { Dock = DockStyle.Fill, BackColor = Theme.Surface };
        listHost.Controls.Add(_gameList);

        _details = new DetailsView { Dock = DockStyle.Fill };
        _details.PrimaryActionRequested += (_, _) => OnPrimaryAction();
        _details.AdvancedRequested += (_, _) => AdvancedLaunch();
        _details.ProfileRequested += (_, _) => OpenSettings(2);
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

        _library = new Panel()
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Window,
            Padding = new Padding(14, 12, 14, 12),
        };
        _library.Controls.Add(_split);
        _library.Controls.Add(_toolbar);

        _statusLabel = new Label { Visible = false };
        Controls.Add(_library);
        ApplyLanguage();
        Diagnostics.Trace("MainForm ctor controls ready");

        _activityTimer = new System.Windows.Forms.Timer { Interval = 700 };
        _activityTimer.Tick += (_, _) => PollBridgeActivity();
        Shown += async (_, _) => await OnShownAsync();
        FormClosed += (_, _) =>
        {
            _activityTimer.Stop();
            ClearRowIcons();
            _toast.HideToast();
            _toast.Dispose();
            _toolTip.Dispose();
            _gameContextMenu.Dispose();
            _closing.Cancel();
            _closing.Dispose();
        };
    }

    private void ApplyLanguage()
    {
        _toolbar.SuspendLayout();
        _scanButton.Text = _scanButton.AccessibleName = I18n.Get("Refresh");
        _addButton.Text = _addButton.AccessibleName = I18n.Get("AddGame");
        _searchBox.ApplyLanguage();
        _toolTip.SetToolTip(_searchBox, I18n.Get("SearchTip"));
        _toolTip.SetToolTip(_scanButton, I18n.Get("RefreshTip"));
        _toolTip.SetToolTip(_addButton, I18n.Get("AddTip"));
        _settingsButton.AccessibleName = I18n.Get("Settings");
        _toolTip.SetToolTip(_settingsButton, I18n.Get("Settings"));
        _contextOptions.Text = I18n.Get("GameOptions");
        UpdateToolbarIcons();
        _toolbar.ResumeLayout(true);
        _openFileLocationItem.Text = I18n.Get("OpenFileLocation");
        _gameList.AccessibleName = I18n.Get("GameList");
        _gameList.Columns[0].Text = I18n.Get("Game");
        _toast.HideToast();
        _details.ApplyLanguage();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_initialWindowLayoutApplied) return;
        _initialWindowLayoutApplied = true;

        PerformAutoScale();
        Size available = Screen.FromHandle(Handle).WorkingArea.Size;
        MinimumSize = DpiScale.Fit(DeviceDpi, new Size(640, 380), available);
        Size = DpiScale.Fit(DeviceDpi, new Size(850, 520), available);
        UpdateToolbarIcons();
    }

    private async Task OnShownAsync()
    {
        Diagnostics.Trace("OnShownAsync enter");
        ReloadGameIcons();
        try
        {
            int splitWidth = _split.ClientSize.Width;
            if (splitWidth > DpiScale.Dip(DeviceDpi, 510))
            {
                _split.SplitterDistance = Math.Max(DpiScale.Dip(DeviceDpi, 240), splitWidth - DpiScale.Dip(DeviceDpi, 316));
                _split.Panel1MinSize = DpiScale.Dip(DeviceDpi, 240);
                _split.Panel2MinSize = DpiScale.Dip(DeviceDpi, 265);
            }
            Diagnostics.Trace("splitter set " + _split.SplitterDistance);
        }
        catch (InvalidOperationException)
        {
            Diagnostics.Trace("splitter set failed");
        }

        LoadState();
        Diagnostics.Trace("state loaded");
        RefreshLibrary();
        _activityTimer.Start();
        Diagnostics.Trace("list refreshed");
        var checks = _checkOnStartup ? StartupChecks() : Task.CompletedTask;
        await Task.WhenAll(ScanSteamAsync(), checks);
        Diagnostics.Trace("OnShownAsync done");
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_settingsPage != null) {
            if (keyData == Keys.Escape) { CloseSettings(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        if (keyData == (Keys.Control | Keys.F))
        {
            _searchBox.FocusInput();
            return true;
        }
        if (keyData == Keys.Escape && _searchBox.ContainsFocus && _searchBox.Text.Length > 0)
        {
            _searchBox.Text = string.Empty;
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void LoadState()
    {
        _state = _store.Load(out string? error);
        if (error is not null)
        {
            _statusLabel.Text = I18n.Get("LibraryReadFailed");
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
            ShowError(I18n.Get("LibrarySaveFailed"), ex.Message);
        }
    }

    private async Task ScanSteamAsync()
    {
        if (_scanning) return;
        _scanning = true;
        _scanButton.Enabled = false;
        _statusLabel.Text = I18n.Get("Scanning");
        Diagnostics.Trace("ScanSteamAsync begin");
        try
        {
            var (result, scanned) = await Task.Run(() =>
            {
                SteamScanResult scan = _scanner.ScanAll();
                return (scan, GameLibrary.InspectSteam(scan.Games, _engineDetector));
            });
            Diagnostics.Trace("ScanSteamAsync scan returned; disposed=" + IsDisposed);
            if (IsDisposed) return;
            GameLibrary.MergeSteam(_state, scanned);
            SaveState();
            // A temporarily locked icon may be available again after a refresh.
            if (_rowIconImages.ContainsValue(null)) ClearRowIcons();
            RefreshLibrary();
            if (result.SteamRoot is null)
            {
                _statusLabel.Text = I18n.Get("SteamNotFound");
            }
            else if (result.Games.Count == 0)
            {
                _statusLabel.Text = I18n.Get("NoSteamGames");
            }
            else
            {
                _statusLabel.Text = I18n.Format("SteamCount", result.Games.Count);
            }
            Diagnostics.Trace("ScanSteamAsync updated UI");
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _statusLabel.Text = I18n.Get("ScanFailed");
                ShowError(I18n.Get("ScanFailed"), ex.Message);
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
            Title = I18n.Get("SelectExecutable"),
            Filter = I18n.Get("FileFilter"),
            CheckFileExists = true,
            Multiselect = false,
            RestoreDirectory = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        string path = dialog.FileName;
        if (SteamScanner.IsRedistPath(path)) {
            ShowError(T("InvalidExecutable"), T("ChooseExe"));
            return;
        }
        GameBitness bitness = PeInspector.Inspect(path);
        if (bitness == GameBitness.Unknown)
        {
            ShowError(I18n.Get("InvalidExecutable"), I18n.Get("ChooseExe"));
            return;
        }

        GameEntry game = GameLibrary.AddManual(_state, path, _engineDetector, out bool alreadyExists);
        SaveState();
        RefreshLibrary(game);
        if (alreadyExists)
        {
            _statusLabel.Text = I18n.Get("AlreadyAdded");
        }
        else if (!game.CanInstall)
        {
            _statusLabel.Text = I18n.Get("UnsupportedGame");
        }
        else
        {
            _statusLabel.Text = I18n.Format("GameAdded", game.Name);
        }
    }

    private void RefreshLibrary(GameEntry? select = null)
    {
        // Check the filesystem on library changes, not on every search keystroke.
        _listedGames = GameLibrary.ListedGames(_state.Games);
        RefreshList(select);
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
            _listedGames,
            _searchBox.Text,
            GameSortField.Name,
            false);
        UpdateGameIcons(_listedGames);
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
                foreach (string name in new[] { I18n.Get("Installed"), I18n.Get("UpdateAvailable"), I18n.Get("NotInstalled") })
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
            ResizeListColumns();
        }
        UpdateDetails();
    }

    private void UpdateGameIcons(IReadOnlyList<GameEntry> games)
    {
        string? steamRoot = SteamScanner.FindSteamRoot();
        int iconSize = DpiScale.For(this, GameIconService.IconWidth);
        int rowHeight = DpiScale.For(this, GameIconService.IconWidth + 12);
        foreach (GameEntry game in games)
        {
            if (_iconImageIndexes.ContainsKey(game.Id)) continue;
            Image? icon = GameIconService.CreateIconImage(
                steamRoot,
                game.SteamAppId,
                game.ExecutablePath,
                iconSize);
            if (icon is null) continue;
            Bitmap rowImage = new(iconSize, rowHeight);
            using (Graphics graphics = Graphics.FromImage(rowImage))
            {
                graphics.DrawImage(icon, 0, (rowHeight - icon.Height) / 2, icon.Width, icon.Height);
            }
            icon.Dispose();
            _iconImageIndexes[game.Id] = _gameIconList.Images.Count;
            _gameIconList.Images.Add(rowImage);
        }
    }

    private void DrawGameSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (e.Item?.Tag is not GameEntry game)
        {
            e.DrawDefault = true;
            return;
        }

        // Resolve optional images before painting. A failed owner draw can cause
        // ListView to paint its native label over an already drawn title.
        Image? sourceIcon = GetRowIcon(GameLibraryQuery.SourceIconName(game.Source));
        Image? engineIcon = GetRowIcon(GameLibraryQuery.EngineIconName(game.EngineName));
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
            using Image gameIcon = _gameIconList.Images[e.Item.ImageIndex];
            Rectangle target = new(x, bounds.Top + (bounds.Height - gameIcon.Height) / 2, gameIcon.Width, gameIcon.Height);
            e.Graphics.DrawImage(gameIcon, target);
            gameIconBounds = target;
            x += gameIcon.Width + D(4);
        }

        const TextFormatFlags titleFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                                           TextFormatFlags.VerticalCenter | TextFormatFlags.Left;
        int trailingWidth = (sourceIcon is null ? 0 : D(20)) + (engineIcon is null ? 0 : D(20));
        int nameWidth = Math.Max(0, Math.Min(
            TextRenderer.MeasureText(e.Graphics, game.Name, e.Item.Font, Size.Empty, titleFlags).Width,
            bounds.Right - x - trailingWidth - D(4)));
        Color textColor = e.Item.Selected ? Theme.SelectionText : Theme.Text;
        Rectangle nameBounds = new(x, bounds.Top, nameWidth, bounds.Height);
        x += nameWidth + D(4);

        Rectangle DrawIcon(Image? icon)
        {
            if (icon is null) return Rectangle.Empty;
            Rectangle target = new(x, bounds.Top + (bounds.Height - icon.Height) / 2, icon.Width, icon.Height);
            e.Graphics.DrawImage(icon, target);
            x += D(20);
            return target;
        }
        Rectangle sourceIconBounds = DrawIcon(sourceIcon);
        Rectangle engineIconBounds = DrawIcon(engineIcon);
        _rowLayouts[e.ItemIndex] = new RowHitLayout(gameIconBounds, nameBounds, sourceIconBounds, engineIconBounds);
        if (nameWidth > 0)
            TextRenderer.DrawText(e.Graphics, game.Name, e.Item.Font, nameBounds, textColor,
                titleFlags | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);
    }

    private Image? GetRowIcon(string name)
    {
        if (name.Length == 0) return null;
        if (!_rowIconImages.TryGetValue(name, out Image? icon))
        {
            icon = UiIcons.TryLoad(name, DpiScale.For(this, 16));
            _rowIconImages.Add(name, icon);
        }
        return icon;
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
            text = I18n.Get("GameIcon");
        }
        else if (layout.Name.Contains(e.Location))
        {
            key = "name:" + game.Id;
            text = $"{game.Name}\n{game.ExecutablePath}";
        }
        else if (layout.SourceIcon.Contains(e.Location))
        {
            key = "source:" + game.Id;
            text = I18n.Format("Source", GameLibraryQuery.SourceLabel(game.Source));
        }
        else if (!layout.EngineIcon.IsEmpty && layout.EngineIcon.Contains(e.Location))
        {
            key = "engine:" + game.Id;
            text = I18n.Format("Engine", game.EngineLabel);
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

    private void ClearRowIcons()
    {
        foreach (Image? icon in _rowIconImages.Values) icon?.Dispose();
        _rowIconImages.Clear();
    }

    private void ReloadGameIcons()
    {
        _iconImageIndexes.Clear();
        _gameIconList.Images.Clear();
        ClearRowIcons();
        int iconSize = DpiScale.For(this, GameIconService.IconWidth);
        int rowHeight = DpiScale.For(this, GameIconService.IconWidth + 12);
        _gameIconList.ImageSize = new Size(iconSize, rowHeight);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_gameList is null || _gameIconList is null || _details is null) return;
        ReloadGameIcons();
        UpdateToolbarIcons();
        RefreshList();
    }

    private void QueueColumnResize()
    {
        // Wait until the native ListView finishes updating its scrollbars for WM_SIZE.
        if (_columnResizePending || !_gameList.IsHandleCreated) return;
        _columnResizePending = true;
        _gameList.BeginInvoke(() =>
        {
            _columnResizePending = false;
            ResizeListColumns();
        });
    }

    private void ResizeListColumns()
    {
        int width = _gameList.ClientSize.Width;
        if (width > 1 && _gameList.Columns[0].Width != width - 1)
            _gameList.Columns[0].Width = width - 1;
    }

    private GameGroupField SelectedGroup => GameGroupField.InstallStatus;

    private void UpdateToolbarIcons()
    {
        SetButtonImage(_scanButton, "refresh");
        SetButtonImage(_addButton, "add");
        int height = Math.Max(Theme.ButtonHeight(_scanButton, 36), Theme.ButtonHeight(_addButton, 36));
        _settingsButton.MinimumSize = _settingsButton.Size = new Size(height, height);
        foreach (Button button in new[] { _scanButton, _addButton })
        {
            int content = TextRenderer.MeasureText(button.Text, button.Font).Width +
                          (button.Image?.Width ?? 0) + DpiScale.Dip(DeviceDpi, 30);
            button.MinimumSize = new Size(content, height);
        }
        _searchBox.MinimumSize = new Size(0, height);
        _toolbar.Padding = new Padding(0, 0, 0, DpiScale.Dip(DeviceDpi, 10));
        _searchBox.Margin = _scanButton.Margin = _addButton.Margin = new Padding(0, 0, DpiScale.Dip(DeviceDpi, 8), 0);
        _toolbar.Height = Math.Max(height, _searchBox.PreferredSize.Height) + _toolbar.Padding.Vertical;
    }

    private static void SetButtonImage(Button button, string iconName)
    {
        Image? previous = button.Image;
        button.Image = UiIcons.Load(iconName, DpiScale.Dip(button.DeviceDpi, 16));
        previous?.Dispose();
    }

    private GameEntry? SelectedGame =>
        _gameList.SelectedItems.Count > 0 ? _gameList.SelectedItems[0].Tag as GameEntry : null;

    private void UpdateDetails()
    {
        bool noMatches = _gameList.Items.Count == 0 && !string.IsNullOrWhiteSpace(_searchBox.Text);
        var game = SelectedGame;
        List<string> modes = new();
        var options = _preferences.Resolve(default);
        if (game != null && _advancedSessions.TryGetValue(game.Id, out var session)) {
            options = session.Options;
            modes.Add(T("InstallMethod") + " · " + game.LoaderName);
            if (options.Imported is { } trial)
                modes.Add(T("TrialProfile") + " · " + (trial.HasSolution ? $"{trial.Transport} · {trial.Loader}" : trial.Label));
        }
        if (options.Diagnostics) modes.Add(T("DiagnosticHint"));
        if (options.SkipCompatibility) modes.Add(T("SkipCompatibility"));
        if (game is { IsInstalled: true, CanInstall: true } && !_advancedSessions.ContainsKey(game.Id)) {
            var recommended = ModInstaller.MethodChoices(game, _preferences.Resolve(default).Profile(game))
                .FirstOrDefault(x => x.Recommended);
            if (recommended != null && recommended.Kind != ModInstaller.InstalledMethod(game))
                modes.Add(T("InstallMethod") + " · " + game.LoaderName + Environment.NewLine + recommended);
        }
        string tip = modes.Count == 0 ? "" : T("AdvancedLaunch") + Environment.NewLine + string.Join(Environment.NewLine, modes);
        _details.ShowGame(game, noMatches, tip);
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
            if (!processRunning && _advancedSessions.TryGetValue(game.Id, out var session)) {
                var age = DateTime.UtcNow - session.Started;
                if (age > TimeSpan.FromMinutes(5) || (age > TimeSpan.FromSeconds(5) && !File.Exists(game.LaunchConfigPath))) {
                    _advancedSessions.Remove(game.Id);
                    if (game == SelectedGame) UpdateDetails();
                }
            }
            bool wasActive = _activeStates.TryGetValue(game.Id, out bool previous) && previous;
            bool active = activity.IsActive && processRunning;
            _activeStates[game.Id] = active;
            if (active && !wasActive)
            {
                _toast.ShowMessage(this, I18n.Get("TunnelTitle"), I18n.Format("TunnelBody", game.Name, activity.Describe()));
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
        if (game is null || !game.CanInstall || (upgrade && !game.IsInstalled)) return;
        if (!ConfirmInstall(game)) return;
        try
        {
            ModInstaller.Install(game, AppPaths.PayloadRoot, AppPaths.InstallsRoot);
            SaveState();
            RefreshList(game);
            _statusLabel.Text = upgrade
                ? I18n.Format("Upgraded", game.Name, ModVersioning.Current)
                : I18n.Format("InstallComplete", game.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(upgrade ? I18n.Get("UpgradeFailed") : I18n.Get("InstallFailed"), ex.Message);
        }
    }

    private bool ConfirmInstall(GameEntry game, GameProfile? imported = null)
    {
        if (Compatibility.Current.InstallWarning(game, imported) is { Explanation: { } reason }) {
            using var incompatibility = InstallWarningForm.Incompatible(game.Name, reason);
            if (incompatibility.ShowDialog(this) != DialogResult.OK) return false;
        }
        string? antiCheat = AntiCheatDetector.Detect(game);
        if (antiCheat == null) return true;
        using var warning = InstallWarningForm.AntiCheat(game.Name, antiCheat);
        return warning.ShowDialog(this) == DialogResult.OK;
    }

    private void LaunchSelected()
    {
        if (SelectedGame is { } game) LaunchGame(game, default);
    }

    private bool UpgradeBeforeLaunch(GameEntry game)
    {
        try {
            ModInstaller.Install(game, AppPaths.PayloadRoot, AppPaths.InstallsRoot);
            _store.Save(_state);
            RefreshList(game);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException) {
            ShowError(T("UpgradeFailed"), ex.Message);
            return false;
        }
    }

    private void LaunchGame(GameEntry game, LaunchOptions options, bool advanced = false)
    {
        options = _preferences.Resolve(options);
        if (_preferences.ShouldUpgrade(game) && (!ConfirmInstall(game, options.Imported) || !UpgradeBeforeLaunch(game))) return;
        if (options != default && ModVersioning.IsUpgradeAvailable(game)) {
            ShowError(T("LaunchFailed"), I18n.Format("UpgradeTo", ModVersioning.Current));
            return;
        }
        bool pending = false;
        try
        {
            if (game.SupportedArchitecture) {
                ModInstaller.PrepareRuntimeConfig(game, options);
                pending = options != default;
            }
            var session = options.Diagnostics ? DiagnosticSession.Create(game, options) : null;
            int directPid = 0;
            bool throughSteam = game.Source == GameSource.Steam && !string.IsNullOrWhiteSpace(game.SteamAppId);
            if (throughSteam)
            {
                if (!(ModInstaller.IsAutoInjectReady(game) || ModInstaller.IsLoaderFormReady(game)))
                {
                    throw new InvalidOperationException(I18n.Get("MissingAutoFiles"));
                }
                ProcessStartInfo steamStart = new($"steam://rungameid/{Uri.EscapeDataString(game.SteamAppId!)}")
                {
                    UseShellExecute = true,
                };
                if (Process.Start(steamStart) is null) throw new InvalidOperationException(I18n.Get("SteamLaunchFailed"));
            }
            else
            {
                directPid = ModInstaller.Launch(game);
            }
            pending = false;
            session?.Watch(directPid);
            if (advanced || options != default) _advancedSessions[game.Id] = (options, DateTime.UtcNow);
            else _advancedSessions.Remove(game.Id);
            UpdateDetails();
            _activeStates.Remove(game.Id);
            _statusLabel.Text = throughSteam
                ? I18n.Format("SteamLaunching", game.Name)
                : I18n.Format("Launching", game.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            if (pending) {
                try { File.Delete(game.LaunchConfigPath); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) {
                    ShowError(I18n.Get("LaunchFailed"), ex.Message + Environment.NewLine + cleanup.Message);
                    return;
                }
            }
            ShowError(I18n.Get("LaunchFailed"), ex.Message);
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
            ShowError(I18n.Get("OpenFolderFailed"), ex.Message);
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
            ShowError(I18n.Get("OpenLocationFailed"), ex.Message);
        }
    }

    private void UninstallSelected()
    {
        GameEntry? game = SelectedGame;
        if (game is null || !game.IsInstalled) return;
        if (!UiDialogs.ConfirmUninstall(this, game.Name)) return;

        try
        {
            ModInstaller.Uninstall(game, AppPaths.InstallsRoot);
            _advancedSessions.Remove(game.Id);
            _activeStates.Remove(game.Id);
            SaveState();
            RefreshLibrary(game);
            _statusLabel.Text = I18n.Format("Uninstalled", game.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(I18n.Get("UninstallFailed"), ex.Message);
        }
    }

    private static Button CreateToolbarButton()
    {
        Button button = new()
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 2, 8, 2),
            Margin = new Padding(8, 0, 0, 0),
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.Ui(9.25F),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TextImageRelation = TextImageRelation.ImageBeforeText,
            ImageAlign = ContentAlignment.MiddleCenter,
            TextAlign = ContentAlignment.MiddleCenter,
            TabStop = true,
        };
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Theme.Border;
        button.FlatAppearance.MouseOverBackColor = Theme.Hover;
        button.FlatAppearance.MouseDownBackColor = Theme.Pressed;
        return button;
    }

    private void ShowError(string title, string message)
    {
        UiDialogs.ShowError(this, title, message);
    }
}
