using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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

// Everything in the vault: studies on top, the documents of the selected study below
class LibraryPanel : Panel
{
    readonly Vault vault; readonly Action<List<Item>> open; readonly Action lockNow;
    public readonly DarkList Studies = new DarkList(new[] { "Patient", "Patient ID", "Born", "Study date", "Type", "Description", "Accession", "Images", "Files" }, new[] { 20, 12, 10, 14, 8, 22, 11, 7, 6 });
    public readonly DarkList Files = new DarkList(new[] { "Document or report", "Type", "Size", "Added (UTC)" }, new[] { 50, 15, 12, 18 });
    readonly TextBox search = Theme.Box(false, Theme.S(280)); readonly Label status = Theme.Label("", Theme.Small, Theme.Muted, 0), backup = Theme.Label("", Theme.Small, Theme.Muted, 0), empty = Theme.Label("Nothing here yet. Click Import DICOM, or drag files and folders into this window.", Theme.Head, Theme.Muted, 0);
    List<List<Item>> shown = new List<List<Item>>();

    static string Group(Item i) { return i.PatientId + "|" + i.StudyUid; }
    static string NoteKey(Item i) { return "note:" + Group(i); }

    public LibraryPanel(Vault vault, Action<List<Item>> open, Action lockNow)
    {
        this.vault = vault; this.open = open; this.lockNow = lockNow; Dock = DockStyle.Fill; BackColor = Theme.Back; Font = Theme.Text; AllowDrop = true;
        var top = Theme.Flow(false); top.Dock = DockStyle.Top; top.BackColor = Theme.Panel; top.Padding = new Padding(Theme.S(10), Theme.S(6), Theme.S(10), Theme.S(6));
        top.Controls.Add(Theme.Button("Import DICOM files", true, () => PickFiles(false))); top.Controls.Add(Theme.Button("Import folder or CD", true, PickFolder)); top.Controls.Add(Theme.Button("Add documents", false, () => PickFiles(true)));
        top.Controls.Add(Theme.Button("Open images", false, OpenSelected)); top.Controls.Add(Theme.Button("Notes", false, () => { var s = Selected(); if (s != null) EditNotes(FindForm(), vault, s[0]); }));
        top.Controls.Add(Theme.Button("Save a copy", false, Export)); if (vault.IsAdmin) top.Controls.Add(Theme.Button("Delete", false, Delete));
        top.Controls.Add(Theme.Button("Vault settings", false, Settings)); top.Controls.Add(Theme.Button("Lock", false, lockNow));
        backup.Margin = new Padding(Theme.S(12), Theme.S(9), 0, 0);

        var find = Theme.Flow(false); find.Dock = DockStyle.Top; find.Padding = new Padding(Theme.S(10), Theme.S(8), 0, 0);
        var tip = Theme.Label("Search", Theme.Text, Theme.Muted, 0); tip.Margin = new Padding(0, Theme.S(7), Theme.S(8), 0); find.Controls.Add(tip); find.Controls.Add(search); status.Margin = new Padding(Theme.S(12), Theme.S(9), 0, 0); find.Controls.Add(status); find.Controls.Add(backup);
        if (vault.IsAdmin && vault.FailedBefore > 0) { var failed = Theme.Label(vault.FailedBefore + " failed sign-in(s) since last time. See the activity log.", Theme.Small, Theme.Warn, 0); failed.Margin = new Padding(Theme.S(12), Theme.S(9), 0, 0); find.Controls.Add(failed); }
        var below = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(190), Padding = new Padding(Theme.S(10), Theme.S(4), Theme.S(10), Theme.S(10)) }; below.Controls.Add(Files);
        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(10), 0, Theme.S(10), Theme.S(4)) }; empty.AutoSize = false; empty.Dock = DockStyle.Fill; empty.TextAlign = ContentAlignment.MiddleCenter; middle.Controls.Add(Studies); middle.Controls.Add(empty);
        Controls.Add(middle); Controls.Add(below); Controls.Add(find); Controls.Add(top);

        search.TextChanged += (s, e) => Fill();
        Studies.SelectedIndexChanged += (s, e) => FillFiles(); Studies.DoubleClick += (s, e) => OpenSelected(); Files.DoubleClick += (s, e) => { if (Files.SelectedItems.Count > 0) OpenDocument(FindForm(), vault, (Item)Files.SelectedItems[0].Tag); };
        Studies.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) OpenSelected(); if (e.KeyCode == Keys.Delete) Delete(); };
        DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
        DragDrop += (s, e) => { var paths = (string[])e.Data.GetData(DataFormats.FileDrop); BeginInvoke((Action)(() => Import(paths, false))); };
        Fill();
    }

    public void Fill()
    {
        var words = search.Text.ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
        shown = vault.Items.GroupBy(Group).Select(g => g.OrderByDescending(i => i.IsDicom).ToList())
            .Where(g => { string all = string.Join(" ", g.Take(1).Concat(g.Where(i => !i.IsDicom)).Select(i => i.Patient + " " + i.PatientId + " " + i.Birth + " " + i.StudyDate + " " + i.StudyText + " " + i.Accession + " " + i.Name).ToArray()).ToLowerInvariant() + " " + Types(g).ToLowerInvariant(); return words.All(w => all.Contains(w)); })
            .OrderByDescending(g => g[0].StudyDate + g[0].StudyTime).ToList();
        string keep = Studies.SelectedIndices.Count > 0 && Studies.SelectedItems[0].Tag != null ? (string)Studies.SelectedItems[0].Tag : "";
        Studies.BeginUpdate(); Studies.Items.Clear();
        foreach (var g in shown)
        {
            var i = g[0]; int docs = g.Count(x => x.Frames == 0);
            Studies.Items.Add(new ListViewItem(new[] { i.Patient == "" ? "(no name)" : i.Patient, i.PatientId, i.Birth, (i.StudyDate + "  " + i.StudyTime).Trim(), Types(g), i.StudyText, i.Accession, g.Sum(x => x.Frames).ToString(), docs == 0 ? "" : docs.ToString() }) { Tag = Group(i), Selected = Group(i) == keep });
        }
        if (Studies.SelectedIndices.Count == 0 && Studies.Items.Count > 0) Studies.Items[0].Selected = true;
        Studies.EndUpdate(); Studies.Visible = shown.Count > 0; empty.Visible = shown.Count == 0; empty.Text = vault.Items.Count == 0 ? "Nothing here yet. Click Import DICOM files, or drag files and folders into this window." : "No studies match your search.";
        status.Text = shown.Count + (shown.Count == 1 ? " study, " : " studies, ") + SizeText(vault.Items.Sum(i => i.Size)) + " stored, all encrypted";
        ShowBackupAge();
        FillFiles();
    }

    const int BackupDays = 7;   // remind after this many days
    void ShowBackupAge()
    {
        int age = vault.BackupAge(); bool late = vault.Items.Count > 0 && (age < 0 || age >= BackupDays);
        backup.Text = age < 0 ? (vault.Items.Count == 0 ? "" : "Not backed up yet. Use Vault settings to make a backup.") : "Last backup: " + (age == 0 ? "today" : age == 1 ? "yesterday" : age + " days ago") + (late ? ". Time for a new one." : ""); backup.ForeColor = late ? Theme.Warn : Theme.Muted;
    }

    static string Types(IEnumerable<Item> g) { return string.Join(", ", g.Where(i => i.Frames > 0).Select(i => i.Modality).Distinct().ToArray()); }
    static string SizeText(long n) { return n >= 1L << 30 ? (n / (double)(1L << 30)).ToString("0.0") + " GB" : n >= 1 << 20 ? (n / (double)(1 << 20)).ToString("0.0") + " MB" : Math.Max(1, n / 1024) + " KB"; }

    List<Item> Selected() { return Studies.SelectedIndices.Count == 0 || Studies.SelectedIndices[0] >= shown.Count ? null : shown[Studies.SelectedIndices[0]]; }

    void FillFiles()
    {
        Files.BeginUpdate(); Files.Items.Clear(); var s = Selected();
        if (s != null) foreach (var i in s.Where(i => i.Frames == 0)) Files.Items.Add(new ListViewItem(new[] { i.IsDicom ? (i.SeriesText == "" ? i.Name : i.SeriesText) : i.Name, i.IsDicom ? "DICOM " + i.Modality : Path.GetExtension(i.Name).TrimStart('.').ToUpperInvariant(), SizeText(i.Size), i.Added }) { Tag = i });
        Files.EndUpdate();
    }

    // Opens the study along with the patient's other studies, so they can be compared
    void OpenSelected()
    {
        var s = Selected(); if (s == null) return;
        if (!s.Any(i => i.Frames > 0)) { if (Files.Items.Count > 0) OpenDocument(FindForm(), vault, (Item)Files.Items[0].Tag); return; }
        var first = s[0]; var all = s.Where(i => i.IsDicom).ToList();
        // Only studies with the same ID, name and birth date count as the same patient
        if (first.PatientId != "") foreach (var g in shown.Concat(vault.Items.GroupBy(Group).Select(g => g.ToList())).GroupBy(g => Group(g[0])).Select(g => g.First())) if (Group(g[0]) != Group(first) && g[0].PatientId == first.PatientId && g[0].Patient == first.Patient && g[0].Birth == first.Birth) all.AddRange(g.Where(i => i.IsDicom && i.Frames > 0));
        open(all);
    }

    void PickFiles(bool documents)
    {
        using (var d = new OpenFileDialog { Multiselect = true, Title = documents ? "Choose documents to encrypt and store" : "Choose DICOM files or zip files", Filter = documents ? "All files|*.*" : "DICOM and zip|*.dcm;*.dicom;*.ima;*.zip|All files|*.*", FilterIndex = 1 })
            if (d.ShowDialog(FindForm()) == DialogResult.OK) Import(d.FileNames, documents);
    }

    void PickFolder() { using (var d = new FolderBrowserDialog { Description = "Choose a folder, CD or USB drive that holds DICOM files", ShowNewFolderButton = false }) if (d.ShowDialog(FindForm()) == DialogResult.OK) Import(new[] { d.SelectedPath }, false); }

    public void Import(string[] paths, bool documents)
    {
        if (IsDisposed) return;   // the vault was locked while a file window was open
        var s = Selected(); Item study = documents && s != null && s[0].StudyUid != "documents" ? s[0] : null;
        if (study != null)
            using (var d = new Dialog("Add documents"))
            {
                d.Body.Controls.Add(Theme.Label("File these with this study?\n\n" + study.Patient + ", ID " + study.PatientId + "\n" + study.StudyDate + "  " + study.StudyText, Theme.Text, Theme.Ink, Theme.S(460)));
                d.Add("Yes, with this study", true, DialogResult.Yes); d.Add("No, keep separate", false, DialogResult.No); d.Add("Cancel", false, DialogResult.Cancel);
                var answer = d.ShowDialog(FindForm()); if (answer == DialogResult.Cancel) return; if (answer == DialogResult.No) study = null;
            }
        ImportResult r = null;
        var error = Busy.Run(FindForm(), documents ? "Adding documents" : "Importing", (say, stop) => r = documents ? Importer.Documents(vault, paths, study, say, stop) : Importer.Dicom(vault, paths, say, stop));
        Fill();
        Dialog.Tell(FindForm(), error == null ? "Import finished" : "Import stopped", (error == null ? "" : "The import stopped: " + error.Message + "\n\n") + (r == null ? "" : r.Summary()));
    }

    public static void OpenDocument(Form owner, Vault vault, Item i)
    {
        DocumentWindow w = null; byte[] data = null;
        var error = Busy.Run(owner, "Decrypting", (say, stop) => data = vault.Read(i));
        try { if (error != null) throw error; w = DocumentWindow.For(i, data); }
        catch (Exception e) { if (!(e is IOException || e is DicomException || e is TamperedException)) throw; Dialog.Tell(owner, "Can't open this", e.Message); return; }
        finally { Crypto.Wipe(data); }
        vault.Audit("Opened document " + i.Name, i);
        if (w == null) { Dialog.Tell(owner, "No preview", "This type of file can't be shown inside the app. Use Save a copy to open it in another program. The saved copy is not encrypted, so delete it when you're done."); return; }
        using (w) w.ShowDialog(owner);
    }

    public static void EditNotes(Form owner, Vault vault, Item i)
    {
        using (var d = new Dialog("Notes"))
        {
            var box = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Size = new Size(Theme.S(560), Theme.S(300)), Font = new Font("Segoe UI", 10.5f), BackColor = Theme.Raised, ForeColor = Theme.Ink, BorderStyle = BorderStyle.FixedSingle, Text = vault.Get(NoteKey(i)) };
            d.Body.Controls.Add(Theme.Label(i.Patient + ", ID " + i.PatientId + "\n" + i.StudyDate + "  " + i.StudyText, Theme.Text, Theme.Muted, 0)); d.Body.Controls.Add(box);
            d.Add("Save", true, DialogResult.OK); d.Add("Cancel", false, DialogResult.Cancel); d.AcceptButton = null; d.ActiveControl = box;
            if (d.ShowDialog(owner) == DialogResult.OK && box.Text != vault.Get(NoteKey(i))) { vault.Audit("Notes changed", i); vault.Set(NoteKey(i), box.Text); }
        }
    }

    void Export()
    {
        var s = Selected(); if (s == null) return; bool anonymous;
        using (var d = new Dialog("Save a copy"))
        {
            var picked = Files.SelectedItems.Count > 0 && Files.ContainsFocus ? Files.SelectedItems.Cast<ListViewItem>().Select(x => (Item)x.Tag).ToList() : null; if (picked != null) s = picked;
            d.Body.Controls.Add(Theme.Label("Save " + s.Count + " file(s) outside the vault. Copies are NOT encrypted, so anyone who can open the folder can read them.", Theme.Text, Theme.Ink, Theme.S(470)));
            var clean = new CheckBox { Text = "Remove patient details (images only, no documents)", AutoSize = true, ForeColor = Theme.Ink, Margin = new Padding(0, Theme.S(8), 0, 0) }; d.Body.Controls.Add(clean);
            d.Body.Controls.Add(Theme.Label("This removes names, dates, IDs and free text from the file details. It can't remove text that is part of the picture itself, which is common in ultrasound and scanned images, or a face that can be rebuilt from a head scan. Check every image before you share it.", Theme.Small, Theme.Muted, Theme.S(470)));
            d.Add("Choose a folder", true, DialogResult.OK); d.Add("Cancel", false, DialogResult.Cancel); if (d.ShowDialog(FindForm()) != DialogResult.OK) return; anonymous = clean.Checked;
        }
        string target; using (var d = new FolderBrowserDialog { Description = "Where should the unencrypted copies go?" }) { if (d.ShowDialog(FindForm()) != DialogResult.OK) return; target = d.SelectedPath; }
        if (IsDisposed) return;
        int saved = 0, left = 0; var error = Busy.Run(FindForm(), "Saving copies", (say, stop) => ExportTo(vault, s, target, anonymous, say, stop, out saved, out left));
        Dialog.Tell(FindForm(), "Save a copy", (error == null ? "" : "Stopped early: " + error.Message + "\n\n") + saved + " file(s) saved to " + target + (left > 0 ? "\n" + left + " file(s) were left out because they aren't images." : "") + "\n\nThese copies are not encrypted.");
    }

    public static void ExportTo(Vault vault, List<Item> items, string target, bool anonymous, Action<string> say, Func<bool> stop, out int saved, out int left)
    {
        saved = left = 0; string salt = Crypto.Hex(Crypto.Random(32)), alias = "ANON-" + Crypto.Hex(Crypto.Random(4)).ToUpperInvariant();
        try
        {
            foreach (var i in items)
            {
                if (stop()) break;
                say("Saving " + (saved + 1) + " of " + items.Count);
                if (!anonymous) { vault.ExportTo(i, Importer.FreeName(target, i.IsDicom && Path.GetExtension(i.Name) == "" ? i.Name + ".dcm" : i.Name)); saved++; continue; }
                if (i.Frames == 0) { left++; continue; }
                var data = vault.Read(i); var file = DicomFile.Read(data); Crypto.Wipe(data); Anonymizer.Clean(file.Data, alias, salt);
                using (var f = new FileStream(Importer.FreeName(target, "image-" + (saved + 1).ToString("00000") + ".dcm"), FileMode.CreateNew)) { var bytes = file.Write(); f.Write(bytes, 0, bytes.Length); }
                saved++;
            }
        }
        finally { vault.Audit("Saved " + saved + (anonymous ? " anonymized" : "") + " file(s) outside the vault, in " + target, items[0]); }
    }

    void Delete()
    {
        if (!vault.IsAdmin) return;
        List<Item> what; string name;
        if (Files.ContainsFocus && Files.SelectedItems.Count > 0) { what = Files.SelectedItems.Cast<ListViewItem>().Select(x => (Item)x.Tag).ToList(); name = what.Count == 1 ? what[0].Name : what.Count + " documents"; }
        else { what = Selected(); if (what == null) return; name = "the whole study:\n\n" + what[0].Patient + ", ID " + what[0].PatientId + "\n" + what[0].StudyDate + "  " + what[0].StudyText + "\n" + what.Count + " file(s)"; }
        if (!Dialog.Ask(FindForm(), "Delete for good", "Delete " + name + "\n\nThis can't be undone, and the files do not go to the Recycle Bin. Copies in a backup stay there until you back up to that folder again.", "Delete for good")) return;
        foreach (var i in what) for (int n = 1; n <= Math.Max(1, i.Frames); n++) { vault.Extra.Remove("marks:" + i.SopUid + "#" + n); vault.Extra.Remove("key:" + i.SopUid + "#" + n); }
        if (!vault.Items.Except(what).Any(i => Group(i) == Group(what[0]))) vault.Extra.Remove(NoteKey(what[0]));
        int count = what.Count; vault.Audit("Deleted " + count + " file(s)", what[0]); vault.Delete(what); Fill();
    }

    // ---- Vault settings ----

    void Settings()
    {
        using (var d = new Dialog("Vault settings"))
        {
            d.Body.Controls.Add(Theme.Label("Vault folder: " + vault.Folder, Theme.Small, Theme.Muted, Theme.S(480))); d.Body.Controls.Add(Theme.Label("Signed in as " + vault.Me.Name + (vault.IsAdmin ? ", administrator" : ", standard user"), Theme.Small, Theme.Muted, Theme.S(480)));
            var row = Theme.Flow(false); row.Controls.Add(Theme.Label("Lock after this many minutes without use:  ", Theme.Text, Theme.Ink, 0)); var minutes = new NumericUpDown { Minimum = 1, Maximum = 120, Value = MainForm.LockMinutes(vault), Width = Theme.S(70), BackColor = Theme.Raised, ForeColor = Theme.Ink }; row.Controls.Add(minutes);
            var hide = new CheckBox { Text = "Block screenshots and screen sharing of this window", AutoSize = true, ForeColor = Theme.Ink, Checked = vault.Get("set:hide") == "1", Margin = new Padding(0, Theme.S(6), 0, Theme.S(10)) }; if (vault.IsAdmin) { d.Body.Controls.Add(row); d.Body.Controls.Add(hide); }
            d.Body.Controls.Add(Theme.Button("Back up the vault...", false, () => Backup(d))); d.Body.Controls.Add(Theme.Button("Check every stored file for damage", false, () => Verify(d))); d.Body.Controls.Add(Theme.Button("Change my password...", false, () => ChangePassword(d)));
            if (vault.IsAdmin)
            {
                d.Body.Controls.Add(Theme.Button("People...", false, () => { using (var w = new PeopleWindow(vault)) w.ShowDialog(d); })); d.Body.Controls.Add(Theme.Button("Activity log...", false, () => { using (var w = new LogWindow(vault)) w.ShowDialog(d); }));
                d.Body.Controls.Add(Theme.Button("Replace the recovery key...", false, () => NewRecovery(d))); d.Add("Save", true, DialogResult.OK);
            }
            d.Add("Close", false, DialogResult.Cancel);
            if (d.ShowDialog(FindForm()) != DialogResult.OK || vault.Closed) { if (!vault.Closed) ShowBackupAge(); return; }
            vault.Extra["set:lock"] = ((int)minutes.Value).ToString(); vault.Audit("Settings changed: lock after " + minutes.Value + " min, screenshots " + (hide.Checked ? "blocked" : "allowed")); vault.Set("set:hide", hide.Checked ? "1" : "");
            ((MainForm)FindForm()).ApplySettings(); ShowBackupAge();
        }
    }

    // A change that could not be finished closes the vault, so the next sign-in can finish it
    public static void Gone(Form from, Exception error)
    {
        var main = Application.OpenForms.OfType<MainForm>().FirstOrDefault(); if (main != null) main.BeginInvoke((Action)(() => main.Lock(error == null ? "" : error.Message)));
    }

    // For anything that leaves the vault: a print, a picture, a copy of the log. It goes in the activity log first.
    // When the vault was locked while a Windows dialog was open, or the log can't be written, nothing leaves.
    public static bool Release(Form owner, Vault vault, string what, Item about, Action act)
    {
        try
        {
            bool open = vault.Audit(what, about); if (owner != null && owner.IsDisposed) owner = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            if (!open) { if (owner != null) Dialog.Tell(owner, "Stopped", "The vault was locked in the meantime, so nothing was saved or printed."); return false; }
            act(); return true;
        }
        catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException || e is System.Drawing.Printing.InvalidPrinterException || e is ExternalException || e is System.ComponentModel.Win32Exception)) throw; vault.Audit("That did not finish: " + what, about); if (owner != null) Dialog.Tell(owner, "That did not work", e.Message); return false; }
    }

    void Backup(Form owner)
    {
        string target; using (var d = new FolderBrowserDialog { Description = "Choose an empty folder, ideally on another drive, or an earlier backup of this vault" }) { if (d.ShowDialog(owner) != DialogResult.OK) return; target = d.SelectedPath; }
        if (IsDisposed) return;
        int n = 0; var error = Busy.Run(owner, "Backing up", (say, stop) => n = vault.Backup(target, (i, all) => { Busy.Check(stop); say("Copying and comparing " + (i + 1) + " of " + all); })); var bad = vault.BackupProblems;
        Dialog.Tell(owner, "Backup", error != null ? "The backup did not finish: " + error.Message + "\n\nRun it again to the same folder." : bad.Count > 0 ? "WARNING: " + bad.Count + " file(s) in the vault have a problem:\n\n" + string.Join("\n", bad.ToArray()) : n + " file(s) copied. Every file in the backup was compared with the vault and matches. The backup is encrypted and opens with the passwords in use now. After a password change, make a new backup.");
    }

    public void Verify(Form owner)
    {
        List<string> bad = null; var error = Busy.Run(owner, "Checking", (say, stop) => bad = vault.Verify((i, all) => { Busy.Check(stop); say("Checking " + (i + 1) + " of " + all); }));
        vault.Audit(error != null ? "A check of the stored files was stopped" : "Checked " + vault.Items.Count + " file(s): " + bad.Count + " problem(s)");
        Dialog.Tell(owner, "Check finished", error != null ? error.Message : bad.Count == 0 ? "All " + vault.Items.Count + " file(s) are complete and unchanged." : bad.Count + " file(s) have a problem. To get them back, lock the vault and use Restore a backup:\n\n" + string.Join("\n", bad.ToArray()));
    }

    public static bool Confirm(Form owner, Vault vault)
    {
        string p = Dialog.Input(owner, "Confirm", "Type your own password to confirm:", "", true); if (p == null || vault.Closed) return false; bool ok = false;
        Busy.Run(owner, "Checking the password", (say, stop) => ok = vault.CheckPassword(p)); if (!ok) { vault.Audit("Wrong password when changing security settings"); Dialog.Tell(owner, "Confirm", "That password is not right."); } return ok;
    }

    void ChangePassword(Form owner)
    {
        if (!Confirm(owner, vault)) return;
        string a = Dialog.Input(owner, "New password", "New password, at least " + Passwords.Shortest + " characters:", "", true); if (a == null) return;
        string problem = Passwords.Problem(a, vault.Me.Name); if (problem != "") { Dialog.Tell(owner, "New password", problem); return; }
        if (Dialog.Input(owner, "New password", "Type it again:", "", true) != a) { Dialog.Tell(owner, "New password", "The two passwords were different. Nothing was changed."); return; }
        if (vault.Closed) return; var error = Busy.Run(owner, "Changing the password", (say, stop) => vault.ChangePassword(a)); if (vault.Closed) { Gone(owner, error); return; }
        Dialog.Tell(owner, "New password", error == null ? "Password changed. The old one no longer opens this vault, even with an old copy of its key file. Older backups still open with the old password, so make a new backup and delete the old ones." : error.Message);
    }

    void NewRecovery(Form owner)
    {
        if (!Confirm(owner, vault)) return; string key = null; var error = Busy.Run(owner, "Making a new key", (say, stop) => key = vault.ReplaceRecoveryKey()); if (vault.Closed) { Gone(owner, error); return; }
        if (error != null) Dialog.Tell(owner, "Recovery key", error.Message); else LockPanel.ShowRecovery(owner, key);
    }
}

