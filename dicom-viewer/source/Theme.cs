using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// ===================== VARIABLES =====================
static class Theme
{
    public const string AppName = "DICOM Viewer", Version = "1.3.0";
    public static readonly Color Back = Color.FromArgb(22, 26, 33), Panel = Color.FromArgb(31, 36, 45), Raised = Color.FromArgb(44, 51, 63), Line = Color.FromArgb(58, 66, 80);
    public static readonly Color Ink = Color.FromArgb(226, 232, 240), Muted = Color.FromArgb(150, 160, 176), Accent = Color.FromArgb(76, 130, 246), Warn = Color.FromArgb(255, 170, 96), Bad = Color.FromArgb(255, 122, 122), Good = Color.FromArgb(110, 214, 150);
    public static readonly Font Text = new Font("Segoe UI", 9.75f), Small = new Font("Segoe UI", 8.5f), Title = new Font("Segoe UI Semibold", 17f), Head = new Font("Segoe UI Semibold", 11f);
    static readonly float Dpi = ReadDpi();
    // =====================================================

    static float ReadDpi() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f; }
    public static int S(int size) { return (int)Math.Round(size * Dpi); }

    public static Button Button(string text, bool main, Action click)
    {
        var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlatStyle = FlatStyle.Flat, BackColor = main ? Accent : Raised, ForeColor = main ? Color.White : Ink, Font = Text, Padding = new Padding(S(8), S(3), S(8), S(3)), Margin = new Padding(0, S(3), S(6), S(3)), UseVisualStyleBackColor = false, UseMnemonic = false };
        b.FlatAppearance.BorderSize = 0;
        if (click != null) b.Click += (s, e) => click();
        return b;
    }

    public static Label Label(string text, Font font, Color color, int width)
    {
        var l = new Label { Text = text, Font = font, ForeColor = color, AutoSize = true, Margin = new Padding(0, S(3), 0, S(3)), UseMnemonic = false, BackColor = Color.Transparent };
        if (width > 0) l.MaximumSize = new Size(width, 0);
        return l;
    }

    public static TextBox Box(int width)
    {
        return new TextBox { Width = width, Font = new Font("Segoe UI", 11f), BackColor = Raised, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, S(3), 0, S(8)) };
    }

    public static FlowLayoutPanel Flow(bool down)
    {
        return new FlowLayoutPanel { FlowDirection = down ? FlowDirection.TopDown : FlowDirection.LeftToRight, WrapContents = !down, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.Transparent, Margin = new Padding(0) };
    }
}

// Every window of the app: dark title bar and icon
class AppWindow : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);

    public AppWindow() { using (var icon = typeof(AppWindow).Assembly.GetManifestResourceStream("app.ico")) if (icon != null) Icon = new Icon(icon); }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); int dark = 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4); }
}

class DarkColors : ProfessionalColorTable
{
    public override Color ToolStripGradientBegin { get { return Theme.Panel; } }
    public override Color ToolStripGradientMiddle { get { return Theme.Panel; } }
    public override Color ToolStripGradientEnd { get { return Theme.Panel; } }
    public override Color ToolStripBorder { get { return Theme.Panel; } }
    public override Color ToolStripDropDownBackground { get { return Theme.Raised; } }
    public override Color ImageMarginGradientBegin { get { return Theme.Raised; } }
    public override Color ImageMarginGradientMiddle { get { return Theme.Raised; } }
    public override Color ImageMarginGradientEnd { get { return Theme.Raised; } }
    public override Color MenuItemSelected { get { return Theme.Accent; } }
    public override Color MenuItemBorder { get { return Theme.Accent; } }
    public override Color MenuBorder { get { return Theme.Line; } }
    public override Color MenuItemSelectedGradientBegin { get { return Theme.Accent; } }
    public override Color MenuItemSelectedGradientEnd { get { return Theme.Accent; } }
    public override Color ButtonSelectedGradientBegin { get { return Theme.Raised; } }
    public override Color ButtonSelectedGradientMiddle { get { return Theme.Raised; } }
    public override Color ButtonSelectedGradientEnd { get { return Theme.Raised; } }
    public override Color ButtonSelectedBorder { get { return Theme.Line; } }
    public override Color ButtonPressedGradientBegin { get { return Theme.Accent; } }
    public override Color ButtonPressedGradientMiddle { get { return Theme.Accent; } }
    public override Color ButtonPressedGradientEnd { get { return Theme.Accent; } }
    public override Color ButtonCheckedGradientBegin { get { return Theme.Accent; } }
    public override Color ButtonCheckedGradientMiddle { get { return Theme.Accent; } }
    public override Color ButtonCheckedGradientEnd { get { return Theme.Accent; } }
    public override Color ButtonCheckedHighlight { get { return Theme.Accent; } }
    public override Color CheckBackground { get { return Theme.Accent; } }
    public override Color CheckSelectedBackground { get { return Theme.Accent; } }
    public override Color SeparatorDark { get { return Theme.Line; } }
    public override Color SeparatorLight { get { return Theme.Line; } }
    public override Color OverflowButtonGradientBegin { get { return Theme.Raised; } }
    public override Color OverflowButtonGradientMiddle { get { return Theme.Raised; } }
    public override Color OverflowButtonGradientEnd { get { return Theme.Raised; } }
}

