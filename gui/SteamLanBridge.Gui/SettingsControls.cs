using System.Drawing.Drawing2D;

namespace SteamLanBridge.Gui;

internal sealed class GearButton : Button
{
    public GearButton()
    {
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = Theme.Hover;
        FlatAppearance.MouseDownBackColor = Theme.Pressed;
        BackColor = Theme.Window;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var save = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(Width / 2f, Height / 2f);
        float scale = Math.Min(Width, Height) / 36f;
        g.ScaleTransform(scale, scale);
        using var gear = new GraphicsPath(FillMode.Alternate);
        var points = new List<PointF>();
        for (int tooth = 0; tooth < 8; tooth++) {
            foreach (var (offset, radius) in new[] { (-.34, 8.0), (-.18, 10.4), (.18, 10.4), (.34, 8.0) }) {
                double angle = (tooth + offset) * Math.PI / 4;
                points.Add(new PointF((float)(radius * Math.Cos(angle)), (float)(radius * Math.Sin(angle))));
            }
        }
        gear.AddPolygon(points.ToArray());
        gear.AddEllipse(-3.8f, -3.8f, 7.6f, 7.6f);
        using var ink = new SolidBrush(Theme.Muted);
        g.FillPath(ink, gear);
        g.Restore(save);
    }
}

internal sealed class SettingsSection : Panel
{
    private readonly TableLayoutPanel _rows = new() {
        Dock = DockStyle.Top, ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink
    };

    public SettingsSection(int dpi)
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Surface;
        ForeColor = Theme.Text;
        AutoScroll = true;
        int inset = DpiScale.Dip(dpi, 17);
        Padding = new Padding(inset, inset / 2, inset, inset);
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(_rows);
    }

    public T Field<T>(T control, bool stretch = true) where T : Control
    {
        if (stretch) control.Dock = DockStyle.Top;
        else control.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        control.Margin = new Padding(3, 5, 3, 6);
        if (control is TextBox or ComboBox or ListBox) {
            control.BackColor = Theme.SurfaceMuted;
            control.ForeColor = Theme.Text;
        }
        _rows.Controls.Add(control, 0, _rows.RowCount++);
        return control;
    }

    public Label Caption(string text, bool title = false) => Field(new Label {
        AutoSize = true, Text = text, UseMnemonic = false, ForeColor = title ? Theme.Text : Theme.Muted,
        Font = title ? Theme.Ui(10, FontStyle.Bold) : Theme.Ui(9)
    });

    public CheckBox Toggle(string text, bool value) => Field(new CheckBox {
        AutoSize = true, Text = text, Checked = value, UseMnemonic = false, Cursor = Cursors.Hand
    });

    public ComboBox Choice(string label, int selected, params string[] choices)
    {
        Caption(label, true);
        var select = Field(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = label });
        select.Items.AddRange(choices);
        select.SelectedIndex = selected;
        return select;
    }

    public static Button Button(string label, bool primary = false)
    {
        var button = new Button {
            Text = label, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlatStyle = FlatStyle.Flat,
            Padding = new Padding(10, 4, 10, 4), Cursor = Cursors.Hand, UseVisualStyleBackColor = false,
            ForeColor = primary ? Theme.AccentText : Theme.Link,
            BackColor = primary ? Theme.Accent : Theme.Surface
        };
        button.FlatAppearance.BorderColor = primary ? Theme.Accent : Theme.Border;
        button.FlatAppearance.MouseOverBackColor = primary ? Theme.AccentHover : Theme.Hover;
        button.FlatAppearance.MouseDownBackColor = primary ? Theme.AccentPressed : Theme.Pressed;
        return button;
    }

    public Button Action(string label) => Field(Button(label), false);
}
