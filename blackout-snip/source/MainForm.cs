using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

class MainForm : Form
{
    // ===================== VARIABLES =====================
    const string AppName = "Blackout Snip";
    const string SnipNameFormat = "'Snip 'yyyy-MM-dd HHmmss";
    const string StartText = "Open files, drop them here, or take a new snip";

    // Time for this window to fade out before the screen is copied
    const int HideDelay = 300;
    // =====================================================

    readonly Canvas canvas = new Canvas { EmptyText = StartText, AllowDrop = true };
    readonly RoundButton openButton = new RoundButton("Open files...", true);
    readonly RoundButton newButton = new RoundButton("New snip", false);
    readonly RoundButton removeButton = new RoundButton("Remove from list", false);
    readonly RoundButton boxButton = new RoundButton("Black box", false);
    readonly RoundButton brushButton = new RoundButton("Black brush", false);
    readonly RoundButton cropButton = new RoundButton("Crop", false);
    readonly CheckBox faintBox = new CheckBox { Text = "Show faint marks", AutoSize = true, Anchor = AnchorStyles.Left, Margin = Theme.Pad(6, 0, 12, 0) };
    readonly RoundButton backButton = new RoundButton("<", false);
    readonly RoundButton nextButton = new RoundButton(">", false);
    readonly Label pageLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Theme.Muted };
    readonly RoundButton copyButton = new RoundButton("Copy picture", false);
    readonly RoundButton saveButton = new RoundButton("Save clean copy...", true);
    readonly RoundButton saveAllButton = new RoundButton("Save all...", true);
    readonly RoundButton cancelButton = new RoundButton("Cancel", false);
    readonly ListBox list = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false, HorizontalScrollbar = true };
    readonly TextBox details = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Surface, TabStop = false };
    readonly Label status = new Label { Dock = DockStyle.Fill, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Margin = Theme.Pad(2, 4, 0, 0), UseMnemonic = false };

    CancellationTokenSource work;
    ScrubFile shown;
    int page;
    bool refreshing;

    ScrubFile Current => (list.SelectedItem as Row)?.File;

    // One line in the file list
    class Row
    {
        public ScrubFile File;
        public bool Shared;
        public override string ToString() => (File.State == "" ? "" : File.State + "  ") + File.Name;
    }

    public MainForm()
    {
        Text = AppName + " " + GetType().Assembly.GetName().Version.ToString(2);
        using (var icon = GetType().Assembly.GetManifestResourceStream("window.ico")) Icon = new Icon(icon);
        Font = Theme.MakeFont(Theme.FontSize);
        ForeColor = Theme.Ink;
        BackColor = Theme.Surface;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(Theme.Scale(1080), Theme.Scale(740));

        // Never open larger than the screen
        var room = Screen.PrimaryScreen.WorkingArea.Size;
        MinimumSize = new Size(Math.Min(Theme.Scale(820), room.Width), Math.Min(Theme.Scale(560), room.Height));
        Size = new Size(Math.Min(Width, room.Width), Math.Min(Height, room.Height));
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        AllowDrop = true;

        // Steps from top to bottom, with the file list on the left and the page on the right
        var side = MakeTable(1);
        AddRow(side, list, SizeType.Percent, 40);
        AddRow(side, MakeHeading("What was found"));
        AddRow(side, details, SizeType.Percent, 60);
        var viewer = MakeTable(1);
        AddRow(viewer, MakeRow(boxButton, brushButton, cropButton, faintBox));
        AddRow(viewer, canvas, SizeType.Percent, 100);
        AddRow(viewer, MakeRow(backButton, pageLabel, nextButton));
        var middle = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Theme.Pad(0) };
        middle.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.Scale(280)));
        middle.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        middle.Controls.Add(side, 0, 0);
        middle.Controls.Add(viewer, 1, 0);
        side.Margin = Theme.Pad(0, 0, 10, 0);
        var layout = MakeTable(1);
        layout.Padding = Theme.Pad(14, 8, 14, 6);
        AddRow(layout, MakeHeading("1. Add files"));
        AddRow(layout, MakeRow(openButton, newButton, removeButton));
        AddRow(layout, MakeHeading("2. Drag over anything private"));
        AddRow(layout, middle, SizeType.Percent, 100);
        AddRow(layout, MakeHeading("3. Save clean copies. Your original files are never changed"));
        AddRow(layout, MakeRow(saveButton, saveAllButton, copyButton, cancelButton));
        AddRow(layout, status, SizeType.Absolute, Theme.Scale(48));
        Controls.Add(layout);

        openButton.Click += async (s, e) => await ChooseFiles();
        newButton.Click += async (s, e) => await NewSnip();
        removeButton.Click += (s, e) => RemoveCurrent();
        boxButton.Click += (s, e) => ChooseTool(Tool.Box);
        brushButton.Click += (s, e) => ChooseTool(Tool.Brush);
        cropButton.Click += (s, e) => ChooseTool(Tool.Crop);
        faintBox.CheckedChanged += (s, e) => canvas.ShowFaint = faintBox.Checked;
        backButton.Click += (s, e) => ShowPage(page - 1);
        nextButton.Click += (s, e) => ShowPage(page + 1);
        copyButton.Click += (s, e) => CopyPicture();
        saveButton.Click += async (s, e) => await SaveOne();
        saveAllButton.Click += async (s, e) => await SaveAll();
        cancelButton.Click += (s, e) => work?.Cancel();
        list.SelectedIndexChanged += (s, e) => { if (!refreshing) ShowPage(0); };
        canvas.Edited += EditPage;
        foreach (var target in new Control[] { this, canvas })
        {
            target.DragEnter += (s, e) => { if (work == null && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            target.DragDrop += async (s, e) => await AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));
        }
        FormClosing += (s, e) => { if (work != null) { work.Cancel(); e.Cancel = true; Say("Stopping. Close the window again in a moment.", Theme.Muted); } };
        ChooseTool(Tool.Box);
        ShowPage(0);
        Say("Works offline. Pictures, PDFs, Word, Excel, PowerPoint, audio and video.", Theme.Muted);
    }

    // ---------- Adding files ----------
    async Task ChooseFiles()
    {
        using (var dialog = new OpenFileDialog { Multiselect = true, Filter = ScrubFile.OpenFilter })
            if (dialog.ShowDialog(this) == DialogResult.OK) await AddFiles(dialog.FileNames);
    }

    async Task AddFiles(string[] paths)
    {
        if (work != null) return;
        var problems = new List<string>();
        Row last = null;
        await Run(async cancel =>
        {
            foreach (string path in paths)
            {
                cancel.ThrowIfCancellationRequested();
                Say("Opening " + Path.GetFileName(path), Theme.Muted);
                if (IsOriginal(path)) { problems.Add(Path.GetFileName(path) + " is already in the list."); continue; }
                try
                {
                    var file = await Task.Run(() => ScrubFile.Open(path));
                    list.Items.Add(last = new Row { File = file });
                }
                catch (Exception problem) { problems.Add(Path.GetFileName(path) + ": " + Explain(problem)); }
            }
        });
        if (last != null) list.SelectedItem = last;
        if (problems.Count > 0) Say("FAIL: " + problems[0] + (problems.Count > 1 ? " (" + (problems.Count - 1) + " more could not be opened)" : ""), Theme.Fail);
        else if (last != null) Say("Check what was found, black out anything private, then save. Scroll to zoom, and drag with the right button to move around.", Theme.Muted);
    }

    // Hide this window, let the user pick an area, then show it here
    async Task NewSnip()
    {
        if (!Visible || work != null) return;
        Hide();
        try
        {
            await Task.Delay(HideDelay);
            var picture = ScreenPicker.Pick();
            if (picture == null) return;
            var row = new Row { File = new SnipFile(picture, DateTime.Now.ToString(SnipNameFormat) + ".png") };
            list.Items.Add(row);
            list.SelectedItem = row;
            Say("Drag over anything private. It's erased for good when you let go. Press Esc while dragging to cancel.", Theme.Muted);
        }
        catch (Exception problem) { Say("FAIL: The screen could not be captured. Try again. (" + problem.Message + ")", Theme.Fail); }
        finally
        {
            Show();
            Activate();
        }
    }

    void RemoveCurrent()
    {
        var row = list.SelectedItem as Row;
        if (row == null || work != null) return;
        int index = list.SelectedIndex;
        canvas.Picture = null;
        list.Items.Remove(row);
        row.File.Dispose();
        if (list.Items.Count > 0) list.SelectedIndex = Math.Min(index, list.Items.Count - 1);
        else ShowPage(0);
    }

    // ---------- Looking and marking ----------
    void ShowPage(int number)
    {
        page = number;
        var file = Current;
        canvas.EmptyText = file == null ? StartText : "No preview for this kind of file.\nThe box on the left shows what was found.";
        try { canvas.Picture = file == null || file.PageCount == 0 ? null : file.GetPage(number); }
        catch (Exception problem) { canvas.Picture = null; Say("FAIL: This page could not be shown. " + Explain(problem), Theme.Fail); }
        if (shown != null && shown != file) shown.Release();
        shown = file;
        details.Text = file == null ? "" : Describe(file);
        ShowState();
    }

    static string Describe(ScrubFile file)
    {
        var text = new StringBuilder();
        void section(string title, List<string> lines)
        {
            if (lines.Count == 0) return;
            text.AppendLine(title);
            foreach (string line in lines) text.AppendLine("\u2022 " + line);
            text.AppendLine();
        }
        section("CHECK THESE YOURSELF", file.Warnings);
        section("WILL BE REMOVED", file.Found);
        if (file.Found.Count == 0) text.AppendLine(file is SnipFile ? "Nothing hidden. A new snip is only pixels." : "No hidden details were found.");
        if (file.PageCount > 0 && !(file is SnipFile)) text.Append(file.Found.Count == 0 ? Environment.NewLine : "").AppendLine("Already marked in black? Tick \"Show faint marks\" to be sure nothing shows through.");
        return text.ToString();
    }

    void EditPage(Action<Picture> edit)
    {
        var row = (Row)list.SelectedItem;
        row.File.Edit(page, edit);
        row.File.State = "";
        RefreshRow(row);
        if (row.Shared) Say("WARN: Erased here, but what you copied or saved earlier still shows it. Copy or save again.", Theme.Warn);
        else Say(row.File is SnipFile ? "Erased. Those pixels are gone." : "Erased from the clean copy. The original file still has it, so share only the clean copy.", Theme.Ink);
        row.Shared = false;
    }

    void ChooseTool(Tool tool)
    {
        canvas.Tool = tool;
        canvas.CancelDrag();
        boxButton.Selected = tool == Tool.Box;
        brushButton.Selected = tool == Tool.Brush;
        cropButton.Selected = tool == Tool.Crop;
    }

    // Gray out everything that doesn't apply right now
    void ShowState()
    {
        bool idle = work == null;
        var file = Current;
        int pages = file == null ? 0 : file.PageCount;
        openButton.Enabled = newButton.Enabled = list.Enabled = idle;
        removeButton.Enabled = saveButton.Enabled = idle && file != null;
        saveAllButton.Enabled = idle && list.Items.Count > 1;
        canvas.Enabled = boxButton.Enabled = brushButton.Enabled = cropButton.Enabled = faintBox.Enabled = copyButton.Enabled = idle && canvas.Picture != null;
        backButton.Enabled = idle && page > 0;
        nextButton.Enabled = idle && page < pages - 1;
        pageLabel.Text = pages > 1 ? "Page " + (page + 1) + " of " + pages : "";
        backButton.Visible = nextButton.Visible = pages > 1;
        cancelButton.Visible = !idle;
    }

    // ---------- Copying and saving ----------
    void CopyPicture()
    {
        if (canvas.Picture == null || work != null) return;
        try
        {
            using (var copy = canvas.Picture.MakeCopy())
            using (var png = new MemoryStream(canvas.Picture.ToPng()))
            {
                // Offer both formats, because some programs only paste one of them
                var data = new DataObject();
                data.SetData("PNG", false, png);
                data.SetData(DataFormats.Bitmap, true, copy);
                Clipboard.SetDataObject(data, true, 5, 100);
            }
            ((Row)list.SelectedItem).Shared = true;
            Say("Copied. Press Ctrl+V where you want it.", Theme.Pass);
        }
        catch (ExternalException) { Say("FAIL: Another program is using the clipboard. Click Copy picture again.", Theme.Fail); }
    }

    async Task SaveOne()
    {
        var row = list.SelectedItem as Row;
        if (row == null || work != null) return;
        string extension = row.File.CleanExtension;
        string folder = row.File.SourcePath == null ? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) : Path.GetDirectoryName(row.File.SourcePath);
        using (var dialog = new SaveFileDialog { Filter = extension.TrimStart('.').ToUpperInvariant() + " file|*" + extension, DefaultExt = extension, FileName = row.File.SourcePath == null ? row.File.Name : row.File.SuggestedName, InitialDirectory = folder })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (IsOriginal(dialog.FileName)) { Say("FAIL: That is the original of a file in the list. Pick a different name.", Theme.Fail); return; }
            await Save(new Dictionary<Row, string> { { row, dialog.FileName } });
        }
    }

    bool IsOriginal(string path) => list.Items.Cast<Row>().Any(row => string.Equals(row.File.SourcePath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));

    async Task SaveAll()
    {
        if (work != null) return;
        using (var dialog = new FolderBrowserDialog { Description = "Pick a folder for the clean copies" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            // Never overwrite anything: add a number when the name is taken
            var targets = new Dictionary<Row, string>();
            foreach (Row row in list.Items)
            {
                string name = Path.GetFileNameWithoutExtension(row.File.SuggestedName), path = Path.Combine(dialog.SelectedPath, name + row.File.CleanExtension);
                for (int i = 2; File.Exists(path) || targets.Values.Contains(path, StringComparer.OrdinalIgnoreCase); i++) path = Path.Combine(dialog.SelectedPath, name + " (" + i + ")" + row.File.CleanExtension);
                targets[row] = path;
            }
            await Save(targets);
        }
    }

    async Task Save(Dictionary<Row, string> targets)
    {
        string failure = null;
        int saved = 0, toCheck = 0;
        var progress = new Progress<string>(text => { if (work != null) Say(text, Theme.Muted); });
        bool finished = await Run(async cancel =>
        {
            foreach (var target in targets)
            {
                var file = target.Key.File;
                try
                {
                    await Task.Run(() => file.Save(target.Value, ((IProgress<string>)progress).Report, cancel));
                    file.State = file.Warnings.Count > 0 ? "WARN" : "PASS";
                    target.Key.Shared = true;
                    saved++;
                    if (file.Warnings.Count > 0) toCheck++;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception problem)
                {
                    file.State = "FAIL";
                    if (failure == null) failure = file.Name + ": " + Explain(problem);
                }
                if (file != shown) file.Release();
                RefreshRow(target.Key);
            }
        });
        string where = targets.Count == 1 ? targets.Values.First() : Path.GetDirectoryName(targets.Values.First());
        if (!finished) Say("Cancelled. " + saved + " of " + targets.Count + " saved. Nothing half-finished was kept.", Theme.Warn);
        else if (failure != null) Say("FAIL: " + saved + " of " + targets.Count + " saved. " + failure, Theme.Fail);
        else if (toCheck > 0) Say("WARN: Saved and checked, but read \"Check these yourself\" on the left before sharing. " + where, Theme.Warn);
        else Say("PASS: Saved and checked. Share the clean copy, not the original. " + where, Theme.Pass);
    }

    // Run something slow with the buttons locked and Cancel showing. Returns false if it was cancelled.
    async Task<bool> Run(Func<CancellationToken, Task> action)
    {
        work = new CancellationTokenSource();
        ShowState();
        try { await action(work.Token); return true; }
        catch (OperationCanceledException) { return false; }
        finally
        {
            work.Dispose();
            work = null;
            ShowState();
        }
    }

    static string Explain(Exception problem)
    {
        if (problem is InvalidDataException) return problem.Message;
        if (problem is OutOfMemoryException) return "It is too large for the memory available.";
        if (problem is IOException || problem is UnauthorizedAccessException) return "Windows could not read or write it. Close it in other programs or pick another folder. (" + problem.Message + ")";
        return "It could not be read. (" + problem.Message + ")";
    }

    // The list only redraws a line when the item is set again, which also fires a selection change to ignore
    void RefreshRow(Row row)
    {
        int index = list.Items.IndexOf(row), selected = list.SelectedIndex;
        if (index < 0) return;
        refreshing = true;
        list.Items[index] = row;
        list.SelectedIndex = selected;
        refreshing = false;
    }

    void Say(string text, Color color)
    {
        status.ForeColor = color;
        status.Text = text;
    }

    // ---------- Building the window ----------
    static TableLayoutPanel MakeTable(int columns)
    {
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns, Margin = Theme.Pad(0) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    static void AddRow(TableLayoutPanel table, Control control, SizeType size = SizeType.AutoSize, float amount = 0)
    {
        table.RowStyles.Add(new RowStyle(size, amount));
        table.Controls.Add(control, 0, table.RowStyles.Count - 1);
    }

    static FlowLayoutPanel MakeRow(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Theme.Pad(0), WrapContents = false };
        row.Controls.AddRange(controls);
        return row;
    }

    static Label MakeHeading(string text) => new Label { Text = text, AutoSize = true, Font = Theme.MakeFont(Theme.FontSize, FontStyle.Bold), Margin = Theme.Pad(0, 6, 0, 3) };

    // Keyboard shortcuts
    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        if (keys == (Keys.Control | Keys.O)) openButton.PerformClick();
        else if (keys == (Keys.Control | Keys.N)) newButton.PerformClick();
        else if (keys == (Keys.Control | Keys.C) && !details.Focused) CopyPicture();
        else if (keys == (Keys.Control | Keys.S)) saveButton.PerformClick();
        else if (keys == Keys.Escape) canvas.CancelDrag();
        else return base.ProcessCmdKey(ref message, keys);
        return true;
    }

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}
