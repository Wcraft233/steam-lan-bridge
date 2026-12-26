using System.Drawing.Drawing2D;

namespace SteamLanBridge.Gui;

internal sealed class SearchBox : UserControl
{
    private readonly TextBox _input;
    private readonly PictureBox _icon;
    private int _iconDpi = -1;

    public SearchBox()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Surface;
        Margin = new Padding(0);
        TabStop = false;

        _input = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.Ui(9.25F),
        };
        _icon = new PictureBox
        {
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Theme.Surface,
            TabStop = false,
        };
        _input.TextChanged += (_, _) => OnTextChanged(EventArgs.Empty);
        _input.Enter += (_, _) => Invalidate();
        _input.Leave += (_, _) => Invalidate();
        _icon.Click += (_, _) => _input.Focus();
        Controls.Add(_input);
        Controls.Add(_icon);
    }

    public new string Text
    {
        get => _input.Text;
        set => _input.Text = value;
    }

    public void ApplyLanguage()
    {
        AccessibleName = _input.AccessibleName = I18n.Get("Search");
        _input.PlaceholderText = I18n.Get("SearchPlaceholder");
    }

    public void FocusInput()
    {
        _input.Focus();
        _input.SelectAll();
    }

    public override Size GetPreferredSize(Size proposedSize) =>
        new(0, Math.Max(DpiScale.Dip(DeviceDpi, 34), (_input?.PreferredHeight ?? Font.Height) + DpiScale.Dip(DeviceDpi, 12)));

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_input is null || _icon is null) return;
        if (_iconDpi != DeviceDpi)
        {
            _iconDpi = DeviceDpi;
            Image? previous = _icon.Image;
            _icon.Image = UiIcons.Load("search", DpiScale.Dip(DeviceDpi, 16));
            previous?.Dispose();
        }
        int iconSize = DpiScale.Dip(DeviceDpi, 16);
        int padding = DpiScale.Dip(DeviceDpi, 10);
        int gap = DpiScale.Dip(DeviceDpi, 7);
        _icon.SetBounds(padding, Math.Max(0, (Height - iconSize) / 2), iconSize, iconSize);
        int textLeft = _icon.Right + gap;
        int inputHeight = _input.PreferredHeight;
        _input.SetBounds(textLeft, Math.Max(0, (Height - inputHeight) / 2),
                         Math.Max(1, Width - textLeft - padding), inputHeight);
        UpdateRegion();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using GraphicsPath path = RoundedRect(
            new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)),
            Math.Max(2, DpiScale.For(this, 6)));
        using Pen pen = new(_input.Focused ? Theme.Accent : Theme.Border, 1.0F);
        e.Graphics.DrawPath(pen, path);
    }

    private void UpdateRegion()
    {
        if (Width <= 0 || Height <= 0) return;
        using GraphicsPath path = RoundedRect(ClientRectangle, Math.Max(2, DpiScale.For(this, 6)));
        Region? previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int diameter = Math.Max(1, radius * 2);
        GraphicsPath path = new();
        if (diameter > Math.Min(bounds.Width, bounds.Height))
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
