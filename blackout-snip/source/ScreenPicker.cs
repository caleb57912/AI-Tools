using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Freezes the screen and lets you drag over the part you want
class ScreenPicker : Form
{
    // ===================== VARIABLES =====================
    const string Hint = "Drag over the area you want. Press Esc to cancel.";
    const int SmallestSnip = 5;
    static readonly Color Shade = Color.FromArgb(120, 0, 0, 0);
    // =====================================================

    readonly Picture screen;
    readonly Rectangle area;
    readonly Font hintFont = Theme.MakeFont(13, FontStyle.Bold);
    Point start;
    Rectangle selection;
    bool dragging;

    // Returns the chosen part of the screen, or null if cancelled
    public static Picture Pick()
    {
        // Work in real pixels, so monitors with different display scales line up and stay sharp
        var previous = IntPtr.Zero;
        try { previous = SetThreadDpiAwarenessContext(PerMonitorV2); } catch (EntryPointNotFoundException) { }
        Picture screen = null;
        try
        {
            var area = new Rectangle(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
            screen = Picture.FromScreen(area);
            using (var picker = new ScreenPicker(screen, area))
            {
                if (picker.ShowDialog() != DialogResult.OK) { screen.Dispose(); return null; }
                screen.Crop(picker.selection);
                return screen;
            }
        }
        catch
        {
            if (screen != null) screen.Dispose();
            throw;
        }
        finally { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }

    ScreenPicker(Picture screen, Rectangle area)
    {
        this.screen = screen;
        this.area = area;
        Text = "Pick an area";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        Bounds = area;
    }

    protected override void OnShown(EventArgs e)
    {
        Bounds = area;
        Activate();
        base.OnShown(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) { DialogResult = DialogResult.Cancel; return; }
        dragging = true;
        start = e.Location;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!dragging) return;
        var before = selection;
        selection = Rectangle.FromLTRB(Math.Min(start.X, e.X), Math.Min(start.Y, e.Y), Math.Max(start.X, e.X) + 1, Math.Max(start.Y, e.Y) + 1);

        // Repaint only the part that changed
        var changed = before.IsEmpty ? selection : Rectangle.Union(before, selection);
        changed.Inflate(4, 4);
        Invalidate(changed);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging || e.Button != MouseButtons.Left) return;
        dragging = false;
        selection.Intersect(screen.Bounds);
        if (selection.Width >= SmallestSnip && selection.Height >= SmallestSnip) { DialogResult = DialogResult.OK; return; }

        // A plain click is not a snip, so wait for another drag
        selection = Rectangle.Empty;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        // Show the frozen screen, darkened everywhere except the selection
        e.Graphics.DrawImage(screen.Image, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);
        using (var shade = new SolidBrush(Shade))
        using (var outside = new Region(e.ClipRectangle))
        {
            outside.Exclude(selection);
            e.Graphics.FillRegion(shade, outside);
        }
        if (!selection.IsEmpty) using (var pen = new Pen(Theme.Accent, 2)) e.Graphics.DrawRectangle(pen, selection);
        if (dragging) return;

        // Put the hint at the top of the main monitor
        var size = TextRenderer.MeasureText(Hint, hintFont);
        var box = new Rectangle((GetSystemMetrics(0) - size.Width) / 2 - area.X - 16, 40 - area.Y, size.Width + 32, size.Height + 20);
        using (var back = new SolidBrush(Theme.Ink)) e.Graphics.FillRectangle(back, box);
        TextRenderer.DrawText(e.Graphics, Hint, hintFont, box, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    // Keep covering every monitor when Windows suggests a new size for a different display scale
    protected override void WndProc(ref Message m)
    {
        const int DisplayScaleChanged = 0x02E0;
        if (m.Msg != DisplayScaleChanged) base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) hintFont.Dispose();
        base.Dispose(disposing);
    }

    static readonly IntPtr PerMonitorV2 = new IntPtr(-4);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
}
