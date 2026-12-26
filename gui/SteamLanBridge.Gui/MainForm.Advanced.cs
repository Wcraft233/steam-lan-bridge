namespace SteamLanBridge.Gui;

public sealed partial class MainForm
{
    private void AdvancedLaunch()
    {
        if (SelectedGame is not { CanInstall: true } game) return;
        using var dialog = new OptionsDialog(T("AdvancedLaunch"), 548, 440);
        dialog.Caption(game.Name + "   ·   " + game.BitnessLabel, true);
        var profile = Compatibility.Current.Match(game);
        var diagnostics = dialog.Field(new CheckBox { Text = T("DiagnosticMode"), AutoSize = true,
            Checked = _preferences.DiagnosticsOnly, Enabled = !_preferences.DiagnosticsOnly });
        dialog.Caption(T("DiagnosticHint"));
        var skip = dialog.Field(new CheckBox {
            Text = T("SkipCompatibility"), AutoSize = true, Checked = _preferences.SkipCompatibility,
            Enabled = profile != null && !_preferences.SkipCompatibility
        });
        dialog.Caption(profile == null ? T("DefaultProfile") :
            I18n.Format("SkipHint", profile.Transport, profile.Loader));

        dialog.Caption(T("InstallMethod"), true);
        var methods = ModInstaller.Methods(game).ToArray();
        var method = dialog.Field(new ComboBox {
            DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = T("InstallMethod")
        });
        method.Items.AddRange(methods.Select(x => (object)x.Value).ToArray());
        var current = game.IsInstalled ? ModInstaller.InstalledMethod(game) : (ModLoaderKind?)null;
        var hint = dialog.Caption("");
        var export = dialog.Action(T("ExportReport"));
        export.Enabled = game.IsInstalled;
        export.Click += (_, _) => ExportReport(dialog, game);
        var launch = dialog.Save(null, T("LaunchGame"));
        bool needsUpgrade = ModVersioning.IsUpgradeAvailable(game) && !_preferences.UpdateMods;
        void UpdateAction()
        {
            int index = method.SelectedIndex;
            bool change = index >= 0 && current.HasValue && methods[index].Key != current;
            launch.Enabled = index >= 0 && !needsUpgrade;
            launch.Text = T(!game.IsInstalled ? "InstallLaunch" : change ? "SwitchLaunch" : "LaunchGame");
            hint.Text = index < 0 ? T("NoMethod") : needsUpgrade
                ? I18n.Format("UpgradeTo", ModVersioning.Current)
                : change ? I18n.Format("SwitchHint", game.LoaderName, methods[index].Value) : T("MethodHint");
            if (index >= 0 && profile?.Transport == "PhotonPUN" && methods[index].Key != ModLoaderKind.BepInEx5)
                hint.Text += Environment.NewLine + T("PhotonMethodHint");
        }
        method.SelectedIndexChanged += (_, _) => UpdateAction();
        if (methods.Length > 0)
            method.SelectedIndex = Math.Max(0, Array.FindIndex(methods, m => m.Key == current));
        UpdateAction();
        if (dialog.ShowDialog(this) != DialogResult.OK || method.SelectedIndex < 0) return;
        var chosen = methods[method.SelectedIndex].Key;
        var options = new LaunchOptions(diagnostics.Checked, skip.Checked);
        if (chosen != current) {
            if (!UpgradeBeforeLaunch(game)) return;
            if (!ConfirmInstall(game)) return;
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
        LaunchGame(game, options);
    }
}
