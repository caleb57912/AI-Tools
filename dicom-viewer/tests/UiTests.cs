using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// Drives the real windows with real mouse messages
static partial class Tests
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Startup { public int cb; public string a, desktop, title; public int x, y, w, h, cx, cy, fill, flags; public short show, c; public IntPtr d, input, output, error; }
    [StructLayout(LayoutKind.Sequential)] struct Started { public IntPtr process, thread; public int id, threadId; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string app, System.Text.StringBuilder line, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr env, string folder, ref Startup s, out Started p);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms); [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code); [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint code); [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int n);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr w, int msg, IntPtr a, IntPtr b);
    static MainForm form; static int shot;

    static void Pump(int ms) { var t = System.Diagnostics.Stopwatch.StartNew(); do { Application.DoEvents(); Thread.Sleep(5); } while (t.ElapsedMilliseconds < ms); }
    static bool Until(Func<bool> done, int ms) { var t = System.Diagnostics.Stopwatch.StartNew(); while (!done()) { if (t.ElapsedMilliseconds > ms) return false; Application.DoEvents(); Thread.Sleep(5); } return true; }
    static IEnumerable<Control> All(Control c) { return c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(All(x))); }
    static void Click(Control root, string text) { All(root).OfType<Button>().First(b => b.Text == text).PerformClick(); }
    static void Shoot(string name, Form f = null) { f = f ?? form; Pump(60); using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); b.Save(Path.Combine(work, "pictures", (++shot).ToString("00") + "-" + name + ".png"), ImageFormat.Png); } }
    static void Mouse(Control c, int msg, int key, double x, double y) { SendMessage(c.Handle, msg, (IntPtr)key, (IntPtr)((int)y << 16 | (int)x & 0xFFFF)); }
    static void Drag(Control c, PointF a, PointF b, bool right = false) { int d = right ? 0x204 : 0x201, u = right ? 0x205 : 0x202, k = right ? 2 : 1; Mouse(c, d, k, a.X, a.Y); for (int i = 1; i <= 5; i++) Mouse(c, 0x200, k, a.X + (b.X - a.X) * i / 5, a.Y + (b.Y - a.Y) * i / 5); Mouse(c, u, 0, b.X, b.Y); Pump(10); }

    // Answers dialogs while a blocking call is running
    static readonly List<string> dialogs = new List<string>();
    static void During(Action act, params Func<Form, bool>[] steps)
    {
        int step = 0; bool busy = false; var timer = new System.Windows.Forms.Timer { Interval = 60 }; var clock = System.Diagnostics.Stopwatch.StartNew(); Form handled = null;
        timer.Tick += (s, e) =>
        {
            var f = Application.OpenForms.Cast<Form>().LastOrDefault(x => x != form); if (clock.ElapsedMilliseconds > 60000 && f != null) { Console.WriteLine("      closing stuck window: " + f.Text); f.Dispose(); return; }
            if (busy || f == null || f == handled || step >= steps.Length || All(f).OfType<ProgressBar>().Any()) return; busy = true; try { if (steps[step](f)) { dialogs.Add(f.Text); handled = f; step++; } } finally { busy = false; }
        }; timer.Start(); try { act(); } finally { timer.Dispose(); } if (step < steps.Length) Ok("Expected window " + (step + 1) + " appeared", false);
    }
    static Func<Form, bool> Press(string text) { return f => { var b = All(f).OfType<Button>().FirstOrDefault(x => x.Text == text); if (b == null) return false; b.PerformClick(); return true; }; }

    static IntPtr MainWindow;
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int msg, IntPtr w, IntPtr l);
    delegate bool EnumWindow(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(int thread, EnumWindow each, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, System.Text.StringBuilder text, int max);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(int thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr o, int what, System.Text.StringBuilder text, int size, out int needed);
    static string Windows(System.Diagnostics.Process p)
    {
        if (p.HasExited) return "exited with " + p.ExitCode; var r = new List<string>();
        foreach (System.Diagnostics.ProcessThread t in p.Threads) { int need; var name = new System.Text.StringBuilder(200); GetUserObjectInformation(GetThreadDesktop(t.Id), 2, name, 400, out need); EnumThreadWindows(t.Id, (w, d) => { var a = new System.Text.StringBuilder(200); var b = new System.Text.StringBuilder(200); GetWindowText(w, a, 200); GetClassName(w, b, 200); if (a.ToString() == "DICOM Viewer" && IsWindowVisible(w)) MainWindow = w; r.Add(name + ": '" + a + "' " + b + (IsWindowVisible(w) ? " visible" : " hidden")); return true; }, IntPtr.Zero); }
        return "main '" + p.MainWindowTitle + "'; " + string.Join("; ", r.Distinct().ToArray());
    }

    static bool Netstat(int id) { using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("netstat", "-ano") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })) return p.StandardOutput.ReadToEnd().Split('\n').Any(l => l.TrimEnd().EndsWith(" " + id)); }

    // Starts this program again on its own desktop, which is never shown on the screen
    static int RunWindows(bool visible)
    {
        string desktop = null;
        if (!visible) { desktop = "DicomViewerTests"; if (CreateDesktop(desktop, IntPtr.Zero, IntPtr.Zero, 0, 0x1FF, IntPtr.Zero) == IntPtr.Zero) { Console.WriteLine("FAIL  No invisible desktop: error " + Marshal.GetLastWin32Error()); return 1; } }
        var s = new Startup { desktop = desktop, flags = 0x100, input = GetStdHandle(-10), output = GetStdHandle(-11), error = GetStdHandle(-12) }; s.cb = Marshal.SizeOf(s); Started p; int code; string me = typeof(Tests).Assembly.Location;
        if (!CreateProcess(me, new System.Text.StringBuilder("\"" + me + "\" \"" + Path.Combine(work, "windows") + "\" ui"), IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref s, out p)) { Console.WriteLine("FAIL  Could not start the window tests: error " + Marshal.GetLastWin32Error()); return 1; }
        if (WaitForSingleObject(p.process, 400000) != 0) { TerminateProcess(p.process, 99); Console.WriteLine("FAIL  The window tests did not finish in time"); return 99; }
        GetExitCodeProcess(p.process, out code); return code;
    }

    static void Ui()
    {
        Program.Prepare(); Directory.CreateDirectory(Path.Combine(work, "pictures"));
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); Application.ThreadException += (s, e) => { failed++; Console.WriteLine("FAIL  Unexpected error in a window: " + e.Exception); };
        // A CT, an earlier CT to compare, a report and an image type that can't be shown
        for (int k = 0; k < Samples.Slices; k++) { Save("ui-in\\ct\\" + k + ".dcm", Samples.Ct(k, k % 3 == 0 ? Samples.Lossless : k % 3 == 1 ? Samples.Ls : Samples.Explicit)); if (k % 2 == 0) Save("ui-in\\old\\" + k + ".dcm", Samples.Ct(k, Samples.Explicit, "1.2.826.0.1.3680043.10.998.2", "1.2.826.0.1.3680043.10.998", "20250310", 3, "CHEST CT, PRIOR")); }
        Save("ui-in\\sr.dcm", Samples.Report()); Save("ui-in\\j2k.dcm", Samples.Simple(Samples.Study + ".60", "CR", 8, 8, 1, "MONOCHROME2", 16, 16, new byte[20], null, "1.2.840.10008.1.2.4.201", true)); string pet = Save("pet.dcm", Pet(null)), other = Save("other.dcm", Samples.Simple("1.2.61", "MR", 8, 8, 1, "MONOCHROME2", 16, 16, new byte[128], w => w.T(0x00100010, "PN", "OTHER^SAM").T(0x00100020, "LO", "MRN-2").T(0x0020000D, "UI", "1.2.61.1").T(0x00081030, "LO", "BRAIN MR"))), text = Save("notes.txt", new byte[] { 65 }), all = Path.Combine(work, "ui-in"), one = Path.Combine(all, "ct\\5.dcm");
        // The real app, started by opening a file with it
        string exe = Path.Combine(Path.GetDirectoryName(typeof(Tests).Assembly.Location), "DicomViewer.exe");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "\"" + one + "\"") { UseShellExecute = false }))
        {
            Func<bool> open = () => { p.Refresh(); return !p.HasExited && Windows(p).Contains("'DICOM Viewer' WindowsForms10") && MainWindow != IntPtr.Zero; };
            Until(() => p.HasExited || open(), 15000); Pump(1500); Ok("DicomViewer.exe opens a file and keeps running", open(), Windows(p)); Ok("It has no network connections or listening ports", !p.HasExited && !Netstat(p.Id));
            PostMessage(MainWindow, 0x10, IntPtr.Zero, IntPtr.Zero); bool closed = p.WaitForExit(8000); if (!closed) p.Kill(); Ok("It closes normally", closed && p.ExitCode == 0);
        }
        form = new MainForm(new string[0]); form.Show(); Pump(300); Ok("Starts with an empty list and no questions", form.Page is StudyListPanel); Shoot("start");
        During(() => form.OpenPaths(new[] { text }), f => { Ok("A file that isn't DICOM is explained", f.Text == "Nothing opened"); return Press("OK")(f); });
        During(() => form.OpenPaths(new[] { all })); Ok("One patient opens straight in the viewer", form.Page is ViewerPanel && form.Studies.Items.Count == 92, form.Studies.Items.Count.ToString()); form.OpenPaths(new[] { pet }); Ok("Opening one more file shows that file, not the start of its study", form.Page is ViewerPanel && Until(() => ((ViewerPanel)form.Page).Views[0].Stack != null, 9000) && ((ViewerPanel)form.Page).Views[0].Current.Unit == "SUV");
        form.OpenPaths(new[] { all, other }); var lib = form.Page as StudyListPanel; Ok("Two patients open as a list to choose from", lib != null); if (lib == null) return; Ok("The list shows every open study", lib.List.Items.Count == 3, lib.List.Items.Count.ToString()); Pump(100); Shoot("studies");
        var search = All(lib).OfType<TextBox>().First(); search.Text = "prior"; Ok("Search narrows the list", lib.List.Items.Count == 1); search.Text = "zzz"; Ok("Search with no match", lib.List.Items.Count == 0); search.Text = "chest"; Ok("Search by description", lib.List.Items.Count == 2, lib.List.Items.Count.ToString()); search.Text = ""; Ok("Clearing the search", lib.List.Items.Count == 3);
        During(() => StudyListPanel.OpenReport(form, form.Studies.Items.First(i => i.Modality == "SR")), f => { var t = All(f).OfType<TextBox>().FirstOrDefault(); if (t == null) return false; Ok("Report opens", t.Text.Contains("Made-up test finding")); f.Close(); return true; });
        for (int i = 0; i < lib.List.Items.Count; i++) lib.List.Items[i].Selected = lib.List.Items[i].SubItems[5].Text == "CHEST CT" && lib.List.Items[i].SubItems[7].Text.StartsWith("6");
        Click(lib, "View images"); var view = form.Page as ViewerPanel; Ok("Study opens in the viewer", view != null); if (view == null) return; var a = view.Views[0]; Ok("Series loads", Until(() => a.Stack != null, 30000) && a.Stack.Count == 60, a.Message); Ok("The earlier study is offered for comparison", view.Cards.Any(c => c.Items[0].StudyText.Contains("PRIOR"))); Until(() => view.Cards.Count(c => c.Picture != null || c.State != "") >= 3, 15000);
        Ok("A series that can't be shown is labeled, not silently missing", view.Cards.Any(c => c.State.Contains("JPEG 2000"))); foreach (var c in view.Cards.Where(c => c.Items[0].SeriesText.EndsWith(" test")).ToList()) { var under = c.Parent.Controls.Cast<Control>().Where(o => o.Top > c.Top).ToList(); int gap = under.Min(o => o.Top) - c.Top; c.Visible = false; foreach (var o in under) o.Top -= gap; } /* tidy pictures for the guide */ Shoot("viewer"); Ok("Starts with the file's own window", a.WindowWidth == 400 && a.Center == 40);
        int at = a.Index; view.Key(Keys.Down); Ok("Down key moves one image", a.Index == at + 1); SendMessage(a.Handle, 0x20A, (IntPtr)(120 << 16), IntPtr.Zero); Ok("Wheel moves back", a.Index == at); view.Key(Keys.D2); Ok("Preset 2 is lung", a.WindowWidth == 1500 && a.Center == -600); view.Key(Keys.D0); Ok("0 goes back to the file's window", a.WindowWidth == 400); double was = a.WindowWidth; Drag(a, new PointF(300, 300), new PointF(360, 300), true); Ok("Right drag changes the window", a.WindowWidth > was); view.Key(Keys.D0);
        a.GoTo(36, true); PointF p1 = a.ToScreen(new PointF(100, 100)), p2 = a.ToScreen(new PointF(160, 180)); 
        // Measurement mode: the size shows during the drag, from where the click started to where the mouse is
        var button = All(view).OfType<ToolStrip>().SelectMany(t => t.Items.OfType<ToolStripButton>()).FirstOrDefault(b => b.Text == "Measurement"); Ok("Measurement is a button of its own on the toolbar", button != null && !button.IsOnOverflow && button.Visible); button.PerformClick(); Ok("Clicking it turns the mode on", button.Checked && a.Tool == Tool.Length);
        var live = typeof(Viewport).GetField("drawing", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); Func<string> now = () => { var m = (Mark)live.GetValue(a); return m == null ? "" : Measure.Describe(a.Current, m); }; Mouse(a, 0x201, 1, p1.X, p1.Y); var sizes = new List<double>();
        foreach (double part in new[] { 0.25, 0.5, 1.0 }) { Mouse(a, 0x200, 1, p1.X + (p2.X - p1.X) * part, p1.Y + (p2.Y - p1.Y) * part); sizes.Add(double.Parse(now().Replace(" mm", ""))); }
        Ok("The distance follows the mouse while dragging", Math.Abs(sizes[0] - 37.5) < 2 && Math.Abs(sizes[1] - 75) < 2 && Math.Abs(sizes[2] - 150) < 2, string.Join(", ", sizes.Select(x => x.ToString("0.0")).ToArray())); Shoot("measurement-live"); Mouse(a, 0x202, 0, p2.X, p2.Y); Ok("Letting go keeps the measurement", now() == "" && a.Marks[a.Current.Key].Count == 1);
        Mouse(a, 0x201, 1, p1.X + 80, p1.Y); Mouse(a, 0x202, 0, p1.X + 80, p1.Y); Ok("A plain click leaves nothing behind", a.Marks[a.Current.Key].Count == 1); a.Marks[a.Current.Key].Clear(); view.SetTool(Tool.Scroll);
        view.Key(Keys.L); Drag(a, p1, p2); string key = a.Current.Key; Ok("Length drawn with the mouse", a.Marks.ContainsKey(key) && a.Marks[key].Count == 1); bool mm; var mark = a.Marks[key][0]; Near("Its length in mm", Measure.Distance(a.Current, mark.P[0], mark.P[1], out mm), 150, 2);
        float bx = (float)((Samples.Ball.X - Samples.First.X) / 1.5 + 0.5), by = (float)((Samples.Ball.Y - Samples.First.Y) / 1.5 + 0.5); view.Key(Keys.E); Drag(a, a.ToScreen(new PointF(bx - 8, by - 8)), a.ToScreen(new PointF(bx + 8, by + 8))); Ok("Ellipse over the ball reads 700 HU", Measure.Describe(a.Current, a.Marks[key][1]).StartsWith("Mean 700 HU"), Measure.Describe(a.Current, a.Marks[key][1]));
        view.Key(Keys.A); Drag(a, a.ToScreen(new PointF(60, 160)), a.ToScreen(new PointF(60, 200))); var q = a.ToScreen(new PointF(100, 200)); Mouse(a, 0x201, 1, q.X, q.Y); Mouse(a, 0x202, 0, q.X, q.Y); Ok("Angle takes a drag and a click", a.Marks[key].Count == 3); if (a.Marks[key].Count == 3) Near("Its angle", Measure.Degrees(a.Current, a.Marks[key][2]), 90, 2);
        view.Key(Keys.N); During(() => Drag(a, a.ToScreen(new PointF(bx + 14, by - 10)), a.ToScreen(new PointF(bx + 40, by - 35))), f => { var t = All(f).OfType<TextBox>().FirstOrDefault(); if (t == null) return false; t.Text = "Dense nodule"; return Press("OK")(f); }); Ok("Arrow with a note", a.Marks[key].Count == 4 && a.Marks[key][3].Text == "Dense nodule"); view.Key(Keys.K); view.Key(Keys.S); a.CancelDrawing(); Shoot("measurements");
        view.Key(Keys.Space); at = a.Index; Pump(500); view.Key(Keys.Space); Ok("Cine plays", a.Index != at); a.GoTo(36, true);
        view.ThreePlanes(); Pump(100); Ok("Three planes in four views", view.Views.Count == 4 && view.Views[1].Stack is MprStack); view.SetTool(Tool.Locate); var ax = view.Views[0]; ax.GoTo(36, true); var hit = ax.ToScreen(new PointF(bx, by)); Mouse(ax, 0x201, 1, hit.X, hit.Y); Mouse(ax, 0x202, 0, hit.X, hit.Y); Pump(50);
        for (int i = 1; i < 3; i++) { var v = view.Views[i]; Ok("Locate finds the ball in the " + ((MprStack)v.Stack).Plane + " view", v.CrossPoint != null && v.Current.Value(v.Current.Stored((int)v.CrossPoint.Value.Y * v.Current.W + (int)v.CrossPoint.Value.X)) == 700); } Shoot("three-planes");
        view.Mpr(view.Views[1], "Coronal", 20, "MIP"); Ok("Slab MIP in a view", view.Views[1].Stack.Title.Contains("MIP")); view.SetLayout(2, 1); view.SetTool(Tool.Scroll); string cur = view.Cards.First(c => c.Items[0].StudyText == "CHEST CT" && c.Items.Count == 60).Uid, old = view.Cards.First(c => c.Items[0].StudyText.Contains("PRIOR")).Uid; view.Load(cur, view.Views[0]); view.Load(old, view.Views[1]); Until(() => view.Views.All(v => v.Stack is SeriesStack), 20000); view.Views[0].GoTo(20, true); Near("Linked scrolling matches the older scan by position, in mm off", Math.Abs(view.Views[0].Current.Origin.Z - view.Views[1].Current.Origin.Z), 0, 5); Shoot("compare");
        view.SetLayout(3, 3); Pump(50); view.SetLayout(1, 1); Until(() => view.Views[0].Stack != null, 5000);
        view.Views[0].GoTo(36, true); view.CopyPicture(); Ok("Copy puts the view on the clipboard", Clipboard.ContainsImage() && Clipboard.GetImage().Width == view.Views[0].Width); string pics = Path.Combine(work, "saved"); Directory.CreateDirectory(pics); ViewerPanel.SaveKeys(view.Views[0], new List<int> { 3, 36 }, pics); ViewerPanel.SaveKeys(view.Views[0], new List<int> { 36 }, pics); Ok("Key images are saved as pictures, without replacing any", Directory.GetFiles(pics).Length == 3 && view.Views[0].Index == 36);
        var size = form.Bounds; form.FullScreen(); Pump(100); Ok("Full screen covers the whole screen", form.Bounds == Screen.FromControl(form).Bounds, form.Bounds.ToString()); form.FullScreen(); Pump(100); Ok("And back", form.Bounds == size, form.Bounds.ToString());
        view.Views[0].Colors = "Hot"; view.Views[0].Redraw(); Shoot("colors"); foreach (var m in All(view).OfType<ToolStrip>().SelectMany(t => t.Items.OfType<ToolStripDropDownButton>())) { m.ShowDropDown(); Pump(40); using (var b = new Bitmap(m.DropDown.Width, m.DropDown.Height)) { m.DropDown.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(Path.Combine(work, "pictures", "menu-" + m.Text.Replace("/", "").Trim() + ".png"), ImageFormat.Png); } m.HideDropDown(); }
        view.Key(Keys.Back); Pump(50); lib = form.Page as StudyListPanel; Ok("Backspace goes back to the list", lib != null); if (lib == null) return; for (int i = 0; i < lib.List.Items.Count; i++) lib.List.Items[i].Selected = lib.List.Items[i].SubItems[5].Text == "CHEST CT" && lib.List.Items[i].SubItems[7].Text.StartsWith("6"); Click(lib, "View images"); view = (ViewerPanel)form.Page; Ok("The study opens again", Until(() => view.Views[0].Stack != null, 30000)); view.Views[0].GoTo(36, true); Ok("Measurements and key image are still there", view.Views[0].Marks[view.Views[0].Current.Key].Count == 4 && form.Studies.Keys.Count == 1);
        // Loading can finish before the viewer is on screen
        using (var early = new ViewerPanel(form.Studies, form.Studies.Items.Where(i => i.StudyText.Contains("PRIOR")).ToList(), form)) { Thread.Sleep(1500); Ok("Images show even when they load before the window is ready", Until(() => early.Views[0].Stack != null, 5000)); }
        view.Load(view.Cards.First(c => c.Items[0].StudyText.Contains("PRIOR")).Uid, view.Views[0]); form.ShowList(); Pump(800); Ok("Leaving in the middle of loading is safe", form.Page is StudyListPanel); 
        EdgeWindows();
        // Practice scans
        form.ShowList(); PracticeScan picked = null; During(() => picked = PracticeScan.Choose(form), f => { Ok("The practice window lists every scan", PracticeScan.All.All(p => All(f).OfType<Button>().Any(b => b.Text == p.Title))); Shoot("practice", f); return Press("Head MRI")(f); }); Ok("Clicking one picks it", picked != null && picked.Folder == "mri");
        During(() => Click(form.Page, "Try a practice scan"), Press("Skin photo")); Ok("The button on the start page opens one", form.Page is ViewerPanel && form.Studies.Items.Any(i => i.Practice && i.Modality == "XC"));
        foreach (var scan in PracticeScan.All) { form.OpenPractice(scan); var pv = form.Page as ViewerPanel; bool shows = pv != null && Until(() => pv.Views[0].Stack != null, 20000); Ok("Practice scan opens in the viewer: " + scan.Title, shows && pv.Views[0].Stack.Info.Practice, pv == null ? "" : pv.Views[0].Message); if (!shows) continue; if (scan.Folder == "ct") { pv.SetLayout(2, 1); pv.Load(pv.Cards.First(c => c.Items[0].StudyText.Contains("EARLIER")).Uid, pv.Views[1]); Until(() => pv.Views[1].Stack != null, 20000); foreach (var v in pv.Views) v.SetWindow(-600, 1500); pv.Views[0].GoTo(35, true); } if (scan.Folder == "mri") { pv.SetLayout(2, 1); pv.Load(pv.Cards[1].Uid, pv.Views[1]); Until(() => pv.Views[1].Stack != null, 20000); pv.Views[0].GoTo(16, true); } if (scan.Folder == "mammogram") { pv.SetLayout(2, 1); pv.Load(pv.Cards[1].Uid, pv.Views[1]); Until(() => pv.Views[1].Stack != null, 20000); } if (scan.Folder == "pet") { pv.ThreePlanes(); pv.Mpr(pv.Views[1], "Coronal", 20, "MIP"); } if (scan.Folder == "angiogram") pv.Views[0].GoTo(10, true); Pump(700); Shoot("practice-" + scan.Folder); }
        string mine = ((ViewerPanel)form.Page).Views[0].Current.Key; form.Studies.Keys.Add(mine); int real = form.Studies.Unsaved().Count(i => !i.Practice); Ok("Marks on a practice scan can be saved, in Documents", form.Studies.Unsaved().Count == real + 1 && form.Studies.Folder(form.Studies.Unsaved().First(i => i.Practice)) == Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)); form.ShowList();
        // Unsaved measurements
        string dvm = Path.Combine(work, "ui-in\\saved.dvm"); int asked = 0; form.AskPath = (t, d) => { asked++; return null; }; var had = form.Studies.Marks.Sum(p => p.Value.Count);
        During(() => Click(form.Page, "Close all"), f => { Ok("Close all warns about unsaved measurements", f.Text == "Save measurements?"); Shoot("warning", f); return Press("Cancel")(f); }); Ok("Cancel keeps everything open", form.Studies.Items.Count > 0 && form.Studies.Marks.Sum(p => p.Value.Count) == had);
        During(() => form.Close(), Press("Cancel")); Ok("Closing the app warns too, and Cancel keeps it open", !form.IsDisposed && form.Visible); During(() => form.Close(), Press("Save")); Ok("Not choosing a file also keeps it open", asked == 1 && form.Visible && !form.IsDisposed);
        form.AskPath = (t, d) => { asked++; return dvm; }; form.Studies.Keys.Remove(mine); form.SaveNow(); Ok("Saving writes the file and says so", File.Exists(dvm) && form.Text.EndsWith("measurements saved") && form.Studies.Unsaved().Count == 0); During(() => form.SaveNow(), f => { Ok("Saving again says there is nothing new", f.Text == "Measurements"); return Press("OK")(f); }); Ok("The title goes back by itself", Until(() => form.Text == Theme.AppName, 6000));
        Click(form.Page, "Close all"); Ok("Close all doesn't ask once everything is saved", form.Studies.Items.Count == 0); form.OpenPaths(new[] { all }); Ok("The measurements are back after opening the scans again", form.Studies.Marks.Sum(p => p.Value.Count) == had && form.Studies.Unsaved().Count == 0); form.ShowList();
        Click(form.Page, "Close all"); Ok("Close all empties the list", ((StudyListPanel)form.Page).List.Items.Count == 0 && form.Studies.Items.Count == 0 && form.Studies.Marks.Count == 0);
        form.OpenPractice(PracticeScan.All[8]); var skin = (ViewerPanel)form.Page; Until(() => skin.Views[0].Stack != null, 9000); form.Studies.Keys.Add(skin.Views[0].Current.Key); form.ShowList(); Click(form.Page, "Close all"); Ok("Practice marks don't cause a warning", form.Studies.Items.Count == 0);
        form.OpenPaths(new[] { one }); view = (ViewerPanel)form.Page; Until(() => view.Views[0].Stack != null, 9000); string first = view.Views[0].Current.Key; if (!form.Studies.Keys.Remove(first)) form.Studies.Keys.Add(first); byte[] kept = File.ReadAllBytes(dvm);
        During(() => form.Close(), Press("Don't save")); Pump(100); Ok("Don't save closes the app and leaves the file alone", !form.Visible && File.ReadAllBytes(dvm).SequenceEqual(kept));
    }
}
