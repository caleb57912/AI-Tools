using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

// First screen: make a vault, sign in, or get back in with the recovery key
class LockPanel : Panel
{
    enum Mode { Create, SignIn, Upgrade, Recover, ChooseOwn }
    readonly Action<Vault> opened; readonly FlowLayoutPanel card = Theme.Flow(true); public string Folder; int wrong; DateTime waitUntil = DateTime.MinValue; Mode mode; string temporary = "", typedName = "";
    public TextBox NameBox, Key, First, Second; Label message; static string lastName = "";
    public string Message { get { return message.Text; } }

    public LockPanel(string folder, Action<Vault> opened, string note)
    {
        this.opened = opened; Folder = folder; Dock = DockStyle.Fill; BackColor = Theme.Back; Font = Theme.Text; card.BackColor = Theme.Panel; card.Padding = new Padding(Theme.S(28)); Controls.Add(card);
        card.SizeChanged += (s, e) => Place(); Resize += (s, e) => Place(); Start(note);
    }

    void Place() { card.Location = new Point(Math.Max(0, (Width - card.Width) / 2), Math.Max(0, (Height - card.Height) / 2)); }
    void Start(string note) { temporary = ""; Show(!Vault.Exists(Folder) ? Mode.Create : Vault.NeedsUpgrade(Folder) ? Mode.Upgrade : Mode.SignIn, note); }
    void Show(Mode m, string note) { mode = m; Build(note); }

    // The last person who signed in, or the only one there is
    string LikelyName()
    {
        if (mode == Mode.Create || mode == Mode.Upgrade) return "";
        try { var names = KeyFile.Load(Folder).Slots.Where(s => !s.Recovery).Select(s => s.Name).ToList(); return names.Count == 1 ? names[0] : mode == Mode.SignIn && names.Contains(lastName) ? lastName : ""; } catch (Exception e) { if (!(e is IOException || e is TamperedException || e is UnauthorizedAccessException)) throw; return ""; }
    }

    TextBox Ask(string label, bool secret, int w) { card.Controls.Add(Theme.Label(label, Theme.Text, Theme.Ink, w)); var b = Theme.Box(secret, w); b.AccessibleName = label; card.Controls.Add(b); return b; }

