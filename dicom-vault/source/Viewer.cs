using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// One series in the strip on the left
class SeriesCard : Control
{
    public readonly List<Item> Items; public readonly string Uid; public Bitmap Picture; public bool Open; public string State = "";
    public SeriesCard(List<Item> items) { Items = items; Uid = items[0].SeriesUid; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); Height = Theme.S(76); Cursor = Cursors.Hand; Margin = new Padding(0, 0, 0, Theme.S(4)); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Open ? Color.FromArgb(38, 58, 98) : Theme.Raised);
        int size = Height - Theme.S(8), pad = Theme.S(4); var box = new Rectangle(pad, pad, size, size);
        g.FillRectangle(Brushes.Black, box);
        if (Picture != null) { float s = Math.Min((float)size / Picture.Width, (float)size / Picture.Height); g.DrawImage(Picture, pad + (size - Picture.Width * s) / 2, pad + (size - Picture.Height * s) / 2, Picture.Width * s, Picture.Height * s); }
        var i = Items[0]; int x = size + pad * 3, count = Items.Sum(n => n.Frames), line = Theme.Small.Height;
        var room = new Rectangle(x, pad, Width - x - pad, line * 2);
        TextRenderer.DrawText(g, i.SeriesText == "" ? "(no description)" : i.SeriesText, Theme.Small, room, Theme.Ink, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, i.Modality + "  ·  Series " + i.SeriesNumber, Theme.Small, new Rectangle(x, pad + line * 2, room.Width, line), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, State != "" ? State : count == 0 ? "Report or document" : count == 1 ? "1 image" : count + " images", Theme.Small, new Rectangle(x, pad + line * 3, room.Width, line), State != "" ? Theme.Warn : Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
    protected override void Dispose(bool disposing) { if (disposing && Picture != null) Picture.Dispose(); base.Dispose(disposing); }
}

// The reading workspace: tools on top, series on the left, 1 to 9 viewports
class ViewerPanel : Panel
{
    // ===================== VARIABLES =====================
    static readonly object[][] Presets =
    {
        new object[] { "Abdomen", 40.0, 400.0 }, new object[] { "Lung", -600.0, 1500.0 }, new object[] { "Bone", 400.0, 1800.0 }, new object[] { "Brain", 40.0, 80.0 }, new object[] { "Subdural", 75.0, 215.0 },
        new object[] { "Stroke", 35.0, 40.0 }, new object[] { "Mediastinum", 50.0, 350.0 }, new object[] { "Liver", 80.0, 150.0 }, new object[] { "CT angiography", 300.0, 700.0 }
    };
    const double MemoryShare = 0.4;   // part of the computer's memory that open series may use
    // =====================================================

