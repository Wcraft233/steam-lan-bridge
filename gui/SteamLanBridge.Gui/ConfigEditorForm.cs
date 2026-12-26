namespace SteamLanBridge.Gui;

internal sealed class ConfigEditorForm : Form
{
    private readonly string _configPath;
    private readonly BridgeSettings _settings;
    private readonly ComboBox _roleCombo;
    private readonly Label _roleHint;

    private readonly CheckBox _tcpEnabled;
    private readonly TextBox _tcpListenHost;
    private readonly NumericUpDown _tcpListenPort;
    private readonly TextBox _tcpTargetHost;
    private readonly OptionalPortBox _tcpTargetPort;
    private readonly NumericUpDown _tcpConnectTimeout;

    private readonly CheckBox _udpEnabled;
    private readonly TextBox _udpListenHost;
    private readonly NumericUpDown _udpListenPort;
    private readonly TextBox _udpTargetHost;
    private readonly OptionalPortBox _udpTargetPort;
    private readonly NumericUpDown _udpIdleTimeout;

    public ConfigEditorForm(string configPath, string? gameName, string? logDirectory = null)
    {
        _configPath = configPath;
        _settings = BridgeConfigFile.Load(configPath);
        if (!string.IsNullOrWhiteSpace(logDirectory))
        {
            _settings.LogFile = Path.Combine(logDirectory, "slb.log");
            _settings.StatusFile = Path.Combine(logDirectory, "slb_status.txt");
        }

        Text = I18n.Get("LaunchSettings");
        if (!string.IsNullOrWhiteSpace(gameName)) Text += " - " + gameName;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Window;
        Font = Theme.Ui(9.25F);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(580, 520);

        _roleCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 180,
            AccessibleName = I18n.Get("LocalRole"),
        };
        _roleCombo.Items.AddRange(new object[] { I18n.Get("Host"), I18n.Get("Join") });
        _roleHint = new Label
        {
            AutoSize = true,
            ForeColor = Theme.Muted,
            MaximumSize = new Size(560, 0),
            UseMnemonic = false,
        };

        _tcpEnabled = CreateCheckBox(I18n.Get("EnableTcp"));
        _tcpListenHost = CreateTextBox();
        _tcpListenPort = CreateNumber(30001);
        _tcpTargetHost = CreateTextBox();
        _tcpTargetPort = CreateOptionalPort();
        _tcpConnectTimeout = CreateNumber(3000, 100, 60000);
        _udpEnabled = CreateCheckBox(I18n.Get("EnableUdp"));
        _udpListenHost = CreateTextBox();
        _udpListenPort = CreateNumber(30002);
        _udpTargetHost = CreateTextBox();
        _udpTargetPort = CreateOptionalPort();
        _udpIdleTimeout = CreateNumber(120, 1, 86400);
        TableLayoutPanel root = new()
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Theme.Window,
            Padding = new Padding(22, 18, 22, 16),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 4; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(BuildRoleSection(), 0, 0);
        root.Controls.Add(BuildProtocolSection("TCP", _tcpEnabled, _tcpListenHost, _tcpListenPort, _tcpTargetHost, _tcpTargetPort, _tcpConnectTimeout, I18n.Get("ConnectTimeout")), 0, 1);
        root.Controls.Add(BuildProtocolSection("UDP", _udpEnabled, _udpListenHost, _udpListenPort, _udpTargetHost, _udpTargetPort, _udpIdleTimeout, I18n.Get("IdleTimeout")), 0, 2);
        root.Controls.Add(BuildButtons(), 0, 3);
        Controls.Add(root);

        AcceptButton = (Button)root.GetControlFromPosition(0, 3)!.Controls[1];
        CancelButton = (Button)root.GetControlFromPosition(0, 3)!.Controls[0];