class DarkRenderer : ToolStripProfessionalRenderer
{
    public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Theme.Ink : Theme.Muted; base.OnRenderItemText(e); }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Theme.Ink; base.OnRenderArrow(e); }
}

// Small dialog in the app's colors: a title, some content and buttons
class Dialog : AppWindow
{
    public readonly FlowLayoutPanel Body = Theme.Flow(true), Buttons = Theme.Flow(false);

    public Dialog(string title)
    {
        Text = title; Font = Theme.Text; BackColor = Theme.Panel; ForeColor = Theme.Ink; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Padding = new Padding(Theme.S(18));
        var all = Theme.Flow(true); Buttons.Margin = new Padding(0, Theme.S(12), 0, 0);
        all.Controls.Add(Body); all.Controls.Add(Buttons); all.Location = new Point(Theme.S(18), Theme.S(18)); Controls.Add(all);
    }

    public Button Add(string text, bool main, DialogResult result)
    {
        var b = Theme.Button(text, main, null); b.DialogResult = result; Buttons.Controls.Add(b);
        if (main) AcceptButton = b; if (result == DialogResult.Cancel) CancelButton = b;
        return b;
    }

    public static bool Ask(IWin32Window owner, string title, string text, string yes)
    {
        using (var d = new Dialog(title))
        {
            d.Body.Controls.Add(Theme.Label(text, Theme.Text, Theme.Ink, Theme.S(460)));
            var ok = d.Add(yes, false, DialogResult.OK); var no = d.Add("Cancel", true, DialogResult.Cancel); d.ActiveControl = no;
            return d.ShowDialog(owner) == DialogResult.OK;
        }
    }

    // Shows several buttons and returns the number of the one that was clicked. Closing the window counts as the last one.
    public static int Choose(IWin32Window owner, string title, string text, params string[] choices)
    {
        using (var d = new Dialog(title))
        {
            int picked = choices.Length - 1; d.Body.Controls.Add(Theme.Label(text, Theme.Text, Theme.Ink, Theme.S(460)));
            for (int i = 0; i < choices.Length; i++) { int n = i; d.Add(choices[i], i == 0, i == choices.Length - 1 ? DialogResult.Cancel : DialogResult.OK).Click += (s, e) => picked = n; }
            d.ShowDialog(owner); return picked;
        }
    }

    public static void Tell(IWin32Window owner, string title, string text)
    {
        using (var d = new Dialog(title))
        {
            var box = new TextBox { Multiline = true, ReadOnly = true, Text = text.Replace("\r", "").Replace("\n", "\r\n"), BorderStyle = BorderStyle.None, BackColor = Theme.Panel, ForeColor = Theme.Ink, Width = Theme.S(500), TabStop = false };
            int need = TextRenderer.MeasureText(box.Text, Theme.Text, new Size(box.Width - Theme.S(20), 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height + Theme.S(12);
            box.Height = Math.Min(need, Theme.S(380)); if (need > box.Height) box.ScrollBars = ScrollBars.Vertical;
            d.Body.Controls.Add(box); d.Add("OK", true, DialogResult.OK); d.ShowDialog(owner);
        }
    }

    public static string Input(IWin32Window owner, string title, string label, string value)
    {
        using (var d = new Dialog(title))
        {
            var box = Theme.Box(Theme.S(420)); box.Text = value;
            d.Body.Controls.Add(Theme.Label(label, Theme.Text, Theme.Ink, Theme.S(420))); d.Body.Controls.Add(box);
            d.Add("OK", true, DialogResult.OK); d.Add("Cancel", false, DialogResult.Cancel); d.ActiveControl = box;
            return d.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
        }
    }
}
