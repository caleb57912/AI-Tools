using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// ===================== VARIABLES =====================
static class Theme
{
    public const string FontName = "Segoe UI";
    public const float FontSize = 9.75f;
    public const int CornerRadius = 8;
    public static readonly Color Page = Color.FromArgb(241, 244, 249);
    public static readonly Color Surface = Color.White;
    public static readonly Color Line = Color.FromArgb(217, 223, 232);
    public static readonly Color Ink = Color.FromArgb(28, 35, 51);
    public static readonly Color Muted = Color.FromArgb(91, 102, 122);
    public static readonly Color Accent = Color.FromArgb(63, 81, 214);
    public static readonly Color AccentHover = Color.FromArgb(49, 64, 184);
    public static readonly Color Soft = Color.FromArgb(232, 236, 252);
    public static readonly Color Fail = Color.FromArgb(198, 40, 40);
    public static readonly Color Report = Color.FromArgb(240, 150, 40);
    public static readonly Color MyGlue = Color.FromArgb(27, 178, 160);
    public static readonly Color LastPass = Color.FromArgb(208, 32, 45);

    // Grow fixed sizes to match the Windows display scale
    static readonly float DisplayScale = ReadDisplayScale();
    public static int Scale(int size) => (int)Math.Round(size * DisplayScale);
    public static Padding Pad(int all) => new Padding(Scale(all));
    public static Padding Pad(int left, int top, int right, int bottom) => new Padding(Scale(left), Scale(top), Scale(right), Scale(bottom));

    static float ReadDisplayScale()
    {
        using (var screen = Graphics.FromHwnd(IntPtr.Zero)) return screen.DpiX / 96f;
    }

    public static Font MakeFont(float size, FontStyle style = FontStyle.Regular) => new Font(FontName, size, style);

    public static GraphicsPath Rounded(RectangleF box, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(box.Width, box.Height));
        var path = new GraphicsPath();
        path.AddArc(box.X, box.Y, d, d, 180, 90);
        path.AddArc(box.Right - d, box.Y, d, d, 270, 90);
        path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
        path.AddArc(box.X, box.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // Paint a rounded box over the color of whatever is behind it
    public static void PaintBox(Graphics graphics, Control control, Color fill, Color border)
    {
        graphics.Clear(control.Parent == null ? Page : control.Parent.BackColor);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Rounded(new RectangleF(0.5f, 0.5f, control.Width - 1.5f, control.Height - 1.5f), Scale(CornerRadius)))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(border))
        {
            graphics.FillPath(brush, path);
            graphics.DrawPath(pen, path);
        }
    }
}
// =====================================================

// Text box with a rounded border
class Field : Panel
{
    public readonly TextBox Box = new TextBox { BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, BackColor = Theme.Surface, ForeColor = Theme.Ink };

    public Field(int lines = 1)
    {
        Box.Multiline = lines > 1;
        Box.AcceptsReturn = lines > 1;
        Box.ScrollBars = lines > 1 ? ScrollBars.Vertical : ScrollBars.None;
        BackColor = Theme.Surface;
        Padding = Theme.Pad(8, 6, 6, 5);
        Height = Theme.Scale(lines > 1 ? 18 * lines + 14 : 30);
        Dock = lines > 1 ? DockStyle.Fill : DockStyle.None;
        Anchor = lines > 1 ? Anchor : AnchorStyles.Left;
        Margin = Theme.Pad(0, 2, lines > 1 ? 0 : 10, 6);
        ResizeRedraw = true;
        Controls.Add(Box);
        Box.Enter += (s, e) => Invalidate();
        Box.Leave += (s, e) => Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e) => Theme.PaintBox(e.Graphics, this, Theme.Surface, Box.Focused ? Theme.Accent : Theme.Line);
}

// Flat rounded button; primary buttons are filled with the accent color
class RoundButton : Button
{
    readonly bool primary;
    bool hovering;

    public RoundButton(string text, bool primary)
    {
        this.primary = primary;
        Text = text;
        AutoSize = true;
        Padding = Theme.Pad(12, 5, 12, 5);
        Margin = Theme.Pad(0, 2, 8, 4);
        Cursor = Cursors.Hand;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { hovering = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovering = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var fill = !Enabled ? Theme.Page : primary ? (hovering ? Theme.AccentHover : Theme.Accent) : hovering ? Theme.Soft : Theme.Surface;
        var ink = !Enabled ? Color.FromArgb(150, 159, 176) : primary ? Color.White : Theme.Accent;
        var border = !Enabled ? Theme.Line : Focused ? Theme.Ink : primary ? fill : Theme.Line;
        Theme.PaintBox(e.Graphics, this, fill, border);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

// Small dropdown with a colored badge for each list
class BadgeDropDown : ComboBox
{
    readonly Func<object, Color> getColor;

    public BadgeDropDown(Func<object, Color> getColor)
    {
        this.getColor = getColor;
        DrawMode = DrawMode.OwnerDrawFixed;
        DropDownStyle = ComboBoxStyle.DropDownList;
        FlatStyle = FlatStyle.Flat;
        ItemHeight = Theme.Scale(26);
        BackColor = Theme.Soft;
        Width = Theme.Scale(125);
        Anchor = AnchorStyles.Left;
        Margin = Theme.Pad(0, 2, 10, 4);
        Cursor = Cursors.Hand;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool highlighted = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
        using (var back = new SolidBrush(highlighted ? Theme.Soft : (e.State & DrawItemState.ComboBoxEdit) != 0 ? BackColor : Theme.Surface)) e.Graphics.FillRectangle(back, e.Bounds);

        // Draw a badge with a smiling face
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float size = e.Bounds.Height - 6, x = e.Bounds.X + 4, y = e.Bounds.Y + 3;
        using (var path = Theme.Rounded(new RectangleF(x, y, size, size), size * 0.3f))
        using (var brush = new SolidBrush(getColor(Items[e.Index]))) e.Graphics.FillPath(brush, path);
        float eye = size * 0.15f;
        e.Graphics.FillEllipse(Brushes.White, x + size * 0.27f, y + size * 0.3f, eye, eye);
        e.Graphics.FillEllipse(Brushes.White, x + size * 0.58f, y + size * 0.3f, eye, eye);
        using (var smile = new Pen(Color.White, size * 0.09f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) e.Graphics.DrawArc(smile, x + size * 0.28f, y + size * 0.32f, size * 0.44f, size * 0.42f, 20, 140);

        var textBox = new Rectangle((int)(x + size) + 8, e.Bounds.Y, e.Bounds.Width - (int)size - 14, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, Items[e.Index].ToString(), Font, textBox, Theme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine);
    }
}
