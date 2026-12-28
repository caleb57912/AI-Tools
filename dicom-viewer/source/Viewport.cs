using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

enum Tool { Scroll, Window, Zoom, Pan, Magnify, Locate, Length, Angle, Cobb, Ellipse, Box, Arrow, Text, Probe }

// Shows one stack of images, with the mouse tools and measurements
class Viewport : Control
{
    // ===================== VARIABLES =====================
    static readonly Color Ink = Color.FromArgb(222, 228, 236), MarkColor = Color.FromArgb(255, 214, 64), PickedColor = Color.FromArgb(90, 220, 255), LineColor = Color.FromArgb(80, 210, 120), WarnColor = Color.FromArgb(255, 150, 90);
    const float MagnifyBy = 2.5f; const int MagnifySize = 230;
    // =====================================================

    public Stack Stack; public int Index;
    public double Center { get; set; }
    public double WindowWidth { get; set; }
    public bool Inverted, UseVoiLut, Smooth = true;
    public float Zoom = 1; public PointF Pan; public int Turn; public bool FlipH, FlipV;   // Turn: quarter turns clockwise
    public Tool Tool = Tool.Scroll;
    public bool Active, ShowText = true, HideNames, ShowMarks = true, ShowOverlay = true; public string Colors = "Gray";
    public string Message = "Double-click a series on the left to show it here";
    public Dictionary<string, List<Mark>> Marks = new Dictionary<string, List<Mark>>();
    public Func<string, bool> IsKeyImage = k => false;
    public PointF[] CrossLine; public PointF? CrossPoint;     // drawn from another viewport, in image pixels

    public event Action<Viewport> Activated, Scrolled, WindowChanged, Moved;
    public event Action<Viewport, string> MarksChanged;       // the image whose measurements changed
    public event Action<Viewport, Vec> Located;
    public Func<string, string> AskText = t => t;

    Bitmap picture; Mark picked, drawing; int grabbed = -1; bool started; Point last, down; MouseButtons held; bool dragged; double scrollRest; Point? hover;