    void Build(string note)
    {
        card.SuspendLayout(); while (card.Controls.Count > 0) card.Controls[0].Dispose();
        int w = Theme.S(430); NameBox = Key = First = Second = null; bool fresh = mode == Mode.Create || mode == Mode.Recover || mode == Mode.ChooseOwn;
        card.Controls.Add(Theme.Label(mode == Mode.Create ? "Create your vault" : mode == Mode.Recover ? "Use the recovery key" : mode == Mode.ChooseOwn ? "Choose your own password" : mode == Mode.Upgrade ? "Upgrade your vault" : "Sign in", Theme.Title, Theme.Ink, w));
        string about = mode == Mode.Create ? "Medical images and documents you add are encrypted on this computer. You will be the vault's administrator and can add other people later. If every password and the recovery key are lost, nobody can open the vault."
            : mode == Mode.Upgrade ? "This vault was made by version 1.0. People now sign in with their own name. Type your name and the password you use now. You will be the administrator and get a new recovery key. Version 1.0 can't open the vault after this."
            : mode == Mode.Recover ? "The recovery key gives an administrator a new password. It works once, and you get a new one to write down." : mode == Mode.ChooseOwn ? "The password you signed in with was temporary. Choose one that only you know." : "";
        if (about != "") card.Controls.Add(Theme.Label(about, Theme.Text, Theme.Muted, w));
        card.Controls.Add(Theme.Label("Folder: " + Folder, Theme.Small, Theme.Muted, w));
        if (mode != Mode.ChooseOwn) { NameBox = Ask(mode == Mode.Recover ? "Administrator's name" : "Your name", false, w); NameBox.MaxLength = 64; NameBox.Text = LikelyName(); }
        if (mode == Mode.Recover) Key = Ask("Recovery key", false, w);
        First = Ask(fresh ? (mode == Mode.Create ? "Password" : "New password") + ", at least " + Vault.MinPassword + " characters" : "Password", true, w);
        if (fresh) Second = Ask("Type it again", true, w);
        message = Theme.Label(note, Theme.Text, Theme.Warn, w); card.Controls.Add(message);
        var row = Theme.Flow(false); row.MaximumSize = new Size(w, 0); row.Controls.Add(Theme.Button(mode == Mode.Create ? "Create vault" : mode == Mode.Upgrade ? "Upgrade" : mode == Mode.SignIn ? "Sign in" : "Set password", true, Go));
        if (mode == Mode.SignIn || mode == Mode.Upgrade) row.Controls.Add(Theme.Button("Use the recovery key", false, () => Show(Mode.Recover, "")));
        if (mode == Mode.Recover || mode == Mode.ChooseOwn) row.Controls.Add(Theme.Button("Back", false, () => Start("")));
        else { row.Controls.Add(Theme.Button("Choose another folder", false, Pick)); row.Controls.Add(Theme.Button("Restore a backup", false, Restore)); }
        card.Controls.Add(row);
        card.Controls.Add(Theme.Label("Not a certified medical device. Do not use it as the only basis for a diagnosis.", Theme.Small, Theme.Muted, w));
        var boxes = new[] { NameBox, Key, First, Second }.Where(b => b != null).ToList();
        foreach (var b in boxes) b.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; int n = boxes.IndexOf((TextBox)s); if (n + 1 < boxes.Count) boxes[n + 1].Focus(); else Go(); } };
        card.ResumeLayout(); Place(); if (IsHandleCreated) FocusFirst();
    }

    void FocusFirst() { (NameBox != null && NameBox.Text == "" ? NameBox : Key ?? First).Focus(); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); BeginInvoke((Action)(() => { if (!IsDisposed) FocusFirst(); })); }

    void Pick() { using (var d = new FolderBrowserDialog { Description = "Choose an existing vault, or an empty folder for a new one" }) if (d.ShowDialog(FindForm()) == DialogResult.OK) { Folder = d.SelectedPath; Start(""); } }

    void Restore()
    {
        string from, to; using (var d = new FolderBrowserDialog { Description = "Step 1 of 2: choose the folder that holds the backup", ShowNewFolderButton = false }) { if (d.ShowDialog(FindForm()) != DialogResult.OK) return; from = d.SelectedPath; }
        using (var d = new FolderBrowserDialog { Description = "Step 2 of 2: choose an empty folder on this computer for the restored vault" }) { if (d.ShowDialog(FindForm()) != DialogResult.OK) return; to = d.SelectedPath; }
        RestoreFrom(from, to);
    }

    public void RestoreFrom(string from, string to)
    {
        var error = Busy.Run(FindForm(), "Restoring", (say, stop) => Vault.Restore(from, to, (n, all) => { Busy.Check(stop); say("Copying and comparing " + (n + 1) + " of " + all); }));
        if (error != null) { message.Text = "The restore did not finish: " + error.Message; return; }
        Folder = to; Start("The backup was copied and compared. Sign in with the password you used when the backup was made. Every file is then checked.");
    }

    static bool IsWrong(Exception e) { return e is TamperedException && e.Message == new TamperedException().Message; }

    public void Go()
    {
        string name = NameBox == null ? typedName : NameBox.Text, secret = First.Text, key = Key == null ? "" : Key.Text, made = null; Vault v = null; Exception error;
        if (NameBox != null) { string p = Vault.NameProblem(name); if (p != "") { message.Text = p; NameBox.Focus(); return; } }
        if (Second != null) { string p = Vault.PasswordProblem(secret); if (p == "" && Second.Text != secret) p = "The two passwords are different."; if (p != "") { message.Text = p; return; } }
        if (mode != Mode.Create && DateTime.UtcNow < waitUntil) { message.Text = "Too many wrong tries. Wait " + Math.Ceiling((waitUntil - DateTime.UtcNow).TotalSeconds) + " seconds."; return; }
        if (secret == "") return;
        if (mode == Mode.Create) error = Busy.Run(FindForm(), "Creating your vault", (say, stop) => v = Vault.Create(Folder, name, secret, out made));
        else if (mode == Mode.Upgrade) error = Busy.Run(FindForm(), "Upgrading your vault", (say, stop) => v = Vault.Upgrade(Folder, name, secret, out made));
        else if (mode == Mode.Recover) error = Busy.Run(FindForm(), "Setting the new password", (say, stop) => v = Vault.Recover(Folder, key, name, secret, out made));
        else if (mode == Mode.ChooseOwn) error = Busy.Run(FindForm(), "Setting your password", (say, stop) => { var t = Vault.Open(Folder, name, temporary); try { t.ChangePassword(secret); } catch { t.Dispose(); throw; } v = t; });
        else error = Busy.Run(FindForm(), "Signing in", (say, stop) => { var t = Vault.Open(Folder, name, secret); if (t.Me.MustChange) t.Dispose(); else v = t; });
        if (error == null && v == null) { temporary = secret; typedName = name; Show(Mode.ChooseOwn, ""); return; }   // nothing is open until they have their own password
        First.Text = ""; if (Second != null) Second.Text = "";
        if (error == null) { lastName = v.Me.Name; temporary = ""; if (made != null) ShowRecovery(FindForm(), made); opened(v); return; }
        if (IsWrong(error)) { wrong++; if (wrong >= 5) waitUntil = DateTime.UtcNow.AddSeconds(Math.Min(300, 5 * Math.Pow(2, wrong - 5))); message.Text = mode == Mode.Recover ? "That recovery key did not work." : "Wrong name or password. Check Caps Lock. If you're sure they're right, vault.key may be damaged."; }
        else message.Text = error.Message;
        First.Focus();
    }

    public static void ShowRecovery(IWin32Window owner, string key)
    {
        using (var d = new Dialog("Your recovery key"))
        {
            d.Body.Controls.Add(Theme.Label("Write this down on paper and keep it somewhere safe, away from this computer. It lets an administrator set a new password if theirs is forgotten. It works once and won't be shown again. Any older recovery key no longer works.", Theme.Text, Theme.Ink, Theme.S(480)));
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
        if (Vault == v && v.Restored) { v.Restored = false; ((LibraryPanel)Page).Verify(this); }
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
