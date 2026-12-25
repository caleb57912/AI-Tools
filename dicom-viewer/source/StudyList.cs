using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

// List with dark headings that fills its width
class DarkList : ListView
{
    readonly int[] shares;
    public DarkList(string[] names, int[] shares)
    {
        this.shares = shares; View = View.Details; FullRowSelect = true; HideSelection = false; BorderStyle = BorderStyle.None; OwnerDraw = true; DoubleBuffered = true; BackColor = Theme.Back; ForeColor = Theme.Ink; Font = Theme.Text; Dock = DockStyle.Fill; ShowItemToolTips = false;
        SmallImageList = new ImageList { ImageSize = new Size(1, Theme.S(28)) };
        foreach (var n in names) Columns.Add(n);
        DrawColumnHeader += (s, e) => { using (var b = new SolidBrush(Theme.Panel)) e.Graphics.FillRectangle(b, e.Bounds); TextRenderer.DrawText(e.Graphics, e.Header.Text, Theme.Small, Inset(e.Bounds), Theme.Muted, Flags); };
        DrawItem += (s, e) => { };
        DrawSubItem += (s, e) =>
        {
            var back = e.Item.Selected ? Color.FromArgb(46, 72, 122) : e.ItemIndex % 2 == 1 ? Color.FromArgb(27, 31, 39) : BackColor;
            using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, Font, Inset(e.Bounds), ForeColor, Flags);
        };
    }
    const TextFormatFlags Flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
    static Rectangle Inset(Rectangle r) { return new Rectangle(r.X + Theme.S(6), r.Y, r.Width - Theme.S(8), r.Height); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); int room = ClientSize.Width, all = shares.Sum(), left = room; if (Columns.Count == shares.Length && room > 0) for (int i = 0; i < shares.Length; i++) left -= Columns[i].Width = i == shares.Length - 1 ? left : room * shares[i] / all; }
}

// The start screen: what is open now, with the reports of the selected study below
class StudyListPanel : Panel
{
    readonly Studies studies; readonly MainForm main;
    public readonly DarkList List = new DarkList(new[] { "Patient", "Patient ID", "Born", "Study date", "Type", "Description", "Accession", "Images" }, new[] { 20, 12, 10, 14, 8, 24, 11, 8 });
    public readonly DarkList Reports = new DarkList(new[] { "Report or document", "Type" }, new[] { 80, 20 });
    readonly TextBox search = Theme.Box(Theme.S(280)); readonly Label status = Theme.Label("", Theme.Small, Theme.Muted, 0), empty = Theme.Label("", Theme.Head, Theme.Muted, 0); readonly Panel below;
    List<List<Item>> shown = new List<List<Item>>();

