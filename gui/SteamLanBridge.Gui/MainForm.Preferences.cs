using System.Diagnostics;

namespace SteamLanBridge.Gui;

public sealed partial class MainForm
{
    private void CloseSettings()
    {
        if (_settingsPage is not { } page) return;
        _settingsPage = null;
        Controls.Remove(page);
        page.Dispose();
        _library.Visible = true;
        _library.BringToFront();
        _settingsButton.Focus();
    }

    private void OpenSettings(int selectedTab = 0)
    {
        if (_settingsPage != null) return;
        int D(int n) => DpiScale.Dip(DeviceDpi, n);
        UpdateProxy proxy;
        try { proxy = UpdateProxy.Load(); }
        catch (Exception ex) { ShowError(T("UpdateProxy"), ex.Message); proxy = new(); }

        var page = new Panel {
            Dock = DockStyle.Fill, BackColor = Theme.Window, ForeColor = Theme.Text,
            Padding = new Padding(D(16), D(10), D(16), D(10))
        };
        _settingsPage = page;
        var head = new Panel { Dock = DockStyle.Top, Height = D(42) };
        var back = SettingsSection.Button("‹  " + T("BackLibrary"));
        back.Dock = DockStyle.Left;
        back.FlatAppearance.BorderSize = 0;
        back.BackColor = Theme.Window;
        back.Click += (_, _) => CloseSettings();
        var heading = new Label {
            Text = T("Settings"), AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(D(10), 0, 0, 0), Font = Theme.Ui(14, FontStyle.Bold)
        };
        head.Controls.Add(heading);
        head.Controls.Add(back);
        var nav = new FlowLayoutPanel {
            Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(0, D(6), 0, 0),
            AccessibleName = T("Settings"), AccessibleRole = AccessibleRole.PageTabList
        };
        var body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
        var footer = new FlowLayoutPanel {
            Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, D(7), 0, 0)
        };
        page.Controls.AddRange([body, footer, nav, head]);
        var save = SettingsSection.Button(T("SaveOptions"), true);
        var cancel = SettingsSection.Button(T("Cancel"));
        cancel.Click += (_, _) => CloseSettings();
        footer.Controls.AddRange([save, cancel]);

        var sections = Enumerable.Range(0, 4).Select(_ => new SettingsSection(DeviceDpi)).ToArray();
        var tabs = new[] { "GeneralTab", "UpdatesTab", "Profiles", "DebugTab" }
            .Select(key => SettingsSection.Button(T(key))).ToArray();
        var bold = Theme.Ui(9.25F, FontStyle.Bold);
        page.Disposed += (_, _) => bold.Dispose();
        void SelectPage(int index)
        {
            for (int i = 0; i < tabs.Length; i++) {
                bool active = i == index;
                sections[i].Visible = active;
                tabs[i].BackColor = active ? Theme.Surface : Theme.Window;
                tabs[i].ForeColor = active ? Theme.Link : Theme.Muted;
                tabs[i].Font = active ? bold : Font;
                tabs[i].Tag = active;
                tabs[i].Invalidate();
            }
            sections[index].BringToFront();
        }

        for (int i = 0; i < tabs.Length; i++) {
            int index = i;
            var tab = tabs[index];
            tab.Margin = new Padding(0, 0, D(3), 0);
            tab.AccessibleRole = AccessibleRole.PageTab;
            tab.FlatAppearance.BorderSize = 0;
            tab.Click += (_, _) => SelectPage(index);
            tab.Paint += (_, e) => {
                if (tab.Tag is true) {
                    using var pen = new Pen(Theme.Accent, D(3));
                    e.Graphics.DrawLine(pen, 0, tab.Height - D(2), tab.Width, tab.Height - D(2));
                }
            };
            nav.Controls.Add(tab);
            body.Controls.Add(sections[i]);
        }

        var general = sections[0];
        string[] palettes = ["blue", "teal", "dark"];
        string[] languages = [I18n.Auto, .. I18n.Languages];
        var palette = general.Choice(T("ColorScheme"), Math.Max(0, Array.IndexOf(palettes, _preferences.Palette)),
            T("ColorBlue"), T("ColorTeal"), T("ColorDark"));
        var language = general.Choice(T("Language"), Math.Max(0, Array.IndexOf(languages, I18n.Preference)),
            [T("SystemLanguage"), .. I18n.Languages.Select(I18n.LanguageName)]);
        general.Caption(T("AppearanceHint"));
        general.Caption(T("PromptShortcut"), true);
        var shortcut = general.Field(new ShortcutButton(ConnectionSettings.LoadShortcut(), DeviceDpi));
        general.Caption(T("ShortcutHint"));

