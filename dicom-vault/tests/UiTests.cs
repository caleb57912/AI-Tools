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
        foreach (System.Diagnostics.ProcessThread t in p.Threads) { int need; var name = new System.Text.StringBuilder(200); GetUserObjectInformation(GetThreadDesktop(t.Id), 2, name, 400, out need); EnumThreadWindows(t.Id, (w, d) => { var a = new System.Text.StringBuilder(200); var b = new System.Text.StringBuilder(200); GetWindowText(w, a, 200); GetClassName(w, b, 200); if (a.ToString() == "DICOM Vault" && IsWindowVisible(w)) MainWindow = w; r.Add(name + ": '" + a + "' " + b + (IsWindowVisible(w) ? " visible" : " hidden")); return true; }, IntPtr.Zero); }
        return "main '" + p.MainWindowTitle + "'; " + string.Join("; ", r.Distinct().ToArray());
    }

    static bool Netstat(int id) { using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("netstat", "-ano") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })) return p.StandardOutput.ReadToEnd().Split('\n').Any(l => l.TrimEnd().EndsWith(" " + id)); }

    // Starts this program again on its own desktop, which is never shown on the screen
    static int RunWindows(bool visible)
    {
        string desktop = null;
        if (!visible) { desktop = "DicomVaultTests"; if (CreateDesktop(desktop, IntPtr.Zero, IntPtr.Zero, 0, 0x1FF, IntPtr.Zero) == IntPtr.Zero) { Console.WriteLine("FAIL  No invisible desktop: error " + Marshal.GetLastWin32Error()); return 1; } }
        var s = new Startup { desktop = desktop, flags = 0x100, input = GetStdHandle(-10), output = GetStdHandle(-11), error = GetStdHandle(-12) }; s.cb = Marshal.SizeOf(s); Started p; int code; string me = typeof(Tests).Assembly.Location;
        if (!CreateProcess(me, new System.Text.StringBuilder("\"" + me + "\" \"" + Path.Combine(work, "windows") + "\" ui"), IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref s, out p)) { Console.WriteLine("FAIL  Could not start the window tests: error " + Marshal.GetLastWin32Error()); return 1; }
        if (WaitForSingleObject(p.process, 400000) != 0) { TerminateProcess(p.process, 99); Console.WriteLine("FAIL  The window tests did not finish in time"); return 99; }
        GetExitCodeProcess(p.process, out code); return code;
    }

    static void Ui()
    {
        Program.Harden(); Application.EnableVisualStyles(); Directory.CreateDirectory(Path.Combine(work, "pictures")); string dir = Path.Combine(work, "ui-vault");
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); Application.ThreadException += (s, e) => { failed++; Console.WriteLine("FAIL  Unexpected error in a window: " + e.Exception); };
        // The real app, started like a user would
        string exe = Path.Combine(Path.GetDirectoryName(typeof(Tests).Assembly.Location), "DicomVault.exe");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--vault \"" + Path.Combine(work, "real") + "\"") { UseShellExecute = false }))
        {
            Func<bool> open = () => { p.Refresh(); return !p.HasExited && Windows(p).Contains("'DICOM Vault' WindowsForms10") && MainWindow != IntPtr.Zero; };
            Until(() => p.HasExited || open(), 15000); Pump(1500); Ok("DicomVault.exe opens and keeps running", open(), Windows(p)); Ok("It has no network connections or listening ports", !p.HasExited && !Netstat(p.Id));
            PostMessage(MainWindow, 0x10, IntPtr.Zero, IntPtr.Zero); bool closed = p.WaitForExit(8000); if (!closed) p.Kill(); Ok("It closes normally", closed && p.ExitCode == 0);
        }
        form = new MainForm(dir); form.Show(); Pump(300); var gate = (LockPanel)form.Page; Shoot("create");
        gate.NameBox.Text = Who; gate.First.Text = "short"; gate.Second.Text = "short"; gate.Go(); Ok("A short password is refused", form.Vault == null); gate.First.Text = Pass; gate.Second.Text = Pass + "!"; gate.Go(); Ok("Two different passwords are refused", form.Vault == null);
        gate.Second.Text = Pass; string recovery = ""; During(() => gate.Go(), f => { var box = All(f).OfType<TextBox>().FirstOrDefault(); if (box == null) return false; recovery = box.Text; Shoot("recovery-key", f); var ok = All(f).OfType<Button>().First(); bool blocked = !ok.Enabled; All(f).OfType<CheckBox>().First().Checked = true; Ok("Recovery key must be confirmed first", blocked && ok.Enabled); ok.PerformClick(); return true; });
        Ok("The vault opens after it is made", form.Vault != null && form.Page is LibraryPanel);

        // A CT, an earlier CT to compare, an ultrasound, a report and documents
        for (int k = 0; k < Samples.Slices; k++) { Save("ui-in\\ct\\" + k + ".dcm", Samples.Ct(k, k % 3 == 0 ? Samples.Lossless : k % 3 == 1 ? Samples.Ls : Samples.Explicit)); if (k % 2 == 0) Save("ui-in\\old\\" + k + ".dcm", Samples.Ct(k, Samples.Explicit, "1.2.826.0.1.3680043.10.998.2", "1.2.826.0.1.3680043.10.998", "20250310", 3, "CHEST CT, PRIOR")); }
        Save("ui-in\\sr.dcm", Samples.Report()); Save("ui-in\\j2k.dcm", Samples.Simple(Samples.Study + ".60", "CR", 8, 8, 1, "MONOCHROME2", 16, 16, new byte[20], null, "1.2.840.10008.1.2.4.90", true)); string pdf = Save("ui-docs\\Referral.pdf", Samples.Pdf()), txt = Save("ui-docs\\History.txt", System.Text.Encoding.UTF8.GetBytes("Made-up history")), docx = Save("ui-docs\\Letter.docx", new byte[] { 80, 75, 3, 4 });
        var lib = (LibraryPanel)form.Page; During(() => lib.Import(new[] { Path.Combine(work, "ui-in") }, false), f => { if (f.Text != "Import finished") return false; Shoot("import-result", f); return Press("OK")(f); }); Ok("Import through the window: 92 files", form.Vault.Items.Count == 92, form.Vault.Items.Count.ToString());
        During(() => lib.Import(new[] { pdf, txt, docx }, true), Press("Yes, with this study"), Press("OK")); Ok("Documents are filed with the study", form.Vault.Items.Count(i => !i.IsDicom && i.PatientId == Samples.Id) == 3 && lib.Files.Items.Count == 4, lib.Files.Items.Count.ToString()); Shoot("library");
        var search = All(lib).OfType<TextBox>().First(); search.Text = "prior"; Ok("Search narrows the list", lib.Studies.Items.Count == 1); search.Text = "zzz"; Ok("Search with no match", lib.Studies.Items.Count == 0); search.Text = ""; Ok("Clearing the search", lib.Studies.Items.Count == 2);
        During(() => LibraryPanel.OpenDocument(form, form.Vault, form.Vault.Items.First(i => i.Name == "Referral.pdf")), f => { var p = All(f).OfType<PictureBox>().FirstOrDefault(); if (p == null) return false; var c = ((Bitmap)p.Image).GetPixel(p.Image.Width / 2, p.Image.Height * 2 / 3); Ok("PDF page is drawn (blue box is blue: " + c.R + "," + c.G + "," + c.B + ")", c.B > 180 && c.R < 80); Shoot("pdf", f); f.Close(); return true; });
        During(() => LibraryPanel.OpenDocument(form, form.Vault, form.Vault.Items.First(i => i.Modality == "SR")), f => { var t = All(f).OfType<TextBox>().FirstOrDefault(); if (t == null) return false; Ok("Report opens", t.Text.Contains("Made-up test finding")); f.Close(); return true; });
        During(() => LibraryPanel.OpenDocument(form, form.Vault, form.Vault.Items.First(i => i.Name == "Letter.docx")), f => { Ok("Word file explains what to do", f.Text == "No preview"); return Press("OK")(f); });

        Click(lib, "Open images"); var view = form.Page as ViewerPanel; Ok("Study opens in the viewer", view != null); if (view == null) return; var a = view.Views[0]; Ok("Series loads", Until(() => a.Stack != null, 30000) && a.Stack.Count == 60, a.Message); Ok("The earlier study is offered for comparison", view.Cards.Any(c => c.Items[0].StudyText.Contains("PRIOR"))); Until(() => view.Cards.Count(c => c.Picture != null || c.State != "") >= 3, 15000);
        Ok("JPEG 2000 series is labeled, not silently missing", view.Cards.Any(c => c.State.Contains("JPEG 2000"))); Shoot("viewer"); Ok("Starts with the file's own window", a.WindowWidth == 400 && a.Center == 40);
        int at = a.Index; view.Key(Keys.Down); Ok("Down key moves one image", a.Index == at + 1); SendMessage(a.Handle, 0x20A, (IntPtr)(120 << 16), IntPtr.Zero); Ok("Wheel moves back", a.Index == at); view.Key(Keys.D2); Ok("Preset 2 is lung", a.WindowWidth == 1500 && a.Center == -600); view.Key(Keys.D0); Ok("0 goes back to the file's window", a.WindowWidth == 400); double was = a.WindowWidth; Drag(a, new PointF(300, 300), new PointF(360, 300), true); Ok("Right drag changes the window", a.WindowWidth > was); view.Key(Keys.D0);
        a.GoTo(36, true); PointF p1 = a.ToScreen(new PointF(100, 100)), p2 = a.ToScreen(new PointF(160, 180)); view.Key(Keys.L); Drag(a, p1, p2); string key = a.Current.Key; Ok("Length drawn with the mouse", a.Marks.ContainsKey(key) && a.Marks[key].Count == 1); bool mm; var mark = a.Marks[key][0]; Near("Its length in mm", Measure.Distance(a.Current, mark.P[0], mark.P[1], out mm), 150, 2);
        float bx = (float)((Samples.Ball.X - Samples.First.X) / 1.5 + 0.5), by = (float)((Samples.Ball.Y - Samples.First.Y) / 1.5 + 0.5); view.Key(Keys.E); Drag(a, a.ToScreen(new PointF(bx - 8, by - 8)), a.ToScreen(new PointF(bx + 8, by + 8))); Ok("Ellipse over the ball reads 700 HU", Measure.Describe(a.Current, a.Marks[key][1]).StartsWith("Mean 700 HU"), Measure.Describe(a.Current, a.Marks[key][1]));
        view.Key(Keys.A); Drag(a, a.ToScreen(new PointF(60, 160)), a.ToScreen(new PointF(60, 200))); var q = a.ToScreen(new PointF(100, 200)); Mouse(a, 0x201, 1, q.X, q.Y); Mouse(a, 0x202, 0, q.X, q.Y); Ok("Angle takes a drag and a click", a.Marks[key].Count == 3); if (a.Marks[key].Count == 3) Near("Its angle", Measure.Degrees(a.Current, a.Marks[key][2]), 90, 2);
        view.Key(Keys.N); During(() => Drag(a, a.ToScreen(new PointF(bx + 14, by - 10)), a.ToScreen(new PointF(bx + 40, by - 35))), f => { var t = All(f).OfType<TextBox>().FirstOrDefault(); if (t == null) return false; t.Text = "Dense nodule"; return Press("OK")(f); }); Ok("Arrow with a note", a.Marks[key].Count == 4 && a.Marks[key][3].Text == "Dense nodule"); view.Key(Keys.K); view.Key(Keys.S); a.CancelDrawing(); Shoot("measurements");
        view.Key(Keys.Space); at = a.Index; Pump(500); view.Key(Keys.Space); Ok("Cine plays", a.Index != at); a.GoTo(36, true);
        view.ThreePlanes(); Pump(100); Ok("Three planes in four views", view.Views.Count == 4 && view.Views[1].Stack is MprStack); view.SetTool(Tool.Locate); var ax = view.Views[0]; ax.GoTo(36, true); var hit = ax.ToScreen(new PointF(bx, by)); Mouse(ax, 0x201, 1, hit.X, hit.Y); Mouse(ax, 0x202, 0, hit.X, hit.Y); Pump(50);
        for (int i = 1; i < 3; i++) { var v = view.Views[i]; Ok("Locate finds the ball in the " + ((MprStack)v.Stack).Plane + " view", v.CrossPoint != null && v.Current.Value(v.Current.Stored((int)v.CrossPoint.Value.Y * v.Current.W + (int)v.CrossPoint.Value.X)) == 700); } Shoot("three-planes");
        view.Mpr(view.Views[1], "Coronal", 20, "MIP"); Ok("Slab MIP in a view", view.Views[1].Stack.Title.Contains("MIP")); view.SetLayout(2, 1); view.SetTool(Tool.Scroll); string cur = view.Cards.First(c => c.Items[0].StudyText == "CHEST CT" && c.Items.Count == 60).Uid, old = view.Cards.First(c => c.Items[0].StudyText.Contains("PRIOR")).Uid; view.Load(cur, view.Views[0]); view.Load(old, view.Views[1]); Until(() => view.Views.All(v => v.Stack is SeriesStack), 20000); view.Views[0].GoTo(20, true); Near("Linked scrolling matches the older scan by position, in mm off", Math.Abs(view.Views[0].Current.Origin.Z - view.Views[1].Current.Origin.Z), 0, 5); Shoot("compare");
        view.SetLayout(3, 3); Pump(50); view.SetLayout(1, 1); Until(() => view.Views[0].Stack != null, 5000);
        form.Lock("Locked for the test."); Pump(100); Ok("Locking closes the study and shows the lock screen", form.Vault == null && form.Page is LockPanel && All(form).OfType<Viewport>().Count() == 0); Shoot("locked"); gate = (LockPanel)form.Page; gate.First.Text = "wrong password here"; gate.Go(); Ok("Wrong password stays locked", form.Vault == null); gate.First.Text = Pass; gate.Go(); Ok("Right password unlocks", form.Vault != null); if (form.Vault == null) return;
        Ok("Measurements and key image were saved, encrypted", form.Vault.Extra.Keys.Count(k => k.StartsWith("marks:")) == 1 && form.Vault.Extra.Keys.Count(k => k.StartsWith("key:")) == 1); Click(form.Page, "Open images"); view = (ViewerPanel)form.Page; Ok("The study opens again after unlocking", Until(() => view.Views[0].Stack != null, 30000)); view.Views[0].GoTo(36, true); Ok("They come back on the same image", view.Views[0].Marks[view.Views[0].Current.Key].Count == 4); Shoot("reopened");
        // Loading can finish before the viewer is on screen
        using (var early = new ViewerPanel(form.Vault, form.Vault.Items.Where(i => i.StudyText.Contains("PRIOR")).ToList(), () => { })) { Thread.Sleep(1500); Ok("Images show even when they load before the window is ready", Until(() => early.Views[0].Stack != null, 5000)); }
        // Lock while a series is still being decrypted
        view.Load(view.Cards.First(c => c.Items[0].StudyText.Contains("PRIOR")).Uid, view.Views[0]); form.Lock(""); Pump(800); Ok("Locking in the middle of loading is safe", form.Vault == null && form.Page is LockPanel); gate = (LockPanel)form.Page; gate.First.Text = Pass; gate.Go(); lib = (LibraryPanel)form.Page; During(() => Click(lib, "Vault settings"), f => { Shoot("settings", f); return Press("Close")(f); });
        During(() => Busy.Run(form, "Slow work", (say, stop) => { form.BeginInvoke((Action)(() => form.Lock("Locked along with Windows."))); while (!stop()) Thread.Sleep(10); Thread.Sleep(200); form.Vault.Save(); })); Ok("A lock during an import waits for the current file", form.Vault != null); Ok("Then it locks", Until(() => form.Vault == null, 4000)); gate = (LockPanel)form.Page; gate.First.Text = Pass; gate.Go(); lib = (LibraryPanel)form.Page;
        // Lock while a dialog is open
        During(() => Click(lib, "Vault settings"), f => { form.Lock("Locked for the test."); return true; }); Ok("Locking closes open dialogs", form.Vault == null && Application.OpenForms.Count == 1, Application.OpenForms.Count.ToString()); for (int i = 0; i < 5; i++) { gate = (LockPanel)form.Page; gate.First.Text = "nope nope nope"; gate.Go(); } gate.First.Text = Pass; gate.Go(); Ok("Five wrong tries bring a waiting time", form.Vault == null && gate.Message.Contains("Too many wrong tries"), gate.Message); Shoot("waiting"); form.Lock(""); gate = (LockPanel)form.Page; gate.First.Text = Pass; gate.Go(); Ok("Starting again doesn't skip the wait", form.Vault == null && gate.Message.Contains("Too many wrong tries"), gate.Message); Pump(5500); gate.First.Text = Pass; gate.Go(); Ok("The right password works after the wait", form.Vault != null);
        PeopleUi(dir); form.Close(); Pump(100); string next; using (var v = Vault.Recover(dir, recovery, Who, Pass + " again", out next)) Ok("After closing: everything is intact", v.Verify(null).Count == 0 && v.Items.Count == 95 && v.Warning == "", v.Warning);
    }
}