    public StudyListPanel(Studies studies, MainForm main)
    {
        this.studies = studies; this.main = main; Dock = DockStyle.Fill; BackColor = Theme.Back; Font = Theme.Text;
        var top = Theme.Flow(false); top.Dock = DockStyle.Top; top.BackColor = Theme.Panel; top.Padding = new Padding(Theme.S(10), Theme.S(6), Theme.S(10), Theme.S(6));
        top.Controls.Add(Theme.Button("Open files", true, main.PickFiles)); top.Controls.Add(Theme.Button("Open folder or CD", true, main.PickFolder)); top.Controls.Add(Theme.Button("Try a practice scan", false, main.PickPractice)); top.Controls.Add(Theme.Button("View images", false, OpenSelected)); top.Controls.Add(Theme.Button("Close all", false, () => { if (main.KeepMarks()) { studies.Clear(); Fill(); } }));

        var find = Theme.Flow(false); find.Dock = DockStyle.Top; find.Padding = new Padding(Theme.S(10), Theme.S(8), 0, 0);
        var tip = Theme.Label("Search", Theme.Text, Theme.Muted, 0); tip.Margin = new Padding(0, Theme.S(7), Theme.S(8), 0); find.Controls.Add(tip); find.Controls.Add(search); status.Margin = new Padding(Theme.S(12), Theme.S(9), 0, 0); find.Controls.Add(status);
        below = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(150), Padding = new Padding(Theme.S(10), Theme.S(4), Theme.S(10), Theme.S(10)) }; below.Controls.Add(Reports);
        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(10), 0, Theme.S(10), Theme.S(4)) }; empty.AutoSize = false; empty.Dock = DockStyle.Fill; empty.TextAlign = ContentAlignment.MiddleCenter; middle.Controls.Add(List); middle.Controls.Add(empty);
        Controls.Add(middle); Controls.Add(below); Controls.Add(find); Controls.Add(top);

        search.TextChanged += (s, e) => Fill();
        List.SelectedIndexChanged += (s, e) => FillReports(); List.DoubleClick += (s, e) => OpenSelected(); Reports.DoubleClick += (s, e) => { if (Reports.SelectedItems.Count > 0) OpenReport(FindForm(), (Item)Reports.SelectedItems[0].Tag); };
        List.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) OpenSelected(); };
        Fill();
    }

    public void Fill()
    {
        var words = search.Text.ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
        shown = studies.Items.GroupBy(Studies.Group).Select(g => g.OrderByDescending(i => i.Frames > 0).ToList())
            .Where(g => { var i = g[0]; string all = (i.Patient + " " + i.PatientId + " " + i.Birth + " " + i.StudyDate + " " + i.StudyText + " " + i.Accession + " " + Types(g)).ToLowerInvariant(); return words.All(w => all.Contains(w)); })
            .OrderByDescending(g => g[0].StudyDate + g[0].StudyTime).ToList();
        string keep = List.SelectedIndices.Count > 0 ? (string)List.SelectedItems[0].Tag : "";
        List.BeginUpdate(); List.Items.Clear();
        foreach (var g in shown) { var i = g[0]; List.Items.Add(new ListViewItem(new[] { i.Patient == "" ? "(no name)" : i.Patient, i.PatientId, i.Birth, (i.StudyDate + "  " + i.StudyTime).Trim(), Types(g), i.StudyText, i.Accession, g.Sum(x => x.Frames).ToString() }) { Tag = Studies.Group(i), Selected = Studies.Group(i) == keep }); }
        if (List.SelectedIndices.Count == 0 && List.Items.Count > 0) List.Items[0].Selected = true;
        List.EndUpdate(); List.Visible = shown.Count > 0; empty.Visible = shown.Count == 0; empty.Text = studies.Items.Count == 0 ? "Drag scans, a folder or a zip file into this window,\nor click Open files.\n\nNo scans yet? Click Try a practice scan." : "No studies match your search.";
        status.Text = studies.Items.Count == 0 ? "" : shown.Count + (shown.Count == 1 ? " study" : " studies"); FillReports();
    }

    static string Types(IEnumerable<Item> g) { return string.Join(", ", g.Where(i => i.Frames > 0).Select(i => i.Modality).Distinct().ToArray()); }
    List<Item> Selected() { return List.SelectedIndices.Count == 0 || List.SelectedIndices[0] >= shown.Count ? null : shown[List.SelectedIndices[0]]; }

    void FillReports()
    {
        Reports.BeginUpdate(); Reports.Items.Clear(); var s = Selected();
        if (s != null) foreach (var i in s.Where(i => i.Frames == 0)) Reports.Items.Add(new ListViewItem(new[] { i.SeriesText == "" ? i.Name : i.SeriesText, i.Modality }) { Tag = i });
        Reports.EndUpdate(); below.Visible = Reports.Items.Count > 0;
    }

    void OpenSelected() { var s = Selected(); if (s == null) return; if (s[0].Frames > 0) main.ShowStudy(s[0]); else OpenReport(FindForm(), s[0]); }

    public static void OpenReport(Form owner, Item i)
    {
        DocumentWindow w = null;
        try { w = DocumentWindow.For(i); }
        catch (Exception e) { if (!(e is IOException || e is DicomException || e is InvalidDataException)) throw; Dialog.Tell(owner, "Can't open this", e.Message); return; }
        using (w) w.ShowDialog(owner);
    }
}

// Runs slow work in the background behind a small window with a Stop button
static class Busy
{
    public static bool Running;

    public static Exception Run(IWin32Window owner, string title, Action<Action<string>, Func<bool>> work)
    {
        using (var d = new Dialog(title))
        {
            bool stop = false, done = false; Running = true; Exception error = null;
            var text = Theme.Label("Working...", Theme.Text, Theme.Ink, 0); text.AutoSize = false; text.Size = new Size(Theme.S(420), Theme.S(44)); text.AutoEllipsis = true; d.Body.Controls.Add(text);
            d.Body.Controls.Add(new ProgressBar { Style = ProgressBarStyle.Marquee, Width = Theme.S(420), Height = Theme.S(8) }); d.ControlBox = false;
            var b = Theme.Button("Stop", false, null); b.Click += (s, e) => { stop = true; b.Enabled = false; text.Text = "Stopping..."; }; d.Buttons.Controls.Add(b);
            string latest = null; var timer = new Timer { Interval = 80 }; timer.Tick += (s, e) => { if (latest != null && !stop) text.Text = latest; if (done) d.Close(); };
            d.Shown += (s, e) => { timer.Start(); Task.Factory.StartNew(() => { try { work(t => latest = t, () => stop); } catch (Exception x) { error = x; } done = true; }, TaskCreationOptions.LongRunning); };
            d.FormClosing += (s, e) => { if (!done) e.Cancel = true; };
            try { d.ShowDialog(owner); } finally { Running = false; timer.Dispose(); } return error;
        }
    }
}