// Runs slow work in the background behind a small window with a Stop button
static class Busy
{
    public static bool Running, StopAll;

    public static void Check(Func<bool> stop) { if (stop()) throw new OperationCanceledException("Stopped before the end."); }

    public static Exception Run(IWin32Window owner, string title, Action<Action<string>, Func<bool>> work)
    {
        using (var d = new Dialog(title))
        {
            bool stop = false, done = false; Running = true; StopAll = false; Exception error = null;
            var text = Theme.Label("Working...", Theme.Text, Theme.Ink, 0); text.AutoSize = false; text.Size = new Size(Theme.S(420), Theme.S(44)); text.AutoEllipsis = true; d.Body.Controls.Add(text);
            d.Body.Controls.Add(new ProgressBar { Style = ProgressBarStyle.Marquee, Width = Theme.S(420), Height = Theme.S(8) }); d.ControlBox = false;
            var b = Theme.Button("Stop", false, null); b.Click += (s, e) => { stop = true; b.Enabled = false; text.Text = "Stopping..."; }; d.Buttons.Controls.Add(b);
            string latest = null; var timer = new Timer { Interval = 80 }; timer.Tick += (s, e) => { if (latest != null && !stop) text.Text = latest; if (done) d.Close(); };
            d.Shown += (s, e) => { timer.Start(); Task.Factory.StartNew(() => { try { work(t => latest = t, () => stop || StopAll); } catch (Exception x) { error = x; } done = true; }, TaskCreationOptions.LongRunning); };
            d.FormClosing += (s, e) => { if (!done) e.Cancel = true; };
            try { d.ShowDialog(owner); } finally { Running = false; timer.Dispose(); } return error;
        }
    }
}
