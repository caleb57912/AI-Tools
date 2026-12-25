using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

// First screen: make a vault or unlock one
class LockPanel : Panel
{
    readonly Action<Vault> opened; readonly FlowLayoutPanel card = Theme.Flow(true); public string Folder; int wrong; DateTime waitUntil = DateTime.MinValue; bool recovery, creating;
    public TextBox First, Second; Label message;

    public LockPanel(string folder, Action<Vault> opened, string note)
    {
        this.opened = opened; Folder = folder; creating = !Vault.Exists(folder); Dock = DockStyle.Fill; BackColor = Theme.Back; Font = Theme.Text; card.BackColor = Theme.Panel; card.Padding = new Padding(Theme.S(28)); Controls.Add(card);
        card.SizeChanged += (s, e) => Place(); Resize += (s, e) => Place(); Build(note);
    }

    void Place() { card.Location = new Point(Math.Max(0, (Width - card.Width) / 2), Math.Max(0, (Height - card.Height) / 2)); }

    void Build(string note)
    {
        card.SuspendLayout(); while (card.Controls.Count > 0) card.Controls[0].Dispose();
        int w = Theme.S(430); Second = null;
        card.Controls.Add(Theme.Label(creating ? "Create your vault" : recovery ? "Use your recovery key" : "Unlock your vault", Theme.Title, Theme.Ink, w));
        if (creating) card.Controls.Add(Theme.Label("Medical images and documents you add are encrypted on this computer. Choose a password you don't use anywhere else. If you lose both the password and the recovery key, nobody can open the vault.", Theme.Text, Theme.Muted, w));
        card.Controls.Add(Theme.Label("Folder: " + Folder, Theme.Small, Theme.Muted, w));
        card.Controls.Add(Theme.Label(recovery ? "Recovery key" : creating ? "Password, at least " + Vault.MinPassword + " characters" : "Password", Theme.Text, Theme.Ink, w)); First = Theme.Box(!recovery, w); First.AccessibleName = "Password"; card.Controls.Add(First);
        if (creating) { card.Controls.Add(Theme.Label("Type it again", Theme.Text, Theme.Ink, w)); Second = Theme.Box(true, w); Second.AccessibleName = "Type it again"; card.Controls.Add(Second); }
        message = Theme.Label(note, Theme.Text, Theme.Warn, w); card.Controls.Add(message);
        var row = Theme.Flow(false); row.Controls.Add(Theme.Button(creating ? "Create vault" : "Unlock", true, Go));
        if (!creating) row.Controls.Add(Theme.Button(recovery ? "Use the password" : "Use the recovery key", false, () => { recovery = !recovery; Build(""); })); row.Controls.Add(Theme.Button("Choose another folder", false, Pick)); card.Controls.Add(row);
        card.Controls.Add(Theme.Label("Not a certified medical device. Do not use it as the only basis for a diagnosis.", Theme.Small, Theme.Muted, w));
        foreach (var b in new[] { First, Second }) if (b != null) b.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (s == First && Second != null) Second.Focus(); else Go(); } };
        card.ResumeLayout(); Place(); if (IsHandleCreated) First.Focus();
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); BeginInvoke((Action)(() => { if (!IsDisposed) First.Focus(); })); }

    void Pick() { using (var d = new FolderBrowserDialog { Description = "Choose an existing vault, or an empty folder for a new one" }) if (d.ShowDialog(FindForm()) == DialogResult.OK) { Folder = d.SelectedPath; creating = !Vault.Exists(Folder); recovery = false; Build(""); } }

    public void Go()
    {
        string secret = First.Text;
        if (creating)
        {
            string problem = Vault.PasswordProblem(secret); if (problem == "" && Second.Text != secret) problem = "The two passwords are different."; if (problem != "") { message.Text = problem; return; }
            Vault made = null; string key = null; var error = Busy.Run(FindForm(), "Creating your vault", (say, stop) => made = Vault.Create(Folder, secret, out key));
            if (error != null) { message.Text = error.Message; return; }
            First.Text = Second.Text = ""; ShowRecovery(FindForm(), key); opened(made); return;
        }
        if (DateTime.UtcNow < waitUntil) { message.Text = "Too many wrong tries. Wait " + Math.Ceiling((waitUntil - DateTime.UtcNow).TotalSeconds) + " seconds."; return; }
        if (secret == "") return;
        Vault v = null; var failed = Busy.Run(FindForm(), "Unlocking", (say, stop) => v = Vault.Open(Folder, secret, recovery));
        First.Text = "";
        if (failed == null) { opened(v); return; }
        if (failed is TamperedException) { wrong++; if (wrong >= 5) waitUntil = DateTime.UtcNow.AddSeconds(Math.Min(300, 5 * Math.Pow(2, wrong - 5))); message.Text = recovery ? "That recovery key did not work." : "Wrong password. Check Caps Lock. If you're sure it's right, vault.key or index.dat may be damaged."; }
        else message.Text = failed.Message;
        First.Focus();
    }

    public static void ShowRecovery(IWin32Window owner, string key)
    {
        using (var d = new Dialog("Your recovery key"))
        {
            d.Body.Controls.Add(Theme.Label("Write this down on paper and keep it somewhere safe, away from this computer. It opens the vault if you forget the password, and it won't be shown again.", Theme.Text, Theme.Ink, Theme.S(480)));
            d.Body.Controls.Add(new TextBox { Text = key, ReadOnly = true, Font = new Font("Consolas", 15f), Width = Theme.S(480), TextAlign = HorizontalAlignment.Center, BackColor = Theme.Raised, ForeColor = Theme.Good, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, Theme.S(12), 0, Theme.S(12)), TabStop = false });
            var sure = new CheckBox { Text = "I wrote it down", AutoSize = true, ForeColor = Theme.Ink }; d.Body.Controls.Add(sure);
            var ok = d.Add("Continue", true, DialogResult.OK); ok.Enabled = false; sure.CheckedChanged += (s, e) => ok.Enabled = sure.Checked; d.ControlBox = false; d.FormClosing += (s, e) => { if (!sure.Checked) e.Cancel = true; };
            d.ShowDialog(owner);
        }
    }
}