    readonly Vault vault; readonly Action back;
    readonly ToolStrip bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Renderer = new DarkRenderer(), Font = Theme.Text, BackColor = Theme.Panel, ForeColor = Theme.Ink, Dock = DockStyle.Top, CanOverflow = true };
    readonly Panel strip = new Panel { Dock = DockStyle.Left, Width = Theme.S(250), AutoScroll = true, BackColor = Theme.Panel }, grid = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black };
    public readonly List<Viewport> Views = new List<Viewport>(); public readonly List<SeriesCard> Cards = new List<SeriesCard>();
    readonly Dictionary<string, Task<SeriesStack>> loaded = new Dictionary<string, Task<SeriesStack>>(); readonly Dictionary<string, long> lastUse = new Dictionary<string, long>(); long clock;
    readonly Dictionary<string, List<Mark>> marks = new Dictionary<string, List<Mark>>(); readonly HashSet<string> keys = new HashSet<string>();
    readonly System.Windows.Forms.Timer cine = new System.Windows.Forms.Timer(); readonly Dictionary<Tool, ToolStripItem> toolItems = new Dictionary<Tool, ToolStripItem>();
    readonly ToolStripButton link, cineButton, keyButton; readonly CancellationTokenSource closing = new CancellationTokenSource(); readonly string title; readonly Dictionary<string, Item> bySop = new Dictionary<string, Item>();
    ToolStripDropDownButton measure; int columns = 1, rows = 1; Tool tool = Tool.Scroll; bool showText = true, hideNames, showMarks = true, linkWindow, smooth = true, crossLines = true;
    public Viewport Active { get { return Views.FirstOrDefault(v => v.Active) ?? Views[0]; } }

    public ViewerPanel(Vault vault, List<Item> items, Action back)
    {
        this.vault = vault; this.back = back; Dock = DockStyle.Fill; BackColor = Color.Black; Font = Theme.Text;
        title = items[0].Patient;
        foreach (var i in items) lock (marks) { LoadMarks(i); bySop[i.SopUid] = i; }

        bar.Items.Add(Do("‹ Library", "Back to the list of studies (Backspace)", back)); bar.Items.Add(new ToolStripSeparator());
        ToolButton(Tool.Scroll, "Scroll", "Drag up or down to move through images (S)"); ToolButton(Tool.Window, "Window", "Drag to change brightness and contrast (W). The right mouse button always does this");
        ToolButton(Tool.Zoom, "Zoom", "Drag up or down to zoom (Z), or hold Ctrl and turn the wheel"); ToolButton(Tool.Pan, "Pan", "Drag to move the image (P). The middle mouse button always does this");
        ToolButton(Tool.Magnify, "Magnify", "Hold the mouse button for a magnifying glass (M)"); ToolButton(Tool.Locate, "Locate", "Click a point to find it in the other views (X)");
        bar.Items.Add(new ToolStripSeparator());

        measure = Menu("Measure", "Measurements are saved, encrypted, with the image");
        foreach (var t in new[] { Tuple.Create(Tool.Length, "Length\tL"), Tuple.Create(Tool.Angle, "Angle\tA"), Tuple.Create(Tool.Cobb, "Cobb angle\tB"), Tuple.Create(Tool.Ellipse, "Ellipse area and density\tE"), Tuple.Create(Tool.Box, "Rectangle area and density\tO"), Tuple.Create(Tool.Probe, "Value at a point\tV"), Tuple.Create(Tool.Arrow, "Arrow with note\tN"), Tuple.Create(Tool.Text, "Text\tT") })
        {
            var parts = t.Item2.Split('\t'); var tool_ = t.Item1;
            var item = new ToolStripMenuItem(parts[0], null, (s, e) => SetTool(tool_)) { ShortcutKeyDisplayString = parts[1], ForeColor = Theme.Ink }; measure.DropDownItems.Add(item); toolItems[tool_] = item;
        }
        measure.DropDownItems.Add(new ToolStripSeparator());
        Sub(measure, "Delete the selected one", "Del", () => Active.DeletePicked()); Sub(measure, "Delete all on this image", "", ClearMarks);

        var windows = Menu("Presets", "Brightness and contrast presets");
        for (int i = 0; i < Presets.Length; i++) { int n = i; Sub(windows, Presets[i][0] + "   (W " + Presets[i][2] + "  L " + Presets[i][1] + ")", (i + 1).ToString(), () => Preset(n)); }
        windows.DropDownItems.Add(new ToolStripSeparator());
        Sub(windows, "From the file", "0", () => { var f = Active.Current; if (f != null && f.Raw != null) { double c, w; f.DefaultWindow(out c, out w); Active.SetWindow(c, w); Active.UseVoiLut = f.VoiLut != null; Active.Redraw(); Follow(Active); } });
        Sub(windows, "Automatic", "", () => { var f = Active.Current; if (f != null && f.Raw != null) { double c, w; f.AutoWindow(out c, out w); Active.SetWindow(c, w); Follow(Active); } });
        Sub(windows, "Type exact values...", "", ExactWindow); Sub(windows, "Invert", "I", Invert);

        var layout = Menu("Layout", "Number of views");
        foreach (var l in new[] { "1 x 1", "2 x 1", "1 x 2", "2 x 2", "3 x 1", "3 x 2", "3 x 3" }) { var p = l.Split(' '); int c = int.Parse(p[0]), r = int.Parse(p[2]); Sub(layout, c == 1 && r == 1 ? "One view" : c + " across, " + r + " down", "", () => SetLayout(c, r)); }
        var mpr = Menu("MPR / MIP", "Rebuild the series in other planes");
        Sub(mpr, "Show axial, coronal and sagittal", "", ThreePlanes); mpr.DropDownItems.Add(new ToolStripSeparator());
        foreach (var p in MprStack.Planes) { var plane = p; Sub(mpr, p + " in this view", "", () => Mpr(Active, plane, 0, "Average")); }
        mpr.DropDownItems.Add(new ToolStripSeparator());
        foreach (var m in new[] { "MIP", "MinIP", "Average" }) foreach (var mm in new[] { 5.0, 10.0, 20.0 }) { var mode = m; double size = mm; Sub(mpr, (m == "MIP" ? "MIP (brightest)" : m == "MinIP" ? "MinIP (darkest)" : "Average") + ", " + mm + " mm slab", "", () => { var s = Active.Stack as MprStack; Mpr(Active, s != null ? s.Plane : NativePlane(Active), size, mode); }); }
        Sub(mpr, "Original images", "", () => { var s = Active.Stack as MprStack; if (s != null) { Active.Show(s.Source, s.Source.Count / 2); Cross(); } });

        link = Toggle("Link", "Scroll the other views to the same position", true, null); cineButton = Toggle("Cine", "Play through the images (Space)", false, () => { if (cineButton.Checked) StartCine(); else cine.Stop(); });
        keyButton = Toggle("Key image", "Mark this image as important (K)", false, ToggleKey);

        var view = Menu("View", "Turn, flip and display options");
        Sub(view, "Reset", "R", () => { Active.ResetView(); Follow(Active); }); Sub(view, "Fit to view", "", () => Active.Fit()); Sub(view, "Actual pixels (100%)", "", () => { Active.PixelScale = 1; }); view.DropDownItems.Add(new ToolStripSeparator());
        Sub(view, "Turn right", ".", () => Active.Rotate(1)); Sub(view, "Turn left", ",", () => Active.Rotate(-1)); Sub(view, "Flip left to right", "F", () => { Active.FlipH = !Active.FlipH; Active.Invalidate(); }); Sub(view, "Flip top to bottom", "", () => { Active.FlipV = !Active.FlipV; Active.Invalidate(); }); view.DropDownItems.Add(new ToolStripSeparator());
        Check(view, "Show text", "H", () => showText, x => showText = x); Check(view, "Hide patient names", "", () => hideNames, x => hideNames = x); Check(view, "Show measurements", "", () => showMarks, x => showMarks = x); Check(view, "Show scan lines from the other views", "", () => crossLines, x => crossLines = x); Check(view, "Link brightness and contrast", "", () => linkWindow, x => linkWindow = x); Check(view, "Smooth pixels", "", () => smooth, x => smooth = x);
        view.DropDownItems.Add(new ToolStripSeparator());
        Sub(view, "Next key image", "J", NextKey); Sub(view, "Cine speed...", "", CineSpeed); Sub(view, "DICOM tags...", "", ShowTags);

        var save = Menu("Save", "Copies saved outside the vault are not encrypted");
        Sub(save, "This view as a picture...", "", SavePicture); Sub(save, "Print this view...", "", Print);
        bar.Items.Add(new ToolStripSeparator()); bar.Items.Add(Do("Notes", "Your notes for this study, stored encrypted", Notes));

        var help = Do("Keys", "Mouse and keyboard help", () => Dialog.Tell(FindForm(), "Mouse and keyboard", HelpText)); help.Alignment = ToolStripItemAlignment.Right; bar.Items.Add(help);

        foreach (var study in items.Where(i => i.IsDicom).GroupBy(i => i.StudyUid).OrderByDescending(g => g.First().StudyDate + g.First().StudyTime)) AddCards(study.ToList());
        strip.Resize += (s, e) => PlaceCards(); grid.Resize += (s, e) => PlaceViews();
        Controls.Add(grid); Controls.Add(strip); Controls.Add(bar);
        cine.Tick += (s, e) => { var v = Active; if (v.Stack != null && v.Stack.Count > 1) v.GoTo(v.Index + 1 >= v.Stack.Count ? 0 : v.Index + 1, true); };
        SetLayout(1, 1); SetTool(Tool.Scroll); PlaceCards();
        var first = Cards.FirstOrDefault(c => c.Items.Any(i => i.Frames > 0)); if (first != null) Load(first.Uid, Views[0]);
        ThreadPool.QueueUserWorkItem(s => Thumbnails());
        vault.Audit("Opened study", items[0]);
        foreach (var other in items.Where(i => i.IsDicom && i.StudyUid != items[0].StudyUid).GroupBy(i => i.StudyUid)) vault.Audit("Older study listed for comparison, with previews", other.First());
    }

    const string HelpText = "MOUSE\nLeft button: the chosen tool\nRight button: brightness and contrast\nMiddle button: move the image\nWheel: next or previous image\nCtrl + wheel: zoom\nDouble-click: enlarge one view, or go back\n\nKEYBOARD\nUp / Down: previous or next image (Page Up / Down: ten at a time)\nHome / End: first or last image\nLeft / Right: previous or next series\n1 to 9: brightness presets, 0: from the file\nSpace: play or stop\nS scroll, W window, Z zoom, P pan, M magnify, X locate\nL length, A angle, B Cobb, E ellipse, O rectangle, V value, N arrow, T text\nDel: delete the selected measurement, Esc: cancel\nI invert, F flip, . and , turn, R reset, H hide text\nK mark key image, J next key image\nCtrl + L: lock now\n\nAngles: drag the first line, then click the third point. Cobb: drag the first line, then click both ends of the second line.\n\nLinked scrolling only follows views that share the same scan position. Otherwise it moves by the same number of images.";

    // ---- Toolbar ----

    ToolStripButton Do(string text, string tip, Action act) { return new ToolStripButton(text, null, (s, e) => act()) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.Text, ForeColor = Theme.Ink, Margin = new Padding(Theme.S(1), Theme.S(4), Theme.S(1), Theme.S(4)), Padding = new Padding(Theme.S(3)) }; }
    void ToolButton(Tool t, string text, string tip) { var b = Do(text, tip, () => SetTool(t)); toolItems[t] = b; bar.Items.Add(b); }
    ToolStripButton Toggle(string text, string tip, bool on, Action changed) { var b = Do(text, tip, () => { }); b.CheckOnClick = true; b.Checked = on; if (changed != null) b.Click += (s, e) => changed(); bar.Items.Add(b); return b; }
    ToolStripDropDownButton Menu(string text, string tip) { var m = new ToolStripDropDownButton(text) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.Text, ForeColor = Theme.Ink, Margin = new Padding(Theme.S(1), Theme.S(4), Theme.S(1), Theme.S(4)), Padding = new Padding(Theme.S(3)) }; ((ToolStripDropDownMenu)m.DropDown).Renderer = new DarkRenderer(); bar.Items.Add(m); return m; }
    static ToolStripMenuItem Sub(ToolStripDropDownButton menu, string text, string key, Action act) { var i = new ToolStripMenuItem(text, null, (s, e) => act()) { ShortcutKeyDisplayString = key, ForeColor = Theme.Ink }; menu.DropDownItems.Add(i); return i; }
    void Check(ToolStripDropDownButton menu, string text, string key, Func<bool> get, Action<bool> set) { ToolStripMenuItem i = null; i = Sub(menu, text, key, () => { set(!get()); Apply(); }); menu.DropDownOpening += (s, e) => i.Checked = get(); }

    public void SetTool(Tool t)
    {
        tool = t;
        foreach (var p in toolItems) { var b = p.Value as ToolStripButton; if (b != null) b.Checked = p.Key == t; else ((ToolStripMenuItem)p.Value).Checked = p.Key == t; }
        measure.Text = t >= Tool.Length ? "Measure: " + ((ToolStripMenuItem)toolItems[t]).Text.Split(' ')[0] : "Measure";
        Apply();
    }

    void Apply()
    {
        foreach (var v in Views) { v.Tool = tool; v.ShowText = showText; v.HideNames = hideNames; v.ShowMarks = showMarks; v.Smooth = smooth; v.Cursor = tool >= Tool.Locate ? Cursors.Cross : Cursors.Default; if (!crossLines) v.CrossLine = null; v.Invalidate(); }
        Cross();
    }

    // ---- Views ----

    int enlarged = -1;
    public void SetLayout(int c, int r)
    {
        columns = c; rows = r; enlarged = -1;
        while (Views.Count > c * r) { var v = Views[Views.Count - 1]; Views.Remove(v); grid.Controls.Remove(v); v.Dispose(); }
        while (Views.Count < c * r)
        {
            var v = new Viewport { Font = Theme.Small, Marks = marks, IsKeyImage = k => keys.Contains(k) };
            v.Activated += Activate; v.Scrolled += Scrolled; v.WindowChanged += Follow; v.Located += Locate;
            v.MarksChanged += (s, key) => { SaveMarks(key); foreach (var o in Views) if (o != s) o.Invalidate(); };
            v.AskText = t => Dialog.Input(FindForm(), "Note", "Text for this note:", t, false);
            v.DoubleClick += (s, e) => { if (tool < Tool.Length && Views.Count > 1) { int n = Views.IndexOf((Viewport)s); enlarged = enlarged >= 0 ? -1 : n; PlaceViews(); } };
            v.DragEnter += (s, e) => { if (e.Data.GetDataPresent(typeof(SeriesCard))) e.Effect = DragDropEffects.Copy; };
            v.DragDrop += (s, e) => { var card = (SeriesCard)e.Data.GetData(typeof(SeriesCard)); if (card != null) { Activate((Viewport)s); Load(card.Uid, (Viewport)s); } };
            Views.Add(v); grid.Controls.Add(v);
        }
        if (!Views.Any(v => v.Active)) Views[0].Active = true;
        PlaceViews(); Apply(); MarkCards();
    }

    void PlaceViews()
    {
        for (int i = 0; i < Views.Count; i++)
        {
            int c = i % columns, r = i / columns, w = grid.ClientSize.Width, h = grid.ClientSize.Height;
            if (enlarged >= 0) { Views[i].Visible = i == enlarged; if (i == enlarged) Views[i].SetBounds(0, 0, w, h); continue; }
            Views[i].Visible = true; Views[i].SetBounds(w * c / columns, h * r / rows, w * (c + 1) / columns - w * c / columns, h * (r + 1) / rows - h * r / rows);
        }
    }

    void Activate(Viewport v)
    {
        if (!v.Active) { foreach (var o in Views) { o.Active = o == v; o.Invalidate(); } }
        Cross(); MarkCards();
    }

    void Scrolled(Viewport v)
    {
        if (link.Checked)
        {
            var f = v.Current;
            foreach (var o in Views.Where(o => o != v && o.Stack != null))
            {
                var g = o.Current;
                if (f.HasPlane && g.HasPlane && f.FrameOfRef != "" && f.FrameOfRef == g.FrameOfRef)
                {
                    if (Math.Abs(f.Normal.Dot(g.Normal)) < 0.98) continue;   // different plane: only the scan line moves
                    int n = MprStack.Nearest(o.Stack, f.Point((f.W - 1) / 2.0, (f.H - 1) / 2.0)); if (n >= 0) o.GoTo(n, false);
                }
                else { int moved = v.Index - Before(v); if (moved != 0) o.GoTo(o.Index + moved, false); }
            }
        }
        foreach (var o in Views) { seen[o] = o.Index; o.CrossPoint = null; }
        Cross(); keyButton.Checked = v.Current != null && keys.Contains(v.Current.Key);
    }
    readonly Dictionary<Viewport, int> seen = new Dictionary<Viewport, int>();
    int Before(Viewport v) { int n; return seen.TryGetValue(v, out n) ? n : v.Index; }

    // Show where the active image cuts through the others
    void Cross()
    {
        var a = Active;
        foreach (var v in Views) { v.CrossLine = crossLines && v != a && v.Current != null && a.Current != null ? Viewport.Crossing(v.Current, a.Current) : null; v.Invalidate(); }
        keyButton.Checked = a.Current != null && keys.Contains(a.Current.Key);
    }

    void Locate(Viewport from, Vec point)
    {
        foreach (var v in Views.Where(v => v != from && v.Current != null))
        {
            var f = v.Current; v.CrossPoint = null;
            if (!f.HasPlane || f.FrameOfRef == "" || f.FrameOfRef != from.Current.FrameOfRef) continue;
            int n = MprStack.Nearest(v.Stack, point); if (n < 0) { v.Invalidate(); continue; }
            v.GoTo(n, false); f = v.Current; var d = point - f.Origin;
            v.CrossPoint = new PointF((float)(d.Dot(f.Row) / f.SpX + 0.5), (float)(d.Dot(f.Col) / f.SpY + 0.5)); v.Invalidate();
        }
        foreach (var v in Views) seen[v] = v.Index;
        Cross();
    }

    void Follow(Viewport v)
    {
        // Views of the same series always match; others only when asked
        foreach (var o in Views.Where(o => o != v && o.Current != null && o.Current.Raw != null && v.Current != null && v.Current.Raw != null))
            if ((linkWindow && o.Current.Modality == v.Current.Modality) || (o.Stack.SeriesUid == v.Stack.SeriesUid && (o.Stack is MprStack || v.Stack is MprStack))) { o.Inverted = v.Inverted; o.SetWindow(v.Center, v.WindowWidth); }
    }

    // ---- Loading ----

    void AddCards(List<Item> study)
    {
        var s = study[0];
        var head = Theme.Label((s.StudyDate + "  " + s.StudyText).Trim(), Theme.Small, Theme.Accent, 0); head.AutoSize = false; head.AutoEllipsis = true; head.Height = Theme.S(22); strip.Controls.Add(head);
        foreach (var g in study.GroupBy(i => i.SeriesUid).OrderBy(g => g.First().SeriesNumber))
        {
            var c = new SeriesCard(g.ToList()); Cards.Add(c); strip.Controls.Add(c); Point at = Point.Empty;
            c.MouseDown += (o, e) => at = e.Location;
            c.MouseMove += (o, e) => { if (e.Button == MouseButtons.Left && Math.Abs(e.X - at.X) + Math.Abs(e.Y - at.Y) > 8) c.DoDragDrop(c, DragDropEffects.Copy); };
            c.DoubleClick += (o, e) => OpenCard(c);
        }
    }

    void OpenCard(SeriesCard c)
    {
        if (c.Items.Any(i => i.Frames > 0)) { Load(c.Uid, Active); return; }
        LibraryPanel.OpenDocument(FindForm(), vault, c.Items[0]);
    }

    void PlaceCards()
    {
        strip.SuspendLayout(); strip.AutoScrollPosition = Point.Empty; int y = Theme.S(6), w = strip.ClientSize.Width - Theme.S(12);
        foreach (Control c in strip.Controls) { c.SetBounds(Theme.S(6), y, w, c.Height); y += c.Height + Theme.S(4); }
        strip.ResumeLayout();
    }

    void MarkCards() { foreach (var c in Cards) { bool on = Views.Any(v => v.Stack != null && v.Stack.SeriesUid == c.Uid); if (on != c.Open) { c.Open = on; c.Invalidate(); } } }

    SeriesStack ReadSeries(SeriesCard card, Action<int, int> progress)
    {
        var frames = new List<Frame>(); var errors = new List<string>(); int done = 0; var items = card.Items.Where(i => i.Frames > 0).ToList();
        long need = items.Sum(i => (long)i.Rows * i.Columns * i.Frames * 4);
        if (need > (long)(new Microsoft.VisualBasic.Devices.ComputerInfo().TotalPhysicalMemory * 0.8)) throw new DicomException("This series needs more memory than this computer has.");
        Parallel.ForEach(items, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(6, Environment.ProcessorCount - 1)), CancellationToken = closing.Token }, i =>
        {
            byte[] data = null;
            try { data = vault.Read(i); var f = FrameReader.Read(DicomFile.Read(data), i); lock (frames) frames.AddRange(f); }
            catch (DicomException e) { lock (errors) errors.Add(e.Message); }
            catch (TamperedException) { lock (errors) errors.Add("A stored file was changed or damaged. Restore it from a backup."); }
            catch (IOException e) { lock (errors) errors.Add(e.Message); }
            catch (IndexOutOfRangeException) { lock (errors) errors.Add("The image data is damaged."); }
            catch (OverflowException) { lock (errors) errors.Add("The image data is damaged."); }
            Crypto.Wipe(data);
            progress(Interlocked.Increment(ref done), items.Count);
        });
        if (frames.Count == 0) throw new DicomException(errors.FirstOrDefault() ?? "There are no images in this series.");
        var stack = new SeriesStack(frames) { SeriesUid = card.Uid, StudyUid = items[0].StudyUid, Info = items[0], Title = items[0].SeriesText };
        if (errors.Count > 0) stack.Note = "WARNING: " + errors.Count + " of " + items.Count + " files in this series could not be shown";
        return stack;
    }

    public void Load(string uid, Viewport v)
    {
        var card = Cards.First(c => c.Uid == uid); cine.Stop(); cineButton.Checked = false;
        v.Show(null, 0); v.Message = "Decrypting..."; v.Tag = uid; v.Invalidate(); lastUse[uid] = ++clock;
        Task<SeriesStack> task;
        if (!loaded.TryGetValue(uid, out task))
        {
            FreeMemory();
            task = Task.Factory.StartNew(() => ReadSeries(card, (n, all) => Later(() => { if ((string)v.Tag == uid && v.Stack == null) { v.Message = "Decrypting... " + n + " of " + all; v.Invalidate(); } })), closing.Token);
            loaded[uid] = task;
        }
        task.ContinueWith(t => Later(() =>
        {
            if ((string)v.Tag != uid || !Views.Contains(v)) return;
            if (t.IsFaulted || t.IsCanceled)
            {
                loaded.Remove(uid);
                var e = t.Exception == null ? null : t.Exception.Flatten().InnerException;
                v.Message = e is OutOfMemoryException ? "There is not enough memory for this series. Close other views and try again." : e is DicomException || e is IOException ? e.Message : "This series could not be opened.";
                card.State = "Can't be shown"; card.Invalidate(); v.Invalidate(); return;
            }
            v.Show(t.Result, t.Result.IsVolume ? t.Result.Count / 2 : 0); if (t.Result.Note != "") { card.State = "Some images missing"; card.Invalidate(); }
            seen[v] = v.Index; Apply(); MarkCards();
        }));
    }

    // Runs on the window's thread. Goes through its queue, not this panel, because small series finish loading before the panel is on screen
    readonly SynchronizationContext ui = SynchronizationContext.Current;
    void Later(Action act) { if (!closing.IsCancellationRequested) ui.Post(s => { if (!IsDisposed && !closing.IsCancellationRequested) act(); }, null); }

    static long SizeOf(SeriesStack s) { return s.Frames.Sum(f => (long)f.W * f.H * (f.Raw != null ? 2 : 4)); }

    void FreeMemory()
    {
        long limit = (long)(new Microsoft.VisualBasic.Devices.ComputerInfo().TotalPhysicalMemory * MemoryShare);
        var ready = loaded.Where(p => p.Value.Status == TaskStatus.RanToCompletion).OrderBy(p => lastUse[p.Key]).ToList(); long used = ready.Sum(p => SizeOf(p.Value.Result));
        foreach (var p in ready)
        {
            if (used <= limit) break;
            if (Views.Any(v => v.Stack != null && v.Stack.SeriesUid == p.Key)) continue;
            used -= SizeOf(p.Value.Result); foreach (var f in p.Value.Result.Frames) f.Wipe(); loaded.Remove(p.Key);
        }
    }

    void Thumbnails()
    {
        foreach (var c in Cards.ToList())
        {
            if (closing.IsCancellationRequested) return;
            var items = c.Items.Where(i => i.Frames > 0).OrderBy(i => i.InstanceNumber).ToList(); if (items.Count == 0) continue;
            byte[] data = null;
            try
            {
                var item = items[items.Count / 2]; if (item.Size > 200000000) continue;
                data = vault.Read(item); var frames = FrameReader.Read(DicomFile.Read(data), item); var f = frames[frames.Count / 2]; double center = 0, width = 1; if (f.Raw != null) f.DefaultWindow(out center, out width);
                Bitmap small; using (var full = f.Render(center, width, false, f.VoiLut != null && f.Centers.Length == 0, false)) { float s = Math.Min(1, 160f / Math.Max(full.Width, full.Height)); small = new Bitmap(full, Math.Max(1, (int)(full.Width * s)), Math.Max(1, (int)(full.Height * s))); }
                foreach (var x in frames) x.Wipe();
                var card = c; Later(() => { card.Picture = small; card.Invalidate(); });
            }
            catch (Exception e) { if (e is ObjectDisposedException) return; string text = e is DicomException && !FrameReader.CanShow(items[0].Syntax) ? FrameReader.SyntaxName(items[0].Syntax) + ": can't be shown" : "Can't be shown"; var card = c; Later(() => { card.State = text; card.Invalidate(); }); }
            finally { Crypto.Wipe(data); }
        }
    }

    // ---- MPR ----

    static string NativePlane(Viewport v)
    {
        if (v.Current == null || !v.Current.HasPlane) return "Axial";
        var n = v.Current.Normal; return Math.Abs(n.Z) >= Math.Abs(n.X) && Math.Abs(n.Z) >= Math.Abs(n.Y) ? "Axial" : Math.Abs(n.Y) >= Math.Abs(n.X) ? "Coronal" : "Sagittal";
    }

    SeriesStack VolumeOf(Viewport v)
    {
        var m = v.Stack as MprStack; var s = m != null ? m.Source : v.Stack as SeriesStack; if (s == null) return null;
        string problem = s.VolumeProblem(); if (problem == "") return s;
        Dialog.Tell(FindForm(), "MPR is not available", problem); return null;
    }

    public void Mpr(Viewport v, string plane, double slab, string mode)
    {
        var s = VolumeOf(v); if (s == null) return;
        var f = v.Current; Vec middle = f.Point((f.W - 1) / 2.0, (f.H - 1) / 2.0);
        var m = new MprStack(s, plane, slab, mode); int n = MprStack.Nearest(m, middle);
        v.Show(m, n < 0 ? m.Count / 2 : n); seen[v] = v.Index; Apply();
    }

    public void ThreePlanes()
    {
        var a = Active; var s = VolumeOf(a); if (s == null) return;
        double c = a.Center, w = a.WindowWidth; bool inv = a.Inverted;
        if (Views.Count < 4) SetLayout(2, 2);
        for (int i = 0; i < 3; i++) { var m = new MprStack(s, MprStack.Planes[i], 0, "Average"); Views[i].Tag = null; Views[i].Show(m, m.Count / 2); Views[i].Inverted = inv; Views[i].SetWindow(c, w); seen[Views[i]] = Views[i].Index; }
        Views[3].Tag = null; Views[3].Show(s, s.Count / 2); Views[3].Inverted = inv; Views[3].SetWindow(c, w); seen[Views[3]] = Views[3].Index;
        Activate(Views[0]); Apply(); MarkCards();
    }

    // ---- Marks, key images and notes (all stored in the encrypted index) ----

    void LoadMarks(Item i)
    {
        for (int n = 1; n <= Math.Max(1, i.Frames); n++)
        {
            string key = i.SopUid + "#" + n, saved = vault.Get("marks:" + key);
            if (saved != "") marks[key] = saved.Split('\n').Select(Mark.Load).Where(m => m != null).ToList();
            if (vault.Get("key:" + key) != "") keys.Add(key);
        }
    }

    Item ItemOf(string key) { Item i; int at = key.LastIndexOf('#'); return at > 0 && bySop.TryGetValue(key.Substring(0, at), out i) ? i : null; }
    string ImageText(string key) { var i = ItemOf(key); return i == null ? "" : " on image " + i.InstanceNumber + (i.Frames > 1 ? ", frame " + key.Substring(key.LastIndexOf('#') + 1) : ""); }
    Item Shown() { var f = Active.Current; return f == null ? null : f.Source ?? Active.Stack.Info; }

    void SaveMarks(string key)
    {
        if (key.StartsWith("mpr:")) return;   // rebuilt images aren't stored, so their measurements last until the study is closed
        vault.Set("marks:" + key, string.Join("\n", marks[key].Select(m => m.Save()).ToArray()));
        vault.Audit("Measurements changed" + ImageText(key) + ", now " + marks[key].Count, ItemOf(key));
    }

    void ClearMarks()
    {
        var f = Active.Current; if (f == null || !marks.ContainsKey(f.Key) || marks[f.Key].Count == 0) return;
        if (!Dialog.Ask(FindForm(), "Delete measurements", "Delete all " + marks[f.Key].Count + " measurement(s) on this image?", "Delete")) return;
        marks[f.Key].Clear(); Active.CancelDrawing(); SaveMarks(f.Key); foreach (var v in Views) v.Invalidate();
    }

    void ToggleKey()
    {
        var f = Active.Current; if (f == null) return;
        if (f.Key.StartsWith("mpr:")) { keyButton.Checked = false; Dialog.Tell(FindForm(), "Key image", "Only original images can be marked, not rebuilt ones."); return; }
        if (!keys.Add(f.Key)) keys.Remove(f.Key);
        vault.Set("key:" + f.Key, keys.Contains(f.Key) ? "1" : ""); vault.Audit((keys.Contains(f.Key) ? "Key image marked" : "Key image mark removed") + ImageText(f.Key), ItemOf(f.Key)); keyButton.Checked = keys.Contains(f.Key); foreach (var v in Views) v.Invalidate();
    }

    void NextKey()
    {
        var v = Active; if (v.Stack == null || v.Stack is MprStack) return;
        for (int i = 1; i <= v.Stack.Count; i++) { int n = (v.Index + i) % v.Stack.Count; if (keys.Contains(v.Stack[n].Key)) { v.GoTo(n, true); return; } }
    }

    void Notes()
    {
        var i = Active.Current != null ? Active.Current.Source ?? Active.Stack.Info : Cards.Count > 0 ? Cards[0].Items[0] : null; if (i == null) return;
        LibraryPanel.EditNotes(FindForm(), vault, i);
    }

    // ---- Other commands ----

    void Preset(int n)
    {
        var v = Active; if (v.Current == null || v.Current.Raw == null) return;
        if (v.Current.Unit != "HU") { Dialog.Tell(FindForm(), "Presets", "These presets are for CT images. Drag with the right mouse button instead, or use Automatic."); return; }
        v.SetWindow((double)Presets[n][1], (double)Presets[n][2]); Follow(v);
    }

    void Invert() { Active.Inverted = !Active.Inverted; Active.Redraw(); Follow(Active); }

    void ExactWindow()
    {
        var v = Active; if (v.Current == null || v.Current.Raw == null) return;
        string t = Dialog.Input(FindForm(), "Window", "Width and level, separated by a space:", v.WindowWidth.ToString("0.##") + " " + v.Center.ToString("0.##"), false); if (t == null) return;
        var p = t.Split(new[] { ' ', '/', ';' }, StringSplitOptions.RemoveEmptyEntries); double w, c;
        if (p.Length == 2 && double.TryParse(p[0], out w) && double.TryParse(p[1], out c) && w > 0) { v.SetWindow(c, w); Follow(v); } else Dialog.Tell(FindForm(), "Window", "Type two numbers, such as 400 40.");
    }

    void StartCine() { cine.Interval = Math.Max(15, (int)(1000 / Speed())); cine.Start(); }
    double rate; double Speed() { return rate > 0 ? rate : 10; }
    void CineSpeed()
    {
        string t = Dialog.Input(FindForm(), "Cine speed", "Images per second (1 to 60):", Speed().ToString("0.#"), false); double r;
        if (t != null && double.TryParse(t, out r) && r >= 1 && r <= 60) { rate = r; if (cine.Enabled) StartCine(); }
    }

    void ShowTags()
    {
        var f = Active.Current; if (f == null || f.Source == null) return;
        using (var w = new DocumentWindow("DICOM tags")) { var data = vault.Read(f.Source); w.ShowText(Report.Tags(DicomFile.Read(data)), true); Crypto.Wipe(data); w.ShowDialog(FindForm()); }
    }

    void SavePicture()
    {
        if (Active.Current == null) return;
        if (!hideNames && showText && !Dialog.Ask(FindForm(), "Save a picture", "The picture will show the patient's name and will NOT be encrypted. To leave the name out, cancel and use View > Hide patient names.", "Save it anyway")) return;
        using (var d = new SaveFileDialog { Filter = "PNG picture|*.png", FileName = "image.png" })
            
            {
                var about = Shown(); var owner = FindForm(); if (d.ShowDialog(owner) != DialogResult.OK) return;
                LibraryPanel.Release(owner, vault, "Saved a picture outside the vault, " + d.FileName, about, () => { using (var b = Active.Snapshot()) b.Save(d.FileName, ImageFormat.Png); });
            }
    }

    void Print()
    {
        if (Active.Current == null) return;
        using (var picture = Active.Snapshot())
        using (var doc = new PrintDocument { DocumentName = Theme.AppName })
        using (var ask = new PrintDialog { Document = doc, UseEXDialog = true })
        {
            doc.DefaultPageSettings.Landscape = picture.Width > picture.Height;
            doc.PrintPage += (s, e) => { var r = e.MarginBounds; float k = Math.Min((float)r.Width / picture.Width, (float)r.Height / picture.Height); e.Graphics.DrawImage(picture, r.X, r.Y, picture.Width * k, picture.Height * k); };
            var about = Shown(); var owner = FindForm(); if (ask.ShowDialog(owner) == DialogResult.OK) LibraryPanel.Release(owner, vault, "Printed an image on " + doc.PrinterSettings.PrinterName, about, doc.Print);
        }
    }

    // Returns true when the key was used
    public bool Key(Keys k)
    {
        var v = Active;
        switch (k)
        {
            case Keys.Up: v.GoTo(v.Index - 1, true); return true;
            case Keys.Down: v.GoTo(v.Index + 1, true); return true;
            case Keys.PageUp: v.GoTo(v.Index - 10, true); return true;
            case Keys.PageDown: v.GoTo(v.Index + 10, true); return true;
            case Keys.Home: v.GoTo(0, true); return true;
            case Keys.End: if (v.Stack != null) v.GoTo(v.Stack.Count - 1, true); return true;
            case Keys.Left: case Keys.Right:
                var usable = Cards.Where(c => c.Items.Any(i => i.Frames > 0)).ToList(); int at = v.Stack == null ? -1 : usable.FindIndex(c => c.Uid == v.Stack.SeriesUid), to = at + (k == Keys.Right ? 1 : -1);
                if (to >= 0 && to < usable.Count) Load(usable[to].Uid, v); return true;
            case Keys.Space: cineButton.Checked = !cineButton.Checked; if (cineButton.Checked) StartCine(); else cine.Stop(); return true;
            case Keys.S: SetTool(Tool.Scroll); return true; case Keys.W: SetTool(Tool.Window); return true; case Keys.Z: SetTool(Tool.Zoom); return true; case Keys.P: SetTool(Tool.Pan); return true;
            case Keys.M: SetTool(Tool.Magnify); return true; case Keys.X: SetTool(Tool.Locate); return true; case Keys.L: SetTool(Tool.Length); return true; case Keys.A: SetTool(Tool.Angle); return true;
            case Keys.B: SetTool(Tool.Cobb); return true; case Keys.E: SetTool(Tool.Ellipse); return true; case Keys.O: SetTool(Tool.Box); return true; case Keys.V: SetTool(Tool.Probe); return true;
            case Keys.N: SetTool(Tool.Arrow); return true; case Keys.T: SetTool(Tool.Text); return true;
            case Keys.I: Invert(); return true; case Keys.R: v.ResetView(); return true; case Keys.F: v.FlipH = !v.FlipH; v.Invalidate(); return true;
            case Keys.OemPeriod: v.Rotate(1); return true; case Keys.Oemcomma: v.Rotate(-1); return true;
            case Keys.H: showText = !showText; Apply(); return true; case Keys.K: ToggleKey(); return true; case Keys.J: NextKey(); return true;
            case Keys.Delete: v.DeletePicked(); return true; case Keys.Escape: v.CancelDrawing(); return true; case Keys.Back: back(); return true;
            case Keys.D0: case Keys.NumPad0: var f = v.Current; if (f != null && f.Raw != null) { double c, w; f.DefaultWindow(out c, out w); v.SetWindow(c, w); Follow(v); } return true;
        }
        if (k >= Keys.D1 && k <= Keys.D9) { Preset(k - Keys.D1); return true; }
        if (k >= Keys.NumPad1 && k <= Keys.NumPad9) { Preset(k - Keys.NumPad1); return true; }
        return false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            closing.Cancel(); cine.Dispose();
            foreach (var v in Views) v.Show(null, 0);
            foreach (var t in loaded.Values) t.ContinueWith(x => { if (x.Status == TaskStatus.RanToCompletion) foreach (var f in x.Result.Frames) f.Wipe(); });
        }
        base.Dispose(disposing);
    }
}
