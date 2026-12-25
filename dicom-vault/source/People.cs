using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

// Who can sign in to this vault. Only administrators can open it.
class PeopleWindow : AppWindow
{
    readonly Vault vault; public readonly DarkList List = new DarkList(new[] { "Name", "Role", "Password", "Added (UTC)" }, new[] { 34, 20, 26, 20 });

    public PeopleWindow(Vault vault)
    {
        this.vault = vault; Text = "People - " + Theme.AppName; Font = Theme.Text; BackColor = Theme.Back; ForeColor = Theme.Ink; Size = new Size(Theme.S(820), Theme.S(480)); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
        var bar = Theme.Flow(false); bar.Dock = DockStyle.Top; bar.BackColor = Theme.Panel; bar.Padding = new Padding(Theme.S(10), Theme.S(6), 0, Theme.S(6));
        bar.Controls.Add(Theme.Button("Add a person", true, Add)); bar.Controls.Add(Theme.Button("New temporary password", false, Reset)); bar.Controls.Add(Theme.Button("Change role", false, Role)); bar.Controls.Add(Theme.Button("Remove", false, Remove));
        var tip = Theme.Label("Administrators can also delete studies, manage people and settings, and read the activity log. Standard users can do everything else, including saving copies.", Theme.Small, Theme.Muted, Theme.S(780)); tip.Dock = DockStyle.Bottom; tip.Padding = new Padding(Theme.S(10));
        Controls.Add(List); Controls.Add(bar); Controls.Add(tip); Fill();
    }

    public void Fill()
    {
        List.Items.Clear(); foreach (var p in vault.People) List.Items.Add(new ListViewItem(new[] { p.Name + (p == vault.Me ? " (you)" : ""), p.Admin ? "Administrator" : "Standard user", p.MustChange ? "Temporary, not used yet" : "Their own", p.Added }) { Tag = p.Key });
    }

    Person Picked() { if (List.SelectedItems.Count == 0) { Dialog.Tell(this, "People", "Select a person in the list first."); return null; } var key = (string)List.SelectedItems[0].Tag; return vault.People.FirstOrDefault(p => p.Key == key); }

    void Do(string title, Action act, string done)
    {
        var error = Busy.Run(this, title, (say, stop) => act()); if (vault.Closed) { LibraryPanel.Gone(this, error); return; }
        Fill(); if (error != null) Dialog.Tell(this, "People", error.Message); else if (done != "") Dialog.Tell(this, "People", done);
    }
    const string Again = "\n\nOlder backups still open with the old passwords. Make a new backup, and delete the old ones if someone shouldn't have access any more.";

    void Add()
    {
        string name, password; bool admin;
        using (var d = new Dialog("Add a person"))
        {
            var n = Theme.Box(false, Theme.S(420)); n.AccessibleName = "Name"; var p = Theme.Box(true, Theme.S(420)); p.AccessibleName = "Temporary password"; var a = new CheckBox { Text = "Administrator", AutoSize = true, ForeColor = Theme.Ink };
            d.Body.Controls.Add(Theme.Label("Their name", Theme.Text, Theme.Ink, 0)); d.Body.Controls.Add(n); d.Body.Controls.Add(Theme.Label("A temporary password, at least " + Passwords.Shortest + " characters. They have to choose their own when they first sign in.", Theme.Text, Theme.Ink, Theme.S(420))); d.Body.Controls.Add(p); d.Body.Controls.Add(a);
            d.Add("Add", true, DialogResult.OK); d.Add("Cancel", false, DialogResult.Cancel); d.ActiveControl = n; if (d.ShowDialog(this) != DialogResult.OK) return; name = n.Text; password = p.Text; admin = a.Checked;
        }
        if (!LibraryPanel.Confirm(this, vault)) return;
        Do("Adding " + KeyFile.Clean(name), () => vault.AddPerson(name, password, admin), "");
    }

    void Reset()
    {
        var p = Picked(); if (p == null) return;
        string password = Dialog.Input(this, "New temporary password", "Temporary password for " + p.Name + ". They have to choose their own when they next sign in:", "", true); if (password == null || !LibraryPanel.Confirm(this, vault)) return;
        Do("Changing the password", () => vault.ResetPerson(p.Key, password), p.Name + " now has a temporary password." + Again);
    }

    void Role()
    {
        var p = Picked(); if (p == null) return;
        if (!Dialog.Ask(this, "Change role", "Make " + p.Name + (p.Admin ? " a standard user?" : " an administrator?"), "Change role") || !LibraryPanel.Confirm(this, vault)) return;
        Do("Changing the role", () => vault.SetAdmin(p.Key, !p.Admin), "");
    }

