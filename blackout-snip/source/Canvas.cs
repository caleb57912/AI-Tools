using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

enum Tool { Box, Brush, Crop }

// Shows one page and turns mouse drags into erasing or cropping. The wheel zooms, and dragging with the right button moves around.
class Canvas : Control
{
    // ===================== VARIABLES =====================
    const double LargestZoom = 12, ZoomStep = 1.25;

    // How strongly "Show faint marks" lifts dark areas
    const int FaintBoost = 8;
    static readonly float BrushSize = Theme.Scale(40);
    const int SmallestCrop = 5;
    // =====================================================

    public Tool Tool = Tool.Box;
    public string EmptyText = "";

    // Hands each mark to the open file, which draws it and remembers it
    public event Action<Action<Picture>> Edited;

    readonly List<Point> drag = new List<Point>();
    Picture picture;
    Bitmap view;
    Rectangle place;
    Point panFrom;
    bool panning, showFaint;
    double zoom = 1;

    public Canvas()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Page;
        Dock = DockStyle.Fill;
    }

    public Picture Picture
    {
        get => picture;
        set
        {
            picture = value;
            zoom = 1;
            Cursor = picture == null ? Cursors.Default : Cursors.Cross;
            RefreshView();
        }
    }

    // Lighten dark areas on screen only, so writing that shows through a marker is easy to spot
    public bool ShowFaint
    {
        get => showFaint;
        set { showFaint = value; RefreshView(); }
    }

    // Drop the current drag without erasing anything
    public void CancelDrag()
    {
        drag.Clear();
        Invalidate();
    }

    // Redraw the on-screen copy from the current pixels, shrunk to fit unless zoomed in
    void RefreshView(Point? focus = null)
    {
        if (view != null) view.Dispose();
        view = null;
        drag.Clear();
        Invalidate();
        if (picture == null || Width < 1 || Height < 1) return;
        double scale = zoom * Math.Min(1, Math.Min((double)Width / picture.Width, (double)Height / picture.Height));
        var size = new Size(Math.Max(1, (int)(picture.Width * scale)), Math.Max(1, (int)(picture.Height * scale)));

        // Keep the spot under the mouse still while zooming
        var spot = focus ?? new Point(Width / 2, Height / 2);
        int left = place.Width == 0 ? 0 : spot.X - (int)((double)(spot.X - place.X) * size.Width / place.Width);
        int top = place.Height == 0 ? 0 : spot.Y - (int)((double)(spot.Y - place.Y) * size.Height / place.Height);
        place = new Rectangle(Fit(left, size.Width, Width), Fit(top, size.Height, Height), size.Width, size.Height);
        view = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(view))
        {
            graphics.Clear(BackColor);
            graphics.InterpolationMode = scale < 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(picture.Image, place, picture.Bounds, GraphicsUnit.Pixel);
        }
        if (showFaint) BoostView();
    }

    // Center a page that fits, and don't let a bigger one be dragged out of sight
    static int Fit(int start, int size, int room) => size <= room ? (room - size) / 2 : Math.Max(room - size, Math.Min(0, start));

    void BoostView()
    {
        var data = view.LockBits(new Rectangle(Point.Empty, view.Size), System.Drawing.Imaging.ImageLockMode.ReadWrite, view.PixelFormat);
        var bytes = new byte[data.Stride * data.Height];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)Math.Min(255, bytes[i] * FaintBoost);
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
        view.UnlockBits(data);
    }

    // The wheel only reaches the control that has the focus
    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        if (picture != null) Focus();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (picture == null || drag.Count > 0) return;
        zoom = Math.Max(1, Math.Min(LargestZoom, e.Delta > 0 ? zoom * ZoomStep : zoom / ZoomStep));
        RefreshView(e.Location);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RefreshView();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (picture == null) return;
        drag.Clear();
        panning = e.Button == MouseButtons.Right;
        panFrom = e.Location;
        if (e.Button == MouseButtons.Left) drag.Add(e.Location);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (panning)
        {
            place.Offset(e.X - panFrom.X, e.Y - panFrom.Y);
            panFrom = e.Location;
            RefreshView();
            return;
        }
        if (drag.Count == 0) return;
        drag.Add(e.Location);
        Invalidate();
    }

    // Letting go of the mouse is what erases
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        panning = false;
        if (drag.Count == 0 || e.Button != MouseButtons.Left) return;
        drag.Add(e.Location);
        var edit = MakeEdit();
        if (edit != null && Edited != null) Edited(edit);
        RefreshView();
    }

    // Turn the drag into a change measured in the picture's own pixels
    Action<Picture> MakeEdit()
    {
        double across = (double)picture.Width / place.Width, down = (double)picture.Height / place.Height;
        if (Tool == Tool.Brush)
        {
            var points = drag.Select(p => new PointF((float)((p.X + 0.5 - place.X) * across), (float)((p.Y + 0.5 - place.Y) * down))).ToList();
            float radius = (float)(BrushSize / 2 * Math.Max(across, down));
            return page => page.EraseStroke(points, radius);
        }

        // Round a box outward so it erases every pixel it touches, and a crop inward so nothing outside it is kept
        var box = DragBox();
        if (box.Width < 1 || box.Height < 1) return null;
        double left = (box.Left - place.X) * across, top = (box.Top - place.Y) * down;
        double right = (box.Right - place.X) * across, bottom = (box.Bottom - place.Y) * down;
        if (Tool == Tool.Box)
        {
            var erased = Rectangle.FromLTRB((int)Math.Floor(left), (int)Math.Floor(top), (int)Math.Ceiling(right), (int)Math.Ceiling(bottom));
            return page => page.EraseBox(erased);
        }

        // A plain click is not a crop, however much of the picture one point on the screen covers
        if (box.Width < Theme.Scale(SmallestCrop) || box.Height < Theme.Scale(SmallestCrop)) return null;
        var kept = Rectangle.FromLTRB((int)Math.Ceiling(left), (int)Math.Ceiling(top), (int)Math.Floor(right), (int)Math.Floor(bottom));
        if (kept.Width < SmallestCrop || kept.Height < SmallestCrop) return null;
        return page => page.Crop(kept);
    }

    // The dragged box in window coordinates, limited to the picture
    Rectangle DragBox()
    {
        Point a = drag[0], b = drag[drag.Count - 1];
        var box = Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1);
        box.Intersect(place);
        return box;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        if (view == null)
        {
            TextRenderer.DrawText(e.Graphics, EmptyText, Font, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }
        e.Graphics.DrawImageUnscaled(view, 0, 0);
        if (drag.Count == 0) return;

        // Preview what letting go of the mouse will do
        e.Graphics.SetClip(place);
        if (Tool == Tool.Brush)
        {
            using (var pen = new Pen(Color.Black, BrushSize) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                if (drag.Distinct().Skip(1).Any()) e.Graphics.DrawLines(pen, drag.ToArray());
                else e.Graphics.FillEllipse(Brushes.Black, drag[0].X - BrushSize / 2, drag[0].Y - BrushSize / 2, BrushSize, BrushSize);
            return;
        }
        var box = DragBox();
        if (Tool == Tool.Box) e.Graphics.FillRectangle(Brushes.Black, box);
        else
        {
            e.Graphics.ExcludeClip(box);
            using (var shade = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) e.Graphics.FillRectangle(shade, place);
            e.Graphics.SetClip(place);
        }
        using (var pen = new Pen(Theme.Accent, 2)) e.Graphics.DrawRectangle(pen, box);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && view != null) view.Dispose();
        base.Dispose(disposing);
    }
}
