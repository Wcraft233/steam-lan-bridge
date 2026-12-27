namespace SteamLanBridge.Gui;

public sealed partial class MainForm
{
    private void AdvancedLaunch()
    {
        if (SelectedGame is not { CanInstall: true } game) return;
        using var dialog = new OptionsDialog(T("AdvancedLaunch"), 560, 392);
        using var tips = new ToolTip { AutoPopDelay = 15000 };
        using var advancedImage = UiIcons.Load("play_advanced", DpiScale.Dip(DeviceDpi, 20));
        using var infoImage = UiIcons.Load("advanced_info", DpiScale.Dip(DeviceDpi, 19));
        var current = game.IsInstalled ? ModInstaller.InstalledMethod(game) : (ModLoaderKind?)null;
        bool needsUpgrade = ModVersioning.IsUpgradeAvailable(game) && !_preferences.UpdateMods;
        var bundled = Compatibility.Current.Lookup(game);
        GameProfile? imported = null;
        bool diagnostic = _preferences.DiagnosticsOnly;
        var methodTitle = dialog.Caption(T("InstallMethod"), true);
        var method = dialog.Field(new ComboBox {
            DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = T("InstallMethod")
        });
        var hint = dialog.Caption("");
        var skip = dialog.Field(new CheckBox {
            Text = T("SkipCompatibility"), AutoSize = true, Checked = _preferences.SkipCompatibility,
            Enabled = !_preferences.SkipCompatibility
        });
        Button Inline(string label) {
            var button = dialog.Field(new Button { Text = label, AutoSize = true, Padding = new Padding(5),
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, ForeColor = Theme.Link, BackColor = Theme.Surface });
            button.FlatAppearance.BorderColor = Theme.Border;
            return button;
        }
        var import = Inline(T("ImportProfile"));
        var profileInfo = dialog.Caption("");
        var diagnose = Inline(T("DiagnosticLaunch"));
        dialog.Caption(T("DiagnosticHint"));
        var export = dialog.Action(T("ExportReport"));
        export.Enabled = game.IsInstalled;
        export.Click += (_, _) => ExportReport(dialog, game);
        var launch = dialog.Save(null, T("LaunchGame"));
        Button primary = _preferences.DiagnosticsOnly ? diagnose : launch;
        primary.ImageAlign = ContentAlignment.MiddleCenter;
        primary.Image = advancedImage;
        primary.TextImageRelation = TextImageRelation.ImageBeforeText;
        primary.BackColor = Theme.Advanced;
        primary.ForeColor = Color.White;
        primary.FlatAppearance.BorderColor = Theme.Advanced;
        launch.Visible = !_preferences.DiagnosticsOnly;
        dialog.AcceptButton = primary;
        var info = new PictureBox { Image = infoImage, SizeMode = PictureBoxSizeMode.CenterImage,
            Size = new Size(30, 32), Cursor = Cursors.Help, AccessibleName = T("AdvancedLaunch") };
        var footer = launch.Parent!;
        footer.Controls.Add(info);
        footer.Controls.SetChildIndex(info, footer.Controls.GetChildIndex(launch));
        tips.SetToolTip(diagnose, T("DiagnosticHint"));

        GameProfile? SelectedProfile() => skip.Checked ? null : imported ?? bundled;
        void UpdateAction()
        {
            if (method.SelectedItem is not ModInstaller.MethodChoice choice) return;
            bool change = current.HasValue && choice.Kind != current;
            launch.Enabled = diagnose.Enabled = choice.Available && !needsUpgrade;
            launch.Text = T(!game.IsInstalled ? "InstallLaunch" : change ? "SwitchLaunch" : "LaunchGame");
            hint.Text = needsUpgrade ? I18n.Format("UpgradeTo", ModVersioning.Current)
                : !choice.Available ? T("NoMethod")
                : change ? I18n.Format("SwitchHint", game.LoaderName, choice.Name) : T("MethodHint");
            var profile = SelectedProfile();
            if (profile?.Transport == "PhotonPUN" && profile.HasSolution && choice.Kind != ModLoaderKind.BepInEx5)
                hint.Text += Environment.NewLine + T("PhotonMethodHint");
            string source = T(imported == null ? "Profiles" : "TrialProfile");
            profileInfo.Text = profile == null ? T("DefaultProfile") :
                source + (profile.Suitability == null ? "" : " · " + profile.Label) +
                (profile.HasSolution ? $" · {profile.Transport} · {profile.Loader} · {profile.Ui} · {profile.IntervalMs} ms" : "");
            profileInfo.ForeColor = profile?.Suitability?.Incompatible == true ? Theme.Danger : Theme.Muted;
            tips.SetToolTip(profileInfo, profile?.Description ?? "");
            import.Enabled = !skip.Checked;
            import.Text = imported == null ? T("ImportProfile") : T("ClearImport");
            string tip = string.Join(Environment.NewLine, T("AdvancedLaunch"), T("InstallMethod") + " · " + choice.Name,
                skip.Checked ? T("SkipCompatibility") : profileInfo.Text, _preferences.DiagnosticsOnly ? T("DiagnosticHint") : T("AdvancedHint"));
            tips.SetToolTip(info, tip);
            tips.SetToolTip(primary, tip);
            info.AccessibleDescription = tip;
        }
        void ReloadMethods(bool preferProfile)
        {
            var choices = ModInstaller.MethodChoices(game, SelectedProfile());
            var previous = (method.SelectedItem as ModInstaller.MethodChoice)?.Kind ?? current;
            method.Items.Clear();
            method.Items.AddRange(choices);
            var recommended = choices.FirstOrDefault(x => x.Recommended);
            methodTitle.Text = T("InstallMethod") + "   ·   " + T("Recommended") + " " + recommended?.Name;
            var selected = choices.FirstOrDefault(x => x.Available && x.Kind == previous);
            method.SelectedItem = (preferProfile ? recommended : selected) ?? recommended ?? choices[0];
        }
        method.SelectedIndexChanged += (_, _) => UpdateAction();
        skip.CheckedChanged += (_, _) => ReloadMethods(false);
        import.Click += (_, _) => {
            if (imported != null) {
                imported = null;
                ReloadMethods(true);
                return;
            }
            using var file = new OpenFileDialog { Title = T("ImportProfile"), Filter = "JSON (*.json)|*.json" };
            if (file.ShowDialog(dialog) != DialogResult.OK) return;
            try {
                imported = Compatibility.Import(game, file.FileName);
                ReloadMethods(true);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException) {
                UiDialogs.ShowError(dialog, T("ImportProfile"), ex is System.Text.Json.JsonException ? T("BadManifest") : ex.Message);
            }
        };
        diagnose.Click += (_, _) => { diagnostic = true; dialog.DialogResult = DialogResult.OK; };
        ReloadMethods(false);
        if (dialog.ShowDialog(this) != DialogResult.OK ||
            method.SelectedItem is not ModInstaller.MethodChoice { Available: true } chosenMethod) return;
        var chosen = chosenMethod.Kind;
        var options = new LaunchOptions(diagnostic, skip.Checked, skip.Checked ? null : imported);
        if (chosen != current) {
            if (!ConfirmInstall(game, options.Imported)) return;
            if (_preferences.ShouldUpgrade(game) && !UpgradeBeforeLaunch(game)) return;
            try {
                if (!game.IsInstalled) ModInstaller.Install(game, AppPaths.PayloadRoot, AppPaths.InstallsRoot, chosen);
                else ModInstaller.SwitchMethod(game, chosen, AppPaths.PayloadRoot);
                _store.Save(_state);
                RefreshList(game);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) {
                ShowError(T("InstallFailed"), ex.Message);
                return;
            }
        }
        LaunchGame(game, options, advanced: true);
    }
}