    public Viewport()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.Black; AllowDrop = true; TabStop = true;
    }

    public Frame Current { get { return Stack != null && Index >= 0 && Index < Stack.Count ? Stack[Index] : null; } }

    public void Show(Stack s, int index)
    {
        bool same = s != null && Stack != null && s.SeriesUid == Stack.SeriesUid;
        Stack = s; Index = s == null ? 0 : Math.Max(0, Math.Min(s.Count - 1, index)); picked = drawing = null; CrossLine = null; CrossPoint = null;
        if (s != null)
        {
            var f = Current;
            if (!same) { Inverted = false; FileWindow(f); }
            Fit();
        }
        Redraw();
    }

    // Brightness and contrast as the file asks for
    public void FileWindow(Frame f)
    {
        if (f.Raw == null) return;
        double c, w; f.DefaultWindow(out c, out w); Center = c; WindowWidth = w; UseVoiLut = f.VoiLut != null && f.Centers.Length == 0;
    }

    public void Fit() { Zoom = 1; Pan = PointF.Empty; Turn = 0; FlipH = FlipV = false; Invalidate(); }

    public void ResetView()
    {
        Fit(); Inverted = false;
        if (Current != null) FileWindow(Current);
        Redraw(); Raise(WindowChanged);
    }

    void Raise(Action<Viewport> e) { if (e != null) e(this); }
    public void Redraw() { if (picture != null) { picture.Dispose(); picture = null; } Invalidate(); }

    public void SetWindow(double center, double width) { Center = center; WindowWidth = Math.Max(width, 1e-6); UseVoiLut = false; Redraw(); }

    public void GoTo(int index, bool tell)
    {
        if (Stack == null) return;
        index = Math.Max(0, Math.Min(Stack.Count - 1, index));
        if (index == Index) return;
        Index = index; picked = drawing = null; Redraw();
        if (tell) Raise(Scrolled);
    }

    public void Rotate(int quarters) { Turn = ((Turn + (FlipH != FlipV ? -quarters : quarters)) % 4 + 4) % 4; Invalidate(); }

    // ---- Image pixels to screen and back ----

    double Aspect(Frame f) { return f.SpX > 0 && f.SpY > 0 ? f.SpX / f.SpY : 1; }

    float BaseScale(Frame f)
    {
        double w = f.W * Aspect(f), h = f.H;
        if (Turn % 2 == 1) { double t = w; w = h; h = t; }
        return (float)Math.Max(0.001, Math.Min((Width - 4) / w, (Height - 4) / h));
    }

    public float PixelScale { get { var f = Current; return f == null ? 1 : BaseScale(f) * Zoom; } set { var f = Current; if (f != null) { Zoom = value / BaseScale(f); Invalidate(); } } }

    public PointF ToScreen(PointF p)
    {
        var f = Current; double x = (p.X - f.W / 2.0) * Aspect(f), y = p.Y - f.H / 2.0, t;
        for (int i = 0; i < Turn; i++) { t = x; x = -y; y = t; }
        if (FlipH) x = -x; if (FlipV) y = -y;
        float s = PixelScale;
        return new PointF((float)(x * s + Width / 2.0 + Pan.X), (float)(y * s + Height / 2.0 + Pan.Y));
    }

    public PointF ToImage(PointF p)
    {
        var f = Current; float s = PixelScale; double x = (p.X - Width / 2.0 - Pan.X) / s, y = (p.Y - Height / 2.0 - Pan.Y) / s, t;
        if (FlipH) x = -x; if (FlipV) y = -y;
        for (int i = 0; i < Turn; i++) { t = x; x = y; y = -t; }
        return new PointF((float)(x / Aspect(f) + f.W / 2.0), (float)(y + f.H / 2.0));
    }

    // ---- Painting ----

    protected override void OnPaint(PaintEventArgs e) { Draw(e.Graphics); }

    void Draw(Graphics g)
    {
        g.Clear(Color.Black);
        var f = Current;
        if (f == null) TextRenderer.DrawText(g, Message, Font, ClientRectangle, Color.FromArgb(150, 160, 175), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        else
        {
            if (picture == null) picture = f.Render(Center, WindowWidth, Inverted, UseVoiLut, ShowOverlay, Frame.ColorMap(Colors));
            DrawPicture(g, f);
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            if (CrossLine != null) using (var pen = new Pen(LineColor, 1.5f)) g.DrawLine(pen, ToScreen(CrossLine[0]), ToScreen(CrossLine[1]));
            if (CrossPoint != null) using (var pen = new Pen(PickedColor, 1.5f)) { var c = ToScreen(CrossPoint.Value); g.DrawLine(pen, c.X - 14, c.Y, c.X - 4, c.Y); g.DrawLine(pen, c.X + 4, c.Y, c.X + 14, c.Y); g.DrawLine(pen, c.X, c.Y - 14, c.X, c.Y - 4); g.DrawLine(pen, c.X, c.Y + 4, c.X, c.Y + 14); }
            if (ShowMarks) { foreach (var m in MarksHere(false)) DrawMark(g, f, m); if (drawing != null) DrawMark(g, f, drawing); }
            if (Tool == Tool.Magnify && held == MouseButtons.Left) DrawMagnifier(g, f);
            DrawText(g, f);
        }
        using (var pen = new Pen(Active ? Color.FromArgb(86, 140, 255) : Color.FromArgb(45, 52, 64), Active ? 2 : 1)) g.DrawRectangle(pen, Active ? 1 : 0, Active ? 1 : 0, Width - (Active ? 2 : 1), Height - (Active ? 2 : 1));
    }

    void DrawPicture(Graphics g, Frame f)
    {
        PointF a = ToScreen(new PointF(0, 0)), b = ToScreen(new PointF(f.W, 0)), c = ToScreen(new PointF(0, f.H));
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.InterpolationMode = !Smooth ? InterpolationMode.NearestNeighbor : PixelScale < 0.6f ? InterpolationMode.HighQualityBilinear : InterpolationMode.Bilinear;
        using (var m = new Matrix((b.X - a.X) / f.W, (b.Y - a.Y) / f.W, (c.X - a.X) / f.H, (c.Y - a.Y) / f.H, a.X, a.Y))
        {
            var old = g.Transform; g.MultiplyTransform(m, MatrixOrder.Prepend);
            g.DrawImage(picture, new Rectangle(0, 0, f.W, f.H), 0, 0, f.W, f.H, GraphicsUnit.Pixel);
            g.Transform = old; old.Dispose();
        }
        g.PixelOffsetMode = PixelOffsetMode.Default;
    }

    void DrawMagnifier(Graphics g, Frame f)
    {
        var box = new Rectangle(last.X - MagnifySize / 2, last.Y - MagnifySize / 2, MagnifySize, MagnifySize);
        var state = g.Save();
        g.SetClip(box); g.Clear(Color.Black);
        g.TranslateTransform(last.X, last.Y); g.ScaleTransform(MagnifyBy, MagnifyBy); g.TranslateTransform(-last.X, -last.Y);
        DrawPicture(g, f);
        g.Restore(state);
        using (var pen = new Pen(PickedColor, 1.5f)) g.DrawRectangle(pen, box);
    }

    List<Mark> MarksHere(bool make)
    {
        var f = Current; List<Mark> list;
        if (f == null) return new List<Mark>();
        if (!Marks.TryGetValue(f.Key, out list)) { list = new List<Mark>(); if (make) Marks[f.Key] = list; }
        return list;
    }

    void DrawMark(Graphics g, Frame f, Mark m)
    {
        var p = m.P.Select(ToScreen).ToArray(); var color = m == picked ? PickedColor : MarkColor;
        using (var pen = new Pen(color, 1.6f))
        {
            if (m.Shape == Shape.Length) g.DrawLine(pen, p[0], p[p.Length - 1]);
            else if (m.Shape == Shape.Angle && p.Length > 1) g.DrawLines(pen, p);
            else if (m.Shape == Shape.Cobb)
            {
                if (p.Length > 1) g.DrawLine(pen, p[0], p[1]);
                if (p.Length > 3) { g.DrawLine(pen, p[2], p[3]); using (var thin = new Pen(color, 1) { DashStyle = DashStyle.Dash }) g.DrawLine(thin, Middle(p[0], p[1]), Middle(p[2], p[3])); }
            }
            else if (m.Shape == Shape.Ellipse || m.Shape == Shape.Box)
            {
                var r = RectangleF.FromLTRB(Math.Min(p[0].X, p[1].X), Math.Min(p[0].Y, p[1].Y), Math.Max(p[0].X, p[1].X), Math.Max(p[0].Y, p[1].Y));
                if (m.Shape == Shape.Ellipse) g.DrawEllipse(pen, r); else g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
            }
            else if (m.Shape == Shape.Arrow) using (var arrow = new Pen(color, 2) { CustomEndCap = new AdjustableArrowCap(4, 6) }) { if (p[0] != p[1]) g.DrawLine(arrow, p[1], p[0]); }
            else if (m.Shape == Shape.Probe) { g.DrawLine(pen, p[0].X - 7, p[0].Y, p[0].X + 7, p[0].Y); g.DrawLine(pen, p[0].X, p[0].Y - 7, p[0].X, p[0].Y + 7); }
            if (m == picked || m == drawing) foreach (var q in p) g.DrawRectangle(pen, q.X - 3, q.Y - 3, 6, 6);
        }
        if (m == drawing && m.P.Count < Mark.PointsFor(m.Shape)) return;
        string text = Measure.Describe(f, m);
        if (text == "") return;
        var at = m.Shape == Shape.Arrow || m.Shape == Shape.Angle ? p[1] : m.Shape == Shape.Text || m.Shape == Shape.Probe ? p[0] : new PointF(p.Max(q => q.X), p.Max(q => q.Y));
        Label(g, text, (int)at.X + 8, (int)at.Y + (m.Shape == Shape.Text ? -8 : 4), color, false);
    }

    static PointF Middle(PointF a, PointF b) { return new PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2); }

    void Label(Graphics g, string text, int x, int y, Color color, bool right)
    {
        var size = TextRenderer.MeasureText(g, text, Font);
        if (!right) { x = Math.Max(2, Math.Min(x, Width - size.Width - 2)); y = Math.Max(2, Math.Min(y, Height - size.Height - 2)); }
        var box = new Rectangle(right ? x - size.Width : x, y, size.Width, size.Height);
        var flags = right ? TextFormatFlags.Right : TextFormatFlags.Left;
        flags |= TextFormatFlags.NoPrefix;
        var shade = box; shade.Offset(1, 1);
        TextRenderer.DrawText(g, text, Font, shade, Color.Black, flags);
        TextRenderer.DrawText(g, text, Font, box, color, flags);
    }

    void DrawText(Graphics g, Frame f)
    {
        int line = Font.Height, pad = 8; var s = f.Source ?? Stack.Info;
        // Orientation letters matter for safety, so they stay on even when the other text is hidden
        string[] sides = Sides(f);
        if (sides != null)
        {
            using (var bold = new Font(Font.FontFamily, Font.Size * 1.25f, FontStyle.Bold))
            {
                var spots = new[] { new Point(Width - pad, Height / 2), new Point(pad, Height / 2), new Point(Width / 2, Height - pad), new Point(Width / 2, pad) };
                for (int i = 0; i < 4; i++)
                {
                    var size = TextRenderer.MeasureText(sides[i], bold);
                    int x = i == 0 ? spots[i].X - size.Width : i == 1 ? spots[i].X : spots[i].X - size.Width / 2, y = i == 2 ? spots[i].Y - size.Height : i == 3 ? spots[i].Y : spots[i].Y - size.Height / 2;
                    TextRenderer.DrawText(g, sides[i], bold, new Point(x + 1, y + 1), Color.Black, TextFormatFlags.NoPrefix);
                    TextRenderer.DrawText(g, sides[i], bold, new Point(x, y), PickedColor, TextFormatFlags.NoPrefix);
                }
            }
        }
        bool key = IsKeyImage(f.Key);
        if (ShowText && s != null)
        {
            var left = new List<string>();
            if (HideNames) left.Add("Patient hidden"); else { left.Add(s.Patient == "" ? "(no name)" : s.Patient); left.Add("ID " + s.PatientId); left.Add((s.Birth + "  " + s.Sex).Trim()); }
            Label(g, string.Join("\n", left.Where(t => t != "").ToArray()), pad, pad, Ink, false);
            var right = new[] { HideNames ? "" : (s.StudyDate + "  " + s.StudyTime).Trim(), s.StudyText, (s.Modality + "  " + (s.SeriesNumber > 0 ? "Series " + s.SeriesNumber : "")).Trim(), s.SeriesText, Stack is MprStack ? Stack.Title : "" };
            Label(g, string.Join("\n", right.Where(t => t != "").ToArray()), Width - pad, pad, Ink, true);
            var bottom = new List<string>();
            if (hover != null)
            {
                var at = ToImage(hover.Value); int x = (int)Math.Floor(at.X), y = (int)Math.Floor(at.Y);
                if (x >= 0 && y >= 0 && x < f.W && y < f.H) bottom.Add("(" + x + ", " + y + ")  " + Measure.ValueAt(f, x, y));
            }
            bottom.Add("Image " + (Index + 1) + " of " + Stack.Count);
            if (f.HasPlane) { string axis = f.Normal.Letters(); double mm = f.Origin.Dot(f.Normal); bottom.Add("Position " + mm.ToString("0.0") + " mm"); if (f.Thickness > 0) bottom.Add("Thickness " + f.Thickness.ToString("0.##") + " mm"); }
            if (f.Raw != null) bottom.Add(UseVoiLut ? "Window from file" : "W " + Measure.Window(WindowWidth, WindowWidth) + "   L " + Measure.Window(Center, WindowWidth) + (Inverted ? "   Inverted" : ""));
            bottom.Add("Zoom " + (PixelScale * 100).ToString("0") + "%");
            Label(g, string.Join("\n", bottom.ToArray()), pad, Height - pad - line * bottom.Count - 4, Ink, false);
            if (f.Details != "") Label(g, f.Details, Width - pad, Height - pad - line - 4, Ink, true);
        }
        var warn = new List<string>();
        if (key) warn.Add("★ KEY IMAGE");
        if (f.Lossy) warn.Add("Lossy compression");
        if (Stack.Note != "") warn.Add(Stack.Note);
        if (f.SpX <= 0 && f.Regions.Count == 0) warn.Add("No scale: sizes are in pixels");
        for (int i = 0; i < warn.Count; i++) Label(g, warn[i], Width - pad, Height - pad - line * (warn.Count - i + 1) - 6, i == 0 && key ? MarkColor : WarnColor, true);
        DrawRuler(g, f);
    }

    void DrawRuler(Graphics g, Frame f)
    {
        if (f.SpY <= 0 || !ShowText) return;
        double perMm = PixelScale / f.SpY; double mm = new[] { 200.0, 100, 50, 20, 10, 5, 2, 1 }.FirstOrDefault(m => m * perMm < Width * 0.3);
        if (mm == 0) return;
        float size = (float)(mm * perMm), x = (Width - size) / 2, y = Height - Font.Height * 2.6f;
        using (var pen = new Pen(Ink, 1.5f)) { g.DrawLine(pen, x, y, x + size, y); g.DrawLine(pen, x, y - 5, x, y + 5); g.DrawLine(pen, x + size, y - 5, x + size, y + 5); }
        Label(g, mm >= 10 ? mm / 10 + " cm" : mm + " mm", (int)(x + size) + 6, (int)y - Font.Height / 2, Ink, false);
    }

    // Letters for the right, left, bottom and top of the screen
    public string[] Sides(Frame f)
    {
        string right, left, bottom, top;
        if (f.HasPlane) { right = f.Row.Letters(); left = (f.Row * -1).Letters(); bottom = f.Col.Letters(); top = (f.Col * -1).Letters(); }
        else if (f.SideLetters != null) { right = f.SideLetters[0]; bottom = f.SideLetters[1]; left = Opposite(right); top = Opposite(bottom); }
        else return null;
        for (int i = 0; i < Turn; i++) { string t = top; top = left; left = bottom; bottom = right; right = t; }
        if (FlipH) { string t = left; left = right; right = t; }
        if (FlipV) { string t = top; top = bottom; bottom = t; }
        return new[] { right, left, bottom, top };
    }

    static string Opposite(string s) { return new string(s.Select(c => c == 'L' ? 'R' : c == 'R' ? 'L' : c == 'A' ? 'P' : c == 'P' ? 'A' : c == 'H' ? 'F' : c == 'F' ? 'H' : c).ToArray()); }

    // Picture of this viewport for saving or printing
    public Bitmap Snapshot()
    {
        var bmp = new Bitmap(Width, Height);
        bool was = Active; Active = false;
        using (var g = Graphics.FromImage(bmp)) Draw(g);
        Active = was;
        return bmp;
    }

    // ---- Mouse and keyboard ----

    static Shape? ShapeFor(Tool t) { Shape s; return t >= Tool.Length && Enum.TryParse(t.ToString(), out s) ? s : (Shape?)null; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); Focus(); Raise(Activated);
        var f = Current; if (f == null) return;
        held = e.Button; last = down = e.Location; dragged = started = false; scrollRest = 0;
        if (e.Button != MouseButtons.Left) return;
        var shape = ShapeFor(Tool); var here = ToImage(e.Location);
        if (drawing != null)   // angles need more than two points
        {
            drawing.P.Add(here); grabbed = drawing.P.Count - 1; Invalidate(); return;
        }
        if (Tool == Tool.Locate) { Locate(e.Location); return; }
        if (ShowMarks && Tool != Tool.Magnify)
            foreach (var m in Enumerable.Reverse(MarksHere(false)))
                for (int i = 0; i < m.P.Count; i++) { var p = ToScreen(m.P[i]); if (Math.Abs(p.X - e.X) < 9 && Math.Abs(p.Y - e.Y) < 9) { picked = m; grabbed = i; Invalidate(); return; } }
        picked = null; grabbed = -1;
        if (shape != null)
        {
            drawing = new Mark { Shape = shape.Value }; drawing.P.Add(here); started = true;   // this press placed the first point
            if (Mark.PointsFor(shape.Value) > 1) drawing.P.Add(here);
            grabbed = drawing.P.Count - 1;
        }
        Invalidate();
    }

    void Locate(Point p)
    {
        var f = Current; if (!f.HasPlane || Located == null) return;
        var at = ToImage(p); CrossPoint = at; Invalidate();
        Located(this, f.Point(at.X - 0.5, at.Y - 0.5));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        hover = e.Location;
        var f = Current; if (f == null) return;
        int dx = e.X - last.X, dy = e.Y - last.Y; last = e.Location;
        if (Math.Abs(e.X - down.X) + Math.Abs(e.Y - down.Y) > 3) dragged = true;
        if (held == MouseButtons.None) { if (ShowText) Invalidate(new Rectangle(0, Height - Font.Height * 7, Width / 2, Font.Height * 7)); if (drawing != null) Invalidate(); return; }
        if (held == MouseButtons.Left && grabbed >= 0 && (drawing != null || picked != null)) { (drawing ?? picked).P[grabbed] = ToImage(e.Location); Invalidate(); return; }
        var act = held == MouseButtons.Right ? Tool.Window : held == MouseButtons.Middle ? Tool.Pan : Tool;
        if (act == Tool.Window && f.Raw != null)
        {
            double step = Math.Max(WindowWidth / 300, f.Slope * 0.05);
            SetWindow(Center + dy * step, Math.Max(f.Raw != null && f.Slope >= 1 ? 1 : 1e-6, WindowWidth + dx * step)); Raise(WindowChanged);
        }
        else if (act == Tool.Pan) { Pan = new PointF(Pan.X + dx, Pan.Y + dy); Invalidate(); Raise(Moved); }
        else if (act == Tool.Zoom) ZoomAt(down, (float)Math.Exp(-dy * 0.008));
        else if (act == Tool.Scroll) { scrollRest += dy * Math.Max(1.0, Stack.Count / (Height * 0.8)) / Math.Max(1, 8 - Stack.Count / 20.0); int n = (int)scrollRest; if (n != 0) { scrollRest -= n; GoTo(Index + n, true); } }
        else if (act == Tool.Magnify) Invalidate();
        else if (act == Tool.Locate) Locate(e.Location);
    }

    public void ZoomAt(PointF at, float by)
    {
        float next = Math.Max(0.1f, Math.Min(40, Zoom * by)); by = next / Zoom;
        Pan = new PointF((at.X - Width / 2f) * (1 - by) + Pan.X * by, (at.Y - Height / 2f) * (1 - by) + Pan.Y * by); Zoom = next;
        Invalidate(); Raise(Moved);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        held = MouseButtons.None;
        if (e.Button != MouseButtons.Left) { Invalidate(); return; }   // the other buttons never draw
        if (drawing != null)
        {
            int need = Mark.PointsFor(drawing.Shape);
            bool tiny = drawing.P.Count == 2 && !dragged && need == 2;
            if (tiny) drawing = null;
            else if (need > 2 && started && !dragged) drawing.P.RemoveAt(1);   // clicking point by point instead of dragging
            else if (drawing.P.Count >= need)
            {
                var done = drawing; drawing = null;
                if (done.Shape == Shape.Text || done.Shape == Shape.Arrow) { string t = AskText(""); if (t == null || (t == "" && done.Shape == Shape.Text)) { grabbed = -1; Invalidate(); return; } done.Text = t; }
                MarksHere(true).Add(done); picked = done;
                if (MarksChanged != null) MarksChanged(this, Current.Key);
            }
        }
        else if (picked != null && grabbed >= 0 && dragged && MarksChanged != null) MarksChanged(this, Current.Key);
        grabbed = -1; Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = null; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Current == null) return;
        if ((ModifierKeys & Keys.Control) != 0) ZoomAt(e.Location, e.Delta > 0 ? 1.15f : 1 / 1.15f);
        else GoTo(Index - Math.Sign(e.Delta), true);
    }

    public bool DeletePicked()
    {
        if (drawing != null) { drawing = null; Invalidate(); return true; }
        if (picked == null || Current == null || !MarksHere(false).Remove(picked)) return false;
        picked = null; Invalidate(); if (MarksChanged != null) MarksChanged(this, Current.Key); return true;
    }

    public Mark PickedLength { get { return picked != null && picked.Shape == Shape.Length ? picked : null; } }

    public void CancelDrawing() { drawing = null; picked = null; grabbed = -1; Invalidate(); }

    // Where another image's plane crosses this one, clipped to the picture
    public static PointF[] Crossing(Frame here, Frame other)
    {
        if (!here.HasPlane || !other.HasPlane || here.FrameOfRef == "" || here.FrameOfRef != other.FrameOfRef) return null;
        Vec n = other.Normal; if (Math.Abs(n.Dot(here.Normal)) > 0.985) return null;
        // Distance from the other plane, as a straight-line function of this image's pixels
        double a = here.Row.Dot(n) * here.SpX, b = here.Col.Dot(n) * here.SpY, c = (here.Origin - other.Origin).Dot(n);
        var hits = new List<PointF>(); double w = here.W - 1, h = here.H - 1;
        if (Math.Abs(b) > 1e-9) { double y = -c / b; if (y >= 0 && y <= h) hits.Add(new PointF(0, (float)y)); y = -(c + a * w) / b; if (y >= 0 && y <= h) hits.Add(new PointF((float)w, (float)y)); }
        if (Math.Abs(a) > 1e-9) { double x = -c / a; if (x > 0 && x < w) hits.Add(new PointF((float)x, 0)); x = -(c + b * h) / a; if (x > 0 && x < w) hits.Add(new PointF((float)x, (float)h)); }
        if (hits.Count < 2) return null;
        return new[] { new PointF(hits[0].X + 0.5f, hits[0].Y + 0.5f), new PointF(hits[1].X + 0.5f, hits[1].Y + 0.5f) };
    }

    protected override void Dispose(bool disposing) { if (disposing && picture != null) picture.Dispose(); base.Dispose(disposing); }
}