    void Remove()
    {
        var p = Picked(); if (p == null) return;
        if (!Dialog.Ask(this, "Remove", "Remove " + p.Name + " from this vault? Their password will stop working. Their entries in the activity log stay.", "Remove") || !LibraryPanel.Confirm(this, vault)) return;
        Do("Removing " + p.Name, () => vault.RemovePerson(p.Key), p.Name + " can't open this vault any more." + Again);
    }
}

// The activity log, with a search, a way to save it and a record of who reviewed it
class LogWindow : AppWindow
{
    const int Most = 5000;   // lines shown at once
    readonly Vault vault; List<LogEntry> all, match; public readonly DarkList List = new DarkList(new[] { "Time (UTC)", "Person", "Action", "Patient ID", "Study", "Windows account" }, new[] { 15, 13, 34, 10, 16, 12 });
    public readonly TextBox Search = Theme.Box(false, Theme.S(240)); readonly CheckBox warnings = new CheckBox { Text = "Warnings and failed sign-ins only", AutoSize = true, ForeColor = Theme.Ink }; readonly Label status = Theme.Label("", Theme.Small, Theme.Muted, 0);

    public LogWindow(Vault vault)
    {
        this.vault = vault; vault.Audit("Opened the activity log"); Text = "Activity log - " + Theme.AppName; Font = Theme.Text; BackColor = Theme.Back; ForeColor = Theme.Ink; Size = new Size(Theme.S(1180), Theme.S(660)); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
        var area = Screen.PrimaryScreen.WorkingArea; Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        var bar = Theme.Flow(false); bar.Dock = DockStyle.Top; bar.BackColor = Theme.Panel; bar.Padding = new Padding(Theme.S(10), Theme.S(6), 0, Theme.S(6)); var tip = Theme.Label("Search", Theme.Text, Theme.Muted, 0); tip.Margin = new Padding(0, Theme.S(8), Theme.S(8), 0); warnings.Margin = new Padding(Theme.S(12), Theme.S(8), Theme.S(12), 0);
        bar.Controls.Add(tip); bar.Controls.Add(Search); bar.Controls.Add(warnings); bar.Controls.Add(Theme.Button("Mark as reviewed", true, Review)); bar.Controls.Add(Theme.Button("Save a copy...", false, Export));
        status.Dock = DockStyle.Bottom; status.Padding = new Padding(Theme.S(10), Theme.S(6), 0, Theme.S(8)); Controls.Add(List); Controls.Add(bar); Controls.Add(status);
        Search.TextChanged += (s, e) => Fill(); warnings.CheckedChanged += (s, e) => Fill(); Read();
    }

    void Read() { all = vault.AuditEntries().Select(LogEntry.Parse).Reverse().ToList(); Fill(); }

    void Fill()
    {
        var words = Search.Text.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        match = all.Where(e => (!warnings.Checked || e.Action.StartsWith("WARNING") || e.Action.StartsWith("FAILED") || e.Action.StartsWith("Wrong")) && words.All(w => e.ToString().ToLowerInvariant().Contains(w))).ToList();
        List.BeginUpdate(); List.Items.Clear(); List.Items.AddRange(match.Take(Most).Select(e => new ListViewItem(new[] { e.Time, e.Person, e.Action, e.Patient, e.Study, e.Windows })).ToArray()); List.EndUpdate();
        string last = vault.Get("log:reviewed"); status.Text = match.Count + " of " + all.Count + " entries" + (match.Count > Most ? ", newest " + Most + " shown" : "") + ".  " + (last == "" ? "Never marked as reviewed." : "Last reviewed " + last + ".");
    }

    void Review() { if (!vault.Audit("Activity log reviewed, " + all.Count + " entries")) return; vault.Set("log:reviewed", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm") + " UTC by " + vault.Me.Name); Read(); }

    void Export()
    {
        if (!Dialog.Ask(this, "Save a copy of the log", "Save the " + match.Count + " entries that match? The copy is a table for Excel. It is NOT encrypted and holds patient IDs.", "Choose where")) return;
        using (var d = new SaveFileDialog { Filter = "Table (CSV)|*.csv", FileName = "activity-log.csv" })
            if (d.ShowDialog(this) == DialogResult.OK) LibraryPanel.Release(this, vault, "Saved a copy of the activity log, " + match.Count + " entries, to " + d.FileName, null, () => File.WriteAllText(d.FileName, LogEntry.Csv(match), new System.Text.UTF8Encoding(true)));
    }
}