        _roleCombo.SelectedIndex = _settings.Role == "join" ? 1 : 0;
        _roleCombo.SelectedIndexChanged += (_, _) =>
        {
            UpdateRoleHint();
            ApplyRoleDefaults();
        };
        _tcpEnabled.Checked = _settings.Tcp.Enabled;
        _tcpListenHost.Text = _settings.Tcp.ListenHost;
        _tcpListenPort.Value = Math.Clamp(_settings.Tcp.ListenPort, 1, 65535);
        _tcpTargetHost.Text = _settings.Tcp.TargetHost;
        _tcpTargetPort.Value = Math.Clamp(_settings.Tcp.TargetPort, 0, 65535);
        _tcpConnectTimeout.Value = Math.Clamp(_settings.Tcp.ConnectTimeoutMs, 100, 60000);
        _udpEnabled.Checked = _settings.Udp.Enabled;
        _udpListenHost.Text = _settings.Udp.ListenHost;
        _udpListenPort.Value = Math.Clamp(_settings.Udp.ListenPort, 1, 65535);
        _udpTargetHost.Text = _settings.Udp.TargetHost;
        _udpTargetPort.Value = Math.Clamp(_settings.Udp.TargetPort, 0, 65535);
        _udpIdleTimeout.Value = Math.Clamp(_settings.Udp.IdleTimeoutSec, 1, 86400);
        UpdateRoleHint();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitEditor();
        DpiScale.CenterDialog(this);
    }

    private Control BuildRoleSection()
    {
        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 2,
            Margin = new Padding(0, 0, 0, 12),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Label label = new() { Text = I18n.Get("LocalRole"), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 0) };
        layout.Controls.Add(label, 0, 0);
        layout.Controls.Add(_roleCombo, 1, 0);
        layout.Controls.Add(_roleHint, 0, 1);
        layout.SetColumnSpan(_roleHint, 2);
        _roleHint.Margin = new Padding(0, 8, 0, 0);
        return layout;
    }

    private static Control BuildProtocolSection(
        string title,
        CheckBox enabled,
        TextBox listenHost,
        NumericUpDown listenPort,
        TextBox targetHost,
        NumericUpDown targetPort,
        NumericUpDown timeout,
        string timeoutLabel)
    {
        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 4,
            RowCount = 4,
            Margin = new Padding(0, 0, 0, 12),
            Padding = new Padding(0, 8, 0, 0),
            BackColor = Theme.Surface,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < 4; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        Label heading = new() { Text = title, AutoSize = true, Font = Theme.Ui(10.5F, FontStyle.Bold), ForeColor = Theme.Text, Margin = new Padding(0, 4, 0, 6) };
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 3);
        enabled.Anchor = AnchorStyles.Right;
        enabled.Margin = new Padding(0, 2, 0, 6);
        layout.Controls.Add(enabled, 3, 0);

        AddFieldRow(layout, 1, I18n.Get("ListenAddress"), listenHost, I18n.Get("ListenPort"), listenPort);
        AddFieldRow(layout, 2, I18n.Get("TargetAddress"), targetHost, I18n.Get("TargetPort"), targetPort);
        Label timeoutText = new() { Text = timeoutLabel, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Theme.Muted };
        layout.Controls.Add(timeoutText, 0, 3);
        timeout.Anchor = AnchorStyles.Left;
        layout.Controls.Add(timeout, 1, 3);
        return layout;
    }

    private static void AddFieldRow(TableLayoutPanel layout, int row, string leftLabel, Control leftControl, string rightLabel, Control rightControl)
    {
        Label left = new() { Text = leftLabel, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 8, 0) };
        Label right = new() { Text = rightLabel, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(14, 4, 8, 0) };
        leftControl.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        rightControl.Anchor = AnchorStyles.Left;
        layout.Controls.Add(left, 0, row);
        layout.Controls.Add(leftControl, 1, row);
        layout.Controls.Add(right, 2, row);
        layout.Controls.Add(rightControl, 3, row);
    }

    private Control BuildButtons()
    {
        Button save = CreateButton(I18n.Get("Save"), primary: true);
        Button cancel = CreateButton(I18n.Get("Cancel"), primary: false);
        save.Margin = new Padding(0);
        save.Click += (_, _) => SaveAndClose();
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
        cancel.Margin = new Padding(8, 0, 0, 0);
        FlowLayoutPanel buttons = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 0),
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(save);
        return buttons;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_roleHint is not null) FitEditor();
    }

    private void FitEditor()
    {
        Size available = Screen.FromControl(this).WorkingArea.Size - (Size - ClientSize);
        int D(int value) => DpiScale.Dip(DeviceDpi, value);
        foreach (Button button in new[] { (Button)AcceptButton!, (Button)CancelButton! })
            button.Size = new Size(D(96), Theme.ButtonHeight(button, 36));
        _roleCombo.Width = D(180);
        ClientSize = DpiScale.Fit(DeviceDpi, new Size(580, 520), available);
        _roleHint.MaximumSize = new Size(Math.Max(1, ClientSize.Width - DpiScale.Dip(DeviceDpi, 64)), 0);
        int contentHeight = Controls[0].GetPreferredSize(new Size(ClientSize.Width, 0)).Height;
        ClientSize = new Size(ClientSize.Width, Math.Min(available.Height, contentHeight + D(8)));
    }

    private void UpdateRoleHint()
    {
        _roleHint.Text = _roleCombo.SelectedIndex == 1
            ? I18n.Get("JoinHint")
            : I18n.Get("HostHint");
    }

    private void ApplyRoleDefaults()
    {
        if (_roleCombo.SelectedIndex == 1)
        {
            _tcpEnabled.Checked = false;
            _udpEnabled.Checked = false;
            _tcpTargetHost.Text = string.Empty;
            _udpTargetHost.Text = string.Empty;
            _tcpTargetPort.Value = 0;
            _udpTargetPort.Value = 0;
            return;
        }
        _tcpEnabled.Checked = true;
        _udpEnabled.Checked = true;
        if (string.IsNullOrWhiteSpace(_tcpTargetHost.Text)) _tcpTargetHost.Text = "127.0.0.1";
        if (string.IsNullOrWhiteSpace(_udpTargetHost.Text)) _udpTargetHost.Text = "127.0.0.1";
        if (_tcpTargetPort.Value == 0) _tcpTargetPort.Value = 27015;
        if (_udpTargetPort.Value == 0) _udpTargetPort.Value = 27015;
    }

    private void SaveAndClose()
    {
        string role = _roleCombo.SelectedIndex == 1 ? "join" : "host";
        BridgeSettings updated = new()
        {
            Role = role,
            LogLevel = _settings.LogLevel,
            LogFile = _settings.LogFile,
            StatusFile = _settings.StatusFile,
            DetectEnabled = _settings.DetectEnabled,
            DetectIntervalMs = _settings.DetectIntervalMs,
            DetectMinPort = _settings.DetectMinPort,
            DetectMaxPort = _settings.DetectMaxPort,
            ExcludePorts = _settings.ExcludePorts,
            SteamEnabled = true,
            SteamPromptOnJoin = true,
            LastJoinHost = _settings.LastJoinHost,
            LastJoinPort = _settings.LastJoinPort,
            UiMode = _settings.UiMode,
            Tcp = new EndpointSettings
            {
                Enabled = _tcpEnabled.Checked,
                ListenHost = _tcpListenHost.Text.Trim(),
                ListenPort = (int)_tcpListenPort.Value,
                TargetHost = string.IsNullOrWhiteSpace(_tcpTargetHost.Text) && role == "host" ? "127.0.0.1" : _tcpTargetHost.Text.Trim(),
                TargetPort = (int)_tcpTargetPort.Value,
                ConnectTimeoutMs = (int)_tcpConnectTimeout.Value,
                IdleTimeoutSec = _settings.Tcp.IdleTimeoutSec,
            },
            Udp = new EndpointSettings
            {
                Enabled = _udpEnabled.Checked,
                ListenHost = _udpListenHost.Text.Trim(),
                ListenPort = (int)_udpListenPort.Value,
                TargetHost = string.IsNullOrWhiteSpace(_udpTargetHost.Text) && role == "host" ? "127.0.0.1" : _udpTargetHost.Text.Trim(),
                TargetPort = (int)_udpTargetPort.Value,
                IdleTimeoutSec = (int)_udpIdleTimeout.Value,
                ConnectTimeoutMs = _settings.Udp.ConnectTimeoutMs,
            },
        };
        List<string> errors = BridgeConfigFile.Validate(updated);
        if (errors.Count > 0)
        {
            UiDialogs.ShowError(this, I18n.Get("SaveConfigFailed"), string.Join(Environment.NewLine, errors), TaskDialogIcon.Warning);
            return;
        }
        try
        {
            BridgeConfigFile.Save(_configPath, updated);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            UiDialogs.ShowError(this, I18n.Get("SaveConfigFailed"), ex.Message);
        }
    }

    private static CheckBox CreateCheckBox(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Theme.Text,
        AccessibleName = text,
    };

    private static TextBox CreateTextBox() => new()
    {
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        Margin = new Padding(0, 2, 0, 4),
    };

    private static OptionalPortBox CreateOptionalPort() => new()
    {
        Width = 110,
        Minimum = 0,
        Maximum = 65535,
        ThousandsSeparator = false,
        Margin = new Padding(0, 2, 0, 4),
        AccessibleName = I18n.Get("TargetPort"),
    };

    private static NumericUpDown CreateNumber(int value, int minimum = 1, int maximum = 65535) => new()
    {
        Minimum = minimum,
        Maximum = maximum,
        Value = value,
        Width = 110,
        ThousandsSeparator = false,
        Margin = new Padding(0, 2, 0, 4),
    };

    private static Button CreateButton(string text, bool primary)
    {
        Button button = new()
        {
            Text = text,
            Width = 96,
            Height = 34,
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Theme.Accent : Theme.Surface,
            ForeColor = primary ? Theme.AccentText : Theme.Text,
            Font = Theme.Ui(9.25F, primary ? FontStyle.Bold : FontStyle.Regular),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            AccessibleName = text,
        };
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = primary ? Theme.Accent : Theme.Border;
        button.FlatAppearance.MouseOverBackColor = primary ? Theme.AccentHover : Theme.Hover;
        button.FlatAppearance.MouseDownBackColor = primary ? Theme.AccentPressed : Theme.Pressed;
        return button;
    }

    private sealed class OptionalPortBox : NumericUpDown
    {
        protected override void UpdateEditText()
        {
            if (Value == 0)
            {
                Text = string.Empty;
                return;
            }
            base.UpdateEditText();
        }
    }
}
