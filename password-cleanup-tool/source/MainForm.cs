using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

// One checkbox in step 3 with its preview and its file
class ListOption
{
    public string Name;
    public Color Badge;
    public CheckBox Box;
    public Control Fields;
    public Action Preview;
    public Func<ListFile> Prepare;
    public override string ToString() => Name;
}

class ListFile
{
    public string FileName;
    public bool HasPasswords = true;
    public Func<string, List<string>> GetPaths = path => new List<string> { path };
    public Action<List<string>> Save;
    public List<string> Paths;
}

class MainForm : Form
{
    const string NoFilesText = "No files selected";

    readonly Label fileLabel = MakeLabel(NoFilesText);
    readonly TextBox breachedBox, personBox, categoryBox, foldersBox, statusBox;
    readonly Button browseButton = new RoundButton("Select CSV files...", true);
    readonly CheckBox includeBox = MakeCheckBox("Include passwords in this report");
    readonly CheckBox showBox = MakeCheckBox("Show passwords");
    readonly Button saveButton = new RoundButton("Save list(s)...", true);
    readonly Button clearButton = new RoundButton("Clear everything", false);
    readonly BadgeDropDown previewPicker = new BadgeDropDown(item => ((ListOption)item).Badge) { Width = Theme.Scale(210) };
    readonly ComboBox folderPicker = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = Theme.Scale(150), Anchor = AnchorStyles.Left };
    readonly Button moveButton = new RoundButton("Move selected rows", false);
    readonly FlowLayoutPanel previewRow, moveFields;
    readonly ListOption dedupe, report, myGlue, lastPass;
    readonly ListOption[] options;
    readonly Timer typingTimer = new Timer { Interval = 500 };
    readonly DataGridView grid = new DataGridView
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
        RowHeadersVisible = false, BackgroundColor = Theme.Surface, SelectionMode = DataGridViewSelectionMode.FullRowSelect, Margin = Theme.Pad(0),
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ClipboardCopyMode = DataGridViewClipboardCopyMode.Disable,
        BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, GridColor = Theme.Line,
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None, EnableHeadersVisualStyles = false,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ColumnHeadersHeight = Theme.Scale(34)
    };

    string[] files = new string[0];
    PasswordList list;
    bool updatingPicker;

    // Names and folders changed by hand, kept while boxes are ticked and unticked
    readonly Dictionary<string, string> edits = new Dictionary<string, string>(StringComparer.Ordinal);

    public MainForm()
    {
        Text = "Password Cleanup Tool " + GetType().Assembly.GetName().Version.ToString(2);
        using (var icon = GetType().Assembly.GetManifestResourceStream("window.ico")) Icon = new Icon(icon);
        Font = Theme.MakeFont(Theme.FontSize);
        ForeColor = Theme.Ink;
        BackColor = Theme.Surface;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(Theme.Scale(980), Theme.Scale(800));
        MinimumSize = new Size(Theme.Scale(820), Theme.Scale(620));
        StartPosition = FormStartPosition.CenterScreen;

        var breachedField = new Field(5);
        var personField = new Field { Width = Theme.Scale(170) };
        var categoryField = new Field { Width = Theme.Scale(100) };
        var foldersField = new Field { Width = Theme.Scale(380) };
        breachedBox = breachedField.Box;
        breachedBox.MaxLength = 0;
        personBox = personField.Box;
        categoryBox = categoryField.Box;
        foldersBox = foldersField.Box;
        dedupe = new ListOption { Name = "Clean list", Badge = Theme.Accent, Box = MakeCheckBox("Delete duplicate rows"), Preview = PreviewDedupe, Prepare = PrepareDedupe };
        report = new ListOption { Name = "Reused, compromised", Badge = Theme.Report, Box = MakeCheckBox("Find reused and compromised passwords"), Fields = includeBox, Preview = PreviewReport, Prepare = PrepareReport };
        myGlue = new ListOption
        {
            Name = "MyGlue", Badge = Theme.MyGlue, Box = MakeCheckBox("MyGlue import file (includes passwords)"), Preview = PreviewMyGlue, Prepare = PrepareMyGlue,
            Fields = MakeRow(MakeLabel("Names start with:"), personField, MakeLabel("Website category:"), categoryField)
        };
        lastPass = new ListOption
        {
            Name = "LastPass", Badge = Theme.LastPass, Box = MakeCheckBox("LastPass import file (includes passwords)"), Preview = PreviewLastPass, Prepare = PrepareLastPass,
            Fields = MakeRow(MakeLabel("Folders:"), foldersField)
        };
        options = new[] { dedupe, report, myGlue, lastPass };
        moveFields = MakeRow(MakeLabel("Folder:"), folderPicker, moveButton);
        moveFields.Margin = Theme.Pad(14, 0, 0, 0);
        previewRow = MakeRow(MakeLabel("Preview:"), previewPicker, showBox, moveFields);
        var statusField = new Field(5);
        statusBox = statusField.Box;
        statusBox.ReadOnly = true;
        statusBox.TabStop = false;

        // Stack the steps from top to bottom, with the results filling the rest
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = Theme.Pad(14, 8, 14, 14) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void addRow(Control control, SizeType size = SizeType.AutoSize)
        {
            layout.RowStyles.Add(new RowStyle(size, 100));
            layout.Controls.Add(control, 0, layout.RowStyles.Count - 1);
        }
        addRow(MakeHeading("1. Select password exports (Chrome, Edge, Brave, Firefox or LastPass)"));
        addRow(MakeRow(browseButton, fileLabel));
        addRow(MakeHeading("2. Compromised passwords (optional). Type or paste one per line"));
        addRow(MakeExampleRow(breachedField));
        addRow(MakeHeading("3. Tick the lists you want, then save"));
        addRow(MakeOptionRows());
        addRow(MakeRow(saveButton, clearButton));
        addRow(statusField);
        addRow(previewRow);
        addRow(grid, SizeType.Percent);
        Controls.Add(layout);

        StyleGrid();
        browseButton.Click += (s, e) => Browse();
        foreach (var option in options) option.Box.CheckedChanged += (s, e) => Run(() => ChooseOption(option));
        saveButton.Click += (s, e) => Run(SaveLists);
        clearButton.Click += (s, e) => ClearEverything();
        moveButton.Click += (s, e) => MoveSelectedRows();
        previewPicker.SelectedIndexChanged += (s, e) => { if (!updatingPicker) Run(ShowPreview); };
        foreach (var box in new[] { breachedBox, personBox, categoryBox, foldersBox }) box.TextChanged += (s, e) => { typingTimer.Stop(); typingTimer.Start(); };
        typingTimer.Tick += (s, e) => { if (grid.IsCurrentCellInEditMode) return; typingTimer.Stop(); Run(ShowPreview); };
        grid.CellValueChanged += RememberEdit;
        showBox.CheckedChanged += (s, e) => grid.Invalidate();
        grid.CellFormatting += MaskPassword;
        ClearEverything();
    }

    // Shrink to fit small screens
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        Location = new Point(area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);
    }

    void StyleGrid()
    {
        grid.RowTemplate.Height = Theme.Scale(30);
        grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Page;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Muted;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Page;
        grid.ColumnHeadersDefaultCellStyle.Font = Theme.MakeFont(9f, FontStyle.Bold);
        grid.ColumnHeadersDefaultCellStyle.Padding = Theme.Pad(4, 0, 0, 0);
        grid.DefaultCellStyle.BackColor = Theme.Surface;
        grid.DefaultCellStyle.ForeColor = Theme.Ink;
        grid.DefaultCellStyle.SelectionBackColor = Theme.Soft;
        grid.DefaultCellStyle.SelectionForeColor = Theme.Ink;
        grid.DefaultCellStyle.Padding = Theme.Pad(4, 0, 0, 0);
    }

    static Label MakeHeading(string text) => new Label { Text = text, AutoSize = true, Font = Theme.MakeFont(Theme.FontSize, FontStyle.Bold), Margin = Theme.Pad(0, 8, 0, 4) };

    static Label MakeLabel(string text) => new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = Theme.Pad(0, 0, 6, 0) };

    static CheckBox MakeCheckBox(string text) => new CheckBox { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Cursor = Cursors.Hand };

    // List the checkboxes with their own boxes beside them, at a fixed height so nothing jumps
    TableLayoutPanel MakeOptionRows()
    {
        var table = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < options.Length; i++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.Scale(36)));
            options[i].Box.Margin = Theme.Pad(2, 0, 14, 0);
            table.Controls.Add(options[i].Box, 0, i);
            if (options[i].Fields != null) table.Controls.Add(options[i].Fields, 1, i);
        }
        return table;
    }

    static FlowLayoutPanel MakeRow(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0) };
        row.Controls.AddRange(controls);
        return row;
    }

    // Show the entry format next to the box so it stays visible while typing
    static TableLayoutPanel MakeExampleRow(Field field)
    {
        var example = MakeLabel("Example with three passwords:\r\n    Summer2024!\r\n    Fluffy123\r\n    bob@example.com:Winter2023!\r\nPress Enter after each one. Don't separate them with commas.");
        example.Margin = Theme.Pad(14, 2, 0, 0);
        var row = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(field, 0, 0);
        row.Controls.Add(example, 1, 0);
        return row;
    }

    // Show any failure in the window with its fix instead of crashing
    void Run(Action action)
    {
        Cursor = Cursors.WaitCursor;
        try { action(); }
        catch (InvalidDataException error) { ShowStatus("RESULT: [FAIL] " + error.Message); }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            ShowStatus("[ERROR] " + error.Message, "[FIX] Close the file if it is open elsewhere, check access to the folder, and try again.", "RESULT: [FAIL] The action did not finish.");
        }
        finally { Cursor = Cursors.Default; }
    }

    void ShowStatus(params string[] lines) => statusBox.Text = string.Join("\r\n", lines);

    void ClearGrid()
    {
        grid.EndEdit();
        grid.ReadOnly = true;
        grid.Rows.Clear();
        grid.Columns.Clear();
    }

    // Drop the loaded passwords and any changes made to them
    void ForgetList()
    {
        list = null;
        files = new string[0];
        ClearGrid();
        edits.Clear();
        showBox.Checked = includeBox.Checked = false;
    }

    // Drop everything typed, ticked and loaded, ready for the next client
    void ClearEverything()
    {
        ForgetList();
        breachedBox.Clear();
        breachedBox.ClearUndo();
        personBox.Clear();
        personBox.ClearUndo();
        categoryBox.Text = MyGlueSettings.DefaultCategory;
        foldersBox.Text = LastPassSettings.DefaultFolders;
        fileLabel.Text = NoFilesText;
        foreach (var option in options) option.Box.Checked = false;
        UpdatePicker(null);
        ShowPreview();
    }

    void Browse()
    {
        using (var dialog = new OpenFileDialog { Title = "Select password exports", Filter = "CSV files (*.csv)|*.csv", Multiselect = true })
            if (dialog.ShowDialog(this) == DialogResult.OK) Run(() => LoadFiles(dialog.FileNames));
    }

    void LoadFiles(string[] paths)
    {
        ForgetList();
        fileLabel.Text = "No files loaded";
        ShowPreview();
        list = PasswordList.Load(paths);
        files = paths;
        fileLabel.Text = list.Rows.Count + " rows loaded from " + paths.Length + (paths.Length == 1 ? " file" : " files");
        ShowPreview();
    }

    // Show the ticked list's own boxes and switch the preview to it
    void ChooseOption(ListOption option)
    {
        if (option == report && !report.Box.Checked) includeBox.Checked = false;
        UpdatePicker(option);
        ShowPreview();
        if (option == myGlue && myGlue.Box.Checked && personBox.Text.Trim() == "") personBox.Focus();
    }

    void UpdatePicker(ListOption changed)
    {
        updatingPicker = true;
        var current = previewPicker.SelectedItem;
        previewPicker.Items.Clear();
        foreach (var option in options)
        {
            if (option.Fields != null) option.Fields.Visible = option.Box.Checked;
            if (option.Box.Checked) previewPicker.Items.Add(option);
        }
        if (changed != null && changed.Box.Checked) current = changed;
        if (previewPicker.Items.Count > 0) previewPicker.SelectedItem = current != null && previewPicker.Items.Contains(current) ? current : previewPicker.Items[0];
        updatingPicker = false;
    }

    // Rebuild the chosen preview from the loaded rows
    void ShowPreview()
    {
        typingTimer.Stop();
        ClearGrid();
        var option = previewPicker.Items.Count > 0 ? (ListOption)previewPicker.SelectedItem : null;
        previewRow.Visible = saveButton.Enabled = list != null && option != null;
        moveFields.Visible = option == lastPass;
        if (list == null) ShowStatus("Works offline. Only the lists you save are written, and nothing is kept in the app.");
        else if (option == null) ShowStatus("Ready. Tick the lists you want.");
        else
        {
            try { option.Preview(); }
            catch (InvalidDataException error) { ShowStatus("RESULT: [WARN] " + error.Message); }
            grid.ClearSelection();
        }
    }

    // Check every ticked list first, then ask once where to save and write them all
    void SaveLists()
    {
        grid.EndEdit();
        var ready = new List<ListFile>();
        foreach (var option in options.Where(o => o.Box.Checked))
        {
            try
            {
                var file = option.Prepare();
                if (file != null) ready.Add(file);
            }
            catch (InvalidDataException)
            {
                previewPicker.SelectedItem = option;
                throw;
            }
        }
        if (ready.Count == 0) { ShowStatus("RESULT: [PASS] No reused or compromised passwords found, so there is no report to save."); return; }
        if (!AskWhereToSave(ready)) return;

        var saved = new List<string>();
        try
        {
            foreach (var file in ready) { file.Save(file.Paths); saved.AddRange(file.Paths); }
        }
        catch (Exception error) when (saved.Count > 0 && (error is IOException || error is UnauthorizedAccessException || error is InvalidDataException))
        {
            throw new IOException(error.Message + " Saved before the error: " + string.Join(", ", saved.Select(Path.GetFileName)) + ".", error);
        }

        var secret = ready.Where(f => f.HasPasswords).SelectMany(f => f.Paths).Select(Path.GetFileName).ToList();
        MessageBox.Show(this, "Saved to " + Path.GetDirectoryName(saved[0]) + ":\r\n\r\n" + string.Join("\r\n", saved.Select(Path.GetFileName))
            + (report.Box.Checked && ready.All(f => f.FileName != Settings.ReportName) ? "\r\n\r\nNo reused or compromised passwords were found, so no report was saved." : "")
            + (secret.Count > 0 ? "\r\n\r\nPasswords are in plain text in: " + string.Join(", ", secret) + ". Delete those files when you are done." : ""), Text);
    }

    // One list gets a file name; several lists go to one folder. Original exports are never overwritten
    bool AskWhereToSave(List<ListFile> ready)
    {
        string confirmed = null;
        if (ready.Count == 1)
        {
            var name = ready[0].FileName;
            using (var dialog = new SaveFileDialog { FileName = name, InitialDirectory = Path.GetDirectoryName(files[0]), Filter = name.EndsWith(".xlsx") ? "Excel files (*.xlsx)|*.xlsx" : "CSV files (*.csv)|*.csv", DefaultExt = Path.GetExtension(name).TrimStart('.') })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                confirmed = dialog.FileName;
                ready[0].Paths = ready[0].GetPaths(confirmed);
            }
        }
        else
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose the folder for the " + ready.Count + " lists", SelectedPath = Path.GetDirectoryName(files[0]) })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                foreach (var file in ready) file.Paths = file.GetPaths(Path.Combine(dialog.SelectedPath, file.FileName));
            }
        }

        var paths = ready.SelectMany(f => f.Paths).ToList();
        if (paths.Any(p => files.Any(f => string.Equals(Path.GetFullPath(f), Path.GetFullPath(p), StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException("That would overwrite an original export. Save in a different folder or under a different name.");
        var existing = paths.Where(p => p != confirmed && File.Exists(p)).Select(Path.GetFileName).ToList();
        return existing.Count == 0 || MessageBox.Show(this, "Already in that folder:\r\n\r\n" + string.Join("\r\n", existing) + "\r\n\r\nReplace?", Text, MessageBoxButtons.YesNo) == DialogResult.Yes;
    }

    void PreviewDedupe()
    {
        var kept = list.RemoveDuplicates();
        var conflicts = PasswordList.FindConflicts(kept);
        SetColumns("Site", "Username", "Password", "Found in");
        for (int g = 0; g < conflicts.Count; g++)
            foreach (var row in conflicts[g])
                AddGridRow(g, false, PasswordList.GetSite(row.Get("url")), string.Join(", ", row.Usernames), row.Get("password"), string.Join(", ", row.Sources));
        ShowStatus("Rows read: " + list.Rows.Count + ", duplicates to remove: " + (list.Rows.Count - kept.Count) + ", rows to keep: " + kept.Count,
            conflicts.Count > 0
                ? "RESULT: [WARN] " + conflicts.Count + " site(s) saved with more than one password. All are kept. Check below which are current."
                : "RESULT: [PASS] No site is saved with more than one password.");
    }

    ListFile PrepareDedupe()
    {
        var kept = list.RemoveDuplicates();
        return new ListFile
        {
            FileName = Settings.DedupedName,
            Save = paths => { if (!list.SaveClean(kept, paths[0])) throw new InvalidDataException("The saved clean list does not match the source. Delete it and try again."); }
        };
    }

    void PreviewReport()
    {
        var result = list.Audit(breachedBox.Text);
        SetColumns("Group", "Reason", "Site", "Username", "Password", "Found in");
        foreach (var item in result.Items)
            AddGridRow(item.Group, item.Compromised, item.Group, item.Reason, item.Site, item.Usernames, item.Password, item.Sources);
        ShowStatus("Rows checked: " + list.Rows.Count,
            "Compromised entries found in use: " + (result.EntriesEntered == 0 ? "none entered" : result.EntriesMatched + " of " + result.EntriesEntered),
            "Compromised passwords: " + result.CompromisedPasswords + ", reused passwords: " + result.ReusedPasswords + ", sites to change: " + result.Items.Count,
            result.Items.Count > 0
                ? "RESULT: [WARN] Change the passwords below. Sites in the same group share one password."
                : "RESULT: [PASS] No reused or compromised passwords found.");
    }

    ListFile PrepareReport()
    {
        var result = list.Audit(breachedBox.Text);
        if (result.Items.Count == 0) return null;
        bool include = includeBox.Checked;
        return new ListFile { FileName = Settings.ReportName, HasPasswords = include, Save = paths => ExcelReport.Save(result, paths[0], include) };
    }

    // Build the MyGlue entries, then apply names changed by hand
    MyGlueList BuildMyGlue()
    {
        var person = personBox.Text.Trim();
        if (person == "") throw new InvalidDataException("Type the person's name in the \"Names start with\" box.");
        var result = MyGlueList.Build(list, person, categoryBox.Text.Trim(), breachedBox.Text);
        if (result.Entries.Count == 0) throw new InvalidDataException("None of the loaded rows has a password, so there is nothing for MyGlue. Choose another export.");
        foreach (var entry in result.Entries) entry.Name = Edited(myGlue, "Name", entry.Key, entry.Name);
        return result;
    }

    void PreviewMyGlue()
    {
        var result = BuildMyGlue();
        SetColumns("Name", "Username", "Password", "Category", "URL", "Notes");
        foreach (var entry in result.Entries)
            AddEditableRow(entry.Key, entry.Name, entry.Username, entry.Password, entry.Category, entry.Url, string.Join(" | ", entry.Notes));
        AllowEditing("Name");
        ShowStatus("Rows read: " + list.Rows.Count + ", MyGlue entries: " + result.Entries.Count + ", skipped with no password: " + result.SkippedNoPassword,
            "Marked in Notes as compromised or reused: " + result.Flagged + ", logins saved with more than one password: " + result.RepeatedLogins,
            "Double-click a name to change it.",
            "RESULT: [WARN] MyGlue may overwrite an existing entry that has the same name and username. Rename any match below first.");
    }

    ListFile PrepareMyGlue()
    {
        var result = BuildMyGlue();
        result.Validate();
        return new ListFile { FileName = MyGlueSettings.FileName, Save = paths => result.Save(paths[0]) };
    }

    // Build the LastPass entries from the full export, then apply names and folders changed by hand
    LastPassList BuildLastPass()
    {
        var folders = foldersBox.Text.Split(',').Select(f => f.Trim()).Where(f => f != "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (folders.Count == 0) throw new InvalidDataException("Type at least one folder name for LastPass.");
        var result = LastPassList.Build(list, folders);
        if (result.Entries.Count == 0) throw new InvalidDataException("No logins found to organize for LastPass. Choose another export.");
        foreach (var entry in result.Entries)
        {
            entry.Name = Edited(lastPass, "Name", entry.Key, entry.Name).Trim();
            entry.Folder = Edited(lastPass, "Folder", entry.Key, entry.Folder);
            if (entry.Folder == "") continue;

            // Keep a folder picked by hand even if it was later removed from the folder box
            var match = result.Folders.FirstOrDefault(f => f.Equals(entry.Folder, StringComparison.OrdinalIgnoreCase));
            if (match == null) result.Folders.Add(entry.Folder);
            else entry.Folder = match;
        }
        return result;
    }

    void PreviewLastPass()
    {
        var result = BuildLastPass();
        SetColumns("Name", "Folder", "Username", "Password", "URL", "Notes");
        ((DataGridViewComboBoxColumn)grid.Columns["Folder"]).Items.AddRange(new[] { "" }.Concat(result.Folders).ToArray());
        foreach (var entry in result.Entries)
            AddEditableRow(entry.Key, entry.Name, entry.Folder, entry.Username, entry.Password, entry.Url, entry.Notes.Replace("\n", " | "));
        AllowEditing("Name", "Folder");
        var picked = folderPicker.Text;
        folderPicker.Items.Clear();
        folderPicker.Items.AddRange(result.Folders.ToArray());
        folderPicker.SelectedIndex = Math.Max(0, result.Folders.IndexOf(picked));
        ShowStatus("Logins: " + result.Entries.Count + ", exact duplicates merged: " + result.DuplicatesMerged + ", without a folder: " + result.Entries.Count(e => e.Folder == ""),
            "Left out, so keep them in LastPass: " + result.SecureNotes + " secure note(s), " + result.SharedItems + " shared item(s)",
            result.EncodedPasswords > 0 ? result.EncodedPasswords + " password(s) contain codes such as &amp;. Compare them with LastPass before importing." : "Double-click a name or folder to change it. Ctrl or Shift selects several rows to move.",
            "RESULT: [WARN] Exports leave out attachments, authenticator codes and custom fields. Don't delete the originals until you have checked the import.");
    }

    ListFile PrepareLastPass()
    {
        var result = BuildLastPass();
        var blank = result.Entries.FirstOrDefault(e => e.Name == "");
        if (blank != null) throw new InvalidDataException("A LastPass name is blank for " + blank.Url + " " + blank.Username + ". Double-click it and type one.");
        return new ListFile { FileName = LastPassSettings.FileName, GetPaths = result.BatchPaths, Save = result.Save };
    }

    void MoveSelectedRows()
    {
        grid.EndEdit();
        foreach (DataGridViewRow row in grid.SelectedRows) row.Cells["Folder"].Value = folderPicker.Text;
    }

    static string EditKey(ListOption option, string column, string key) => option.Name + "\n" + column + "\n" + key;

    string Edited(ListOption option, string column, string key, string value) => edits.TryGetValue(EditKey(option, column, key), out var edited) ? edited : value;

    void RememberEdit(object sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || !(grid.Rows[e.RowIndex].Tag is string key)) return;
        var option = grid.Columns.Contains("Folder") ? lastPass : myGlue;
        edits[EditKey(option, grid.Columns[e.ColumnIndex].Name, key)] = Convert.ToString(grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value);
    }

    void AddEditableRow(string key, params object[] values)
    {
        AddGridRow(0, false, values);
        grid.Rows[grid.Rows.Count - 1].Tag = key;
    }

    void AllowEditing(params string[] names)
    {
        grid.ReadOnly = false;
        foreach (DataGridViewColumn column in grid.Columns) column.ReadOnly = !names.Contains(column.Name);
    }

    void SetColumns(params string[] names)
    {
        foreach (var name in names)
        {
            var column = name == "Folder"
                ? new DataGridViewComboBoxColumn { DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing, FlatStyle = FlatStyle.Flat }
                : (DataGridViewColumn)new DataGridViewTextBoxColumn();
            column.Name = column.HeaderText = name;
            grid.Columns.Add(column);
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            column.FillWeight = name == "Group" ? 40 : 100;
        }
    }

    // Shade alternate groups and mark compromised rows in red
    void AddGridRow(int group, bool compromised, params object[] values)
    {
        var row = grid.Rows[grid.Rows.Add(values)];
        if (group % 2 == 1) row.DefaultCellStyle.BackColor = Color.FromArgb(247, 249, 253);
        if (compromised) row.Cells["Reason"].Style.ForeColor = row.Cells["Reason"].Style.SelectionForeColor = Theme.Fail;
    }

    void MaskPassword(object sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || showBox.Checked || grid.Columns[e.ColumnIndex].Name != "Password") return;
        e.Value = Settings.PasswordMask;
        e.FormattingApplied = true;
    }

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}