class MainForm : AppWindow, IMessageFilter
{
    // ===================== VARIABLES =====================
    const int DefaultLockMinutes = 10;
    static readonly string Remembered = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DICOM Vault", "folder.txt");
    static readonly string DefaultFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "DICOM Vault");
    // =====================================================

    public Vault Vault; public Control Page; string folder; readonly bool remember; DateTime lastUse = DateTime.UtcNow; readonly Timer idle = new Timer { Interval = 1000 };

    public MainForm(string chosen)
    {
        Text = Theme.AppName; Font = Theme.Text; BackColor = Theme.Back; ForeColor = Theme.Ink; Size = new Size(Theme.S(1280), Theme.S(820)); MinimumSize = new Size(Theme.S(860), Theme.S(560)); StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;
        var area = Screen.PrimaryScreen.WorkingArea; if (Width > area.Width || Height > area.Height) Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        remember = chosen == null; folder = chosen; try { if (folder == null && File.Exists(Remembered)) folder = File.ReadAllText(Remembered).Trim(); } catch (IOException) { } if (string.IsNullOrEmpty(folder)) folder = DefaultFolder;
        ShowLock("");
        idle.Tick += (s, e) => { if (Busy.Running) { lastUse = DateTime.UtcNow; return; } if (lockNext != null) { Lock(lockNext); return; } if (Vault != null && (DateTime.UtcNow - lastUse).TotalMinutes >= LockMinutes(Vault)) Lock("Locked because the app wasn't used for a while."); }; idle.Start();
        SystemEvents.SessionSwitch += OnSession; SystemEvents.PowerModeChanged += OnPower; Application.AddMessageFilter(this);
    }


    void OnSession(object s, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.ConsoleDisconnect || e.Reason == SessionSwitchReason.RemoteDisconnect || e.Reason == SessionSwitchReason.SessionLogoff) OnUi("Locked along with Windows."); }
    void OnPower(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Suspend) OnUi("Locked because the computer went to sleep."); }
    void OnUi(string why) { if (IsHandleCreated) if (InvokeRequired) Invoke((Action)(() => Lock(why))); else Lock(why); }

    public static int LockMinutes(Vault v) { int n; return int.TryParse(v.Get("set:lock"), out n) && n >= 1 && n <= 120 ? n : DefaultLockMinutes; }

    string lockNext;

    // Any key, click or mouse movement in the app counts as use
    Point lastMouse;
    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg == 0x100 || m.Msg == 0x104 || m.Msg == 0x201 || m.Msg == 0x204 || m.Msg == 0x207 || m.Msg == 0x20A) lastUse = DateTime.UtcNow;
        else if (m.Msg == 0x200 && Cursor.Position != lastMouse) { lastMouse = Cursor.Position; lastUse = DateTime.UtcNow; }
        return false;
    }

    public void ApplySettings() { BlockCapture = Vault != null && Vault.Get("set:hide") == "1"; Protect(); }

    void Switch(Control next) { var old = Page; Page = next; Controls.Add(next); next.BringToFront(); if (old != null) { Controls.Remove(old); old.Dispose(); } }

    void ShowLock(string note) { Text = Theme.AppName; Switch(new LockPanel(folder, Opened, note)); }

    public void Opened(Vault v)
    {
        Vault = v; folder = v.Folder; lastUse = DateTime.UtcNow;
        if (remember) try { Directory.CreateDirectory(Path.GetDirectoryName(Remembered)); File.WriteAllText(Remembered, folder); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        ApplySettings(); ShowLibrary(); if (v.Warning != "") Dialog.Tell(this, "Please read", v.Warning);
    }

    public void ShowLibrary() { Text = Theme.AppName; Switch(new LibraryPanel(Vault, ShowStudy, () => Lock(""))); }
    public void ShowStudy(List<Item> items) { Switch(new ViewerPanel(Vault, items, ShowLibrary)); }

    public void Lock(string why)
    {
        if (Vault == null) return;
        if (Busy.Running) { lockNext = why; Busy.StopAll = true; return; }   // let the current file finish, then lock
        lockNext = null; var v = Vault; Vault = null;
        // Close anything that shows patient data before the keys go
        foreach (var f in Application.OpenForms.Cast<Form>().Where(f => f != this).ToList()) f.Close();
        try { v.Audit("Locked"); v.Save(); } catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; }
        ShowLock(why); v.Dispose(); ApplySettings(); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        if (keys == (Keys.Control | Keys.L)) { Lock(""); return true; }
        var viewer = Page as ViewerPanel; if (viewer != null && (keys & Keys.Modifiers) == 0 && viewer.Key(keys)) return true;
        return base.ProcessCmdKey(ref msg, keys);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Lock(""); idle.Dispose(); SystemEvents.SessionSwitch -= OnSession; SystemEvents.PowerModeChanged -= OnPower; Application.RemoveMessageFilter(this); base.OnFormClosed(e);
    }
}

static class Program
{
    [DllImport("kernel32.dll")] static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32.dll")] static extern int WerSetFlags(uint flags);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    public static void Harden()
    {
        SetDefaultDllDirectories(0x800);   // load libraries from Windows only, never from the folder the app sits in
        WerSetFlags(1);   // leave memory, which may hold patient data, out of crash reports
        SetProcessDPIAware();
    }

    [STAThread]
    static void Main(string[] args)
    {
        Harden(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += (s, e) => { var f = Application.OpenForms.Cast<Form>().FirstOrDefault(); Dialog.Tell(f, "Something went wrong", "The app hit an unexpected problem. Your stored files are not affected.\n\n" + e.Exception.GetType().Name + " in " + (e.Exception.TargetSite == null ? "" : e.Exception.TargetSite.Name)); };
        int at = Array.IndexOf(args, "--vault"); Application.Run(new MainForm(at >= 0 && at + 1 < args.Length ? Path.GetFullPath(args[at + 1]) : null));
    }
}