        var updates = sections[1];
        updates.Caption($"SteamLanBridge   v{ModVersioning.Current}", true);
        var checkApp = updates.Toggle(T("StartupProgram"), _preferences.CheckProgram);
        var checkList = updates.Toggle(T("StartupProfiles"), _preferences.CheckProfiles);
        var updateMods = updates.Toggle(T("AutoMods"), _preferences.UpdateMods);
        var check = updates.Action(T("CheckUpdates"));
        var proxyMode = updates.Choice(T("UpdateProxy"), proxy.Mode switch { "custom" => 2, "direct" => 1, _ => 0 },
            T("ProxySystem"), T("ProxyDirect"), T("ProxyCustom"));
        var proxyAddress = updates.Field(new TextBox {
            Text = proxy.Address, PlaceholderText = "http://127.0.0.1:7890", AccessibleName = T("UpdateProxy")
        });
        var proxyFormat = updates.Caption(T("ProxyFormat"));
        updates.Caption(T("ProxyScope"));
        void ShowAddress() => proxyAddress.Visible = proxyFormat.Visible = proxyMode.SelectedIndex == 2;
        proxyMode.SelectedIndexChanged += (_, _) => ShowAddress();
        ShowAddress();
        UpdateProxy Proxy() => proxyMode.SelectedIndex switch {
            2 => new("custom", proxyAddress.Text.Trim()), 1 => new("direct"), _ => new()
        };
        check.Click += async (_, _) => {
            check.Enabled = false;
            check.Text = T("Checking");
            try { await CheckProgram(false, Proxy()); }
            finally { if (!check.IsDisposed) { check.Enabled = true; check.Text = T("CheckUpdates"); } }
        };

        var skip = PopulateProfiles(sections[2]);

        var debug = sections[3];
        var diagnostic = debug.Toggle(T("DiagnosticsOnly"), _preferences.DiagnosticsOnly);
        debug.Caption(T("DiagnosticsOnlyHint"));
        var log = debug.Action(T("OpenLogs"));
        var directory = ModConfiguration.LogDirectory(SelectedGame);
        debug.Caption(directory);
        log.Click += (_, _) => {
            try {
                Directory.CreateDirectory(directory);
                Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
            }
            catch (Exception ex) { ShowError(T("OpenLogs"), ex.Message); }
        };
        if (SelectedGame is { IsInstalled: true } installed)
            debug.Action(T("ExportReport")).Click += (_, _) => ExportReport(this, installed);
        var clear = debug.Action(T("ClearConfigs"));
        clear.ForeColor = Theme.Danger;
        debug.Caption(T("ClearHint"));
        clear.Click += (_, _) => {
            if (!Confirm(this, T("ClearConfigs"), T("ClearConfirm"), T("ClearConfigs"))) return;
            try {
                ModConfiguration.Reset(_state, _store);
                UiDialogs.ShowError(this, T("ClearConfigs"), T("Cleared"), TaskDialogIcon.Information);
            }
            catch (Exception ex) { ShowError(T("ClearConfigs"), ex.Message); }
        };

        save.Click += (_, _) => {
            var next = new ManagerPreferences {
                Palette = palettes[palette.SelectedIndex], CheckProgram = checkApp.Checked,
                CheckProfiles = checkList.Checked, UpdateMods = updateMods.Checked,
                SkipCompatibility = skip.Checked, DiagnosticsOnly = diagnostic.Checked
            };
            try {
                Proxy().Save();
                next.Save();
                ConnectionSettings.SaveShortcut(shortcut.Binding);
                I18n.Save(AppPaths.LanguageFile, languages[language.SelectedIndex]);
            }
            catch (Exception ex) {
                if (ex is InvalidDataException) { SelectPage(1); proxyAddress.Focus(); }
                ShowError(T("SaveOptions"), ex.Message);
                return;
            }
            _preferences = next;
            var selected = SelectedGame;
            CloseSettings();
            Theme.Apply(next.Palette, this, _toast);
            ApplyLanguage();
            RefreshList(selected);
        };

        SelectPage(selectedTab);
        _library.Visible = false;
        Controls.Add(page);
        page.BringToFront();
        tabs[selectedTab].Focus();
    }

    private CheckBox PopulateProfiles(SettingsSection section)
    {
        int D(int n) => DpiScale.Dip(DeviceDpi, n);
        var layout = section.FixedGrid(2, 3);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var skip = new CheckBox {
            Text = T("SkipAllProfiles"), Checked = _preferences.SkipCompatibility,
            AutoSize = true, Anchor = AnchorStyles.Left, UseMnemonic = false, Cursor = Cursors.Hand
        };
        var refresh = SettingsSection.Button(T("RefreshProfiles"));
        refresh.Padding = new Padding(D(8), 0, D(8), 0);
        refresh.Anchor = AnchorStyles.Right;
        layout.Controls.Add(skip, 0, 0);
        layout.Controls.Add(refresh, 1, 0);

        var filter = new TextBox {
            PlaceholderText = T("ProfileSearch"), AccessibleName = T("ProfileSearch"),
            Dock = DockStyle.Top, Margin = new Padding(3, D(6), 3, D(6)),
            BackColor = Theme.SurfaceMuted, ForeColor = Theme.Text
        };
        layout.Controls.Add(filter, 0, 1);
        layout.SetColumnSpan(filter, 2);
        var list = new ListBox {
            AccessibleName = T("Profiles"), DisplayMember = nameof(GameProfile.ListLabel),
            DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Math.Max(D(28), Font.Height + D(10)),
            Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true,
            BackColor = Theme.SurfaceMuted, ForeColor = Theme.Text
        };
        var tips = new ToolTip { AutoPopDelay = 15000 };
        list.Disposed += (_, _) => tips.Dispose();
        int hovered = -1;
        void ClearTip() {
            hovered = -1;
            tips.Hide(list);
        }
        list.MouseLeave += (_, _) => ClearTip();
        list.MouseWheel += (_, _) => ClearTip();
        list.MouseMove += (_, mouse) => {
            int index = list.IndexFromPoint(mouse.Location);
            if (index == hovered) return;
            ClearTip();
            if (index < 0 || index >= list.Items.Count) return;
            hovered = index;
            tips.Show(((GameProfile)list.Items[index]).Description, list, mouse.X + D(12), mouse.Y + D(18), 15000);
        };
        list.DrawItem += (_, item) => {
            item.DrawBackground();
            if (item.Index < 0 || item.Index >= list.Items.Count) return;
            var entry = (GameProfile)list.Items[item.Index];
            var bounds = item.Bounds;
            bounds.Inflate(-D(6), 0);
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            if (entry.Suitability?.Incompatible == true) {
                int icon = D(16);
                int badgeWidth = TextRenderer.MeasureText(entry.Label, list.Font).Width + icon + D(16);
                int left = bounds.Left + Math.Min(Math.Max(0, bounds.Width - badgeWidth),
                    TextRenderer.MeasureText(entry.Name, list.Font).Width + D(10));
                var badge = new Rectangle(left, bounds.Top + D(2), badgeWidth, bounds.Height - D(4));
                using var brush = new SolidBrush(Theme.DangerSurface);
                item.Graphics.FillRectangle(brush, badge);
                DetailsView.DrawAlert(item.Graphics, new Rectangle(left + D(5),
                    bounds.Top + (bounds.Height - icon) / 2, icon, icon), Color.White);
                badge.X += icon + D(9);
                badge.Width -= icon + D(9);
                TextRenderer.DrawText(item.Graphics, entry.Label, list.Font, badge, Color.White, flags);
                bounds.Width = Math.Max(0, left - bounds.Left - D(6));
                TextRenderer.DrawText(item.Graphics, entry.Name, list.Font, bounds, item.ForeColor, flags);
            } else {
                TextRenderer.DrawText(item.Graphics, entry.ListLabel, list.Font, bounds, item.ForeColor, flags);
            }
            item.DrawFocusRectangle();
        };
        layout.Controls.Add(list, 0, 2);
        layout.SetColumnSpan(list, 2);
        GameProfile? selected = null;
        void Render(bool refreshSelection = true)
        {
            var catalog = Compatibility.Current;
            if (refreshSelection) selected = SelectedGame is { } game ? catalog.Lookup(game) : null;
            var games = selected is { DetectedLocally: true } ? catalog.Games.Append(selected).ToArray() : catalog.Games;
            var visible = games.Where(p => $"{p.ListLabel} {p.AppId} {p.Transport} {p.Executable} {p.Suitability?.Explanation}"
                .Contains(filter.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            // Populate before the page is attached to the form, without requiring a BindingContext.
            list.BeginUpdate();
            try {
                if (hovered != -1) ClearTip();
                list.Items.Clear();
                list.HorizontalExtent = visible.Length == 0 ? 0 : visible.Max(entry =>
                    TextRenderer.MeasureText(entry.ListLabel, list.Font).Width +
                    D(entry.Suitability?.Incompatible == true ? 52 : 16));
                list.Items.AddRange(visible);
                if (visible.Length > 0) list.SelectedIndex = Math.Max(0, Array.IndexOf(visible, selected));
            }
            finally { list.EndUpdate(); }
        }
        filter.TextChanged += (_, _) => Render(false);
        refresh.Click += async (_, _) => {
            refresh.Enabled = false;
            refresh.Text = T("Checking");
            try {
                await CheckProfiles(false, report: text => {
                    if (section.IsDisposed) return;
                    Render();
                    if (text == T("ProfilesCurrent") || text == T("ProfilesUpdated"))
                        UiDialogs.ShowError(this, T("Profiles"), text, TaskDialogIcon.Information);
                    else ShowError(T("Profiles"), text);
                });
            }
            finally {
                if (!refresh.IsDisposed) {
                    refresh.Text = T("RefreshProfiles");
                    refresh.Enabled = true;
                }
            }
        };
        Render();
        return skip;
    }
}
