using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Table that breaks long names to fit their column on screen, and copies them unbroken
class ResultGrid : DataGridView
{
    // Words this short, such as WARN, are never broken
    const int ShortWord = 8;

    bool copying;

    public override DataObject GetClipboardContent()
    {
        copying = true;
        try { return base.GetClipboardContent(); }
        finally { copying = false; }
    }

    protected override void OnCellFormatting(DataGridViewCellFormattingEventArgs e)
    {
        base.OnCellFormatting(e);
        if (e.RowIndex < 0 || !(e.Value is string text)) return;

        // Excel runs a pasted cell that starts with one of these, even inside quote marks, as a formula, and the sender may have written it
        if (copying) e.Value = Regex.Replace(text, @"(^|[\t\r\n])(?=[\s""]*[=+\-@])", "$1'");
        else e.Value = BreakLongWords(text, e.CellStyle.Font, Columns[e.ColumnIndex].Width - e.CellStyle.Padding.Horizontal - Theme.Scale(4));
        e.FormattingApplied = true;
    }

    // Windows only wraps at spaces, so server names and codes need line breaks of their own
    static string BreakLongWords(string text, Font font, int width)
    {
        if (width < Theme.Scale(20) || Measure(text, font) <= width) return text;
        var result = new StringBuilder();
        foreach (var line in text.Split(new[] { "\r\n" }, StringSplitOptions.None))
        {
            if (result.Length > 0) result.Append("\r\n");
            BreakLine(line, font, width, result);
        }
        return result.ToString();
    }

    static void BreakLine(string line, Font font, int width, StringBuilder result)
    {
        bool first = true;
        foreach (var word in line.Split(' '))
        {
            if (!first) result.Append(' ');
            first = false;
            var rest = word;
            while (rest.Length > ShortWord && Measure(rest, font) > width)
            {
                // Find how much fits, then prefer to break just after a dot, dash or other mark
                int low = 1, high = Math.Min(rest.Length - 1, width);
                while (low < high)
                {
                    int middle = (low + high + 1) / 2;
                    if (Measure(rest.Substring(0, middle), font) <= width) low = middle; else high = middle - 1;
                }
                int mark = rest.LastIndexOfAny(new[] { '.', '-', '@', ':', '/', '=', ';', ',' }, low - 1);
                int cut = mark + 1 > low / 3 ? mark + 1 : low;
                result.Append(rest, 0, cut).Append("\r\n");
                rest = rest.Substring(cut);
            }
            result.Append(rest);
        }
    }

    static int Measure(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
}

class MainForm : Form
{
    // ===================== VARIABLES =====================
    const string ReportName = "Email Header Report.txt";
    const string LookupText = "Look up IPs";
    const int MaxShown = 5000;
    const string WhereToFind =
        "Where to find the headers\r\n"
        + "Gmail: open the email, ⋮, Show original, Copy to clipboard\r\n"
        + "Outlook: open the email, ..., View, View message details\r\n"
        + "Classic Outlook: open the email, File, Properties\r\n"
        + "Yahoo: open the email, More, View raw message\r\n\r\n"
        + "They look like this:\r\n"
        + "    Received: from mail.example.com by ...\r\n"
        + "    From: Sam <sam@example.com>";
    // =====================================================

    readonly TextBox inputBox;
    readonly Label fileLabel = MakeLabel("or drop an .eml or .txt file on this window");
    readonly Label verdictLabel = new Label { AutoSize = true, Font = Theme.MakeFont(13f, FontStyle.Bold), Margin = Theme.Pad(0, 2, 0, 2) };
    readonly Label detailLabel = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, Margin = Theme.Pad(0, 0, 0, 6), UseMnemonic = false };
    readonly Button openButton = new RoundButton("Open email file...", false);
    readonly Button clearButton = new RoundButton("Clear everything", false);
    readonly RoundButton findingsButton = new RoundButton("What we found", false);
    readonly RoundButton routeButton = new RoundButton("Delivery path", false);
    readonly RoundButton addressButton = new RoundButton("IP details", false);
    readonly Button lookupButton = new RoundButton(LookupText, true) { Margin = Theme.Pad(16, 2, 8, 4) };
    readonly Label lookupLabel = MakeLabel("");
    readonly RoundButton headersButton = new RoundButton("All headers", false);
    readonly CheckBox findingsBox = MakeCheckBox("What we found", true);
    readonly CheckBox routeBox = MakeCheckBox("Delivery path", true);
    readonly CheckBox addressBox = MakeCheckBox("IP details", true);
    readonly CheckBox headersBox = MakeCheckBox("All headers", false);
    readonly CheckBox redactBox = MakeCheckBox("Hide private details", true);
    readonly Button copyButton = new RoundButton("Copy report", true);
    readonly Button saveButton = new RoundButton("Save report...", true);
    readonly Label reportLabel = MakeLabel("");
    readonly System.Windows.Forms.Timer typingTimer = new System.Windows.Forms.Timer { Interval = 400 };
    readonly DataGridView grid = new ResultGrid
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
        RowHeadersVisible = false, BackgroundColor = Theme.Surface, SelectionMode = DataGridViewSelectionMode.FullRowSelect, Margin = Theme.Pad(0),
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
        ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText,
        BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, GridColor = Theme.Line,
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None, EnableHeadersVisualStyles = false,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ColumnHeadersHeight = Theme.Scale(34)
    };

    // One font for every PASS, WARN and FAIL, because making one per row wastes memory during lookups
    readonly Font levelFont = Theme.MakeFont(9f, FontStyle.Bold);

    SenderCheck check;
    string openedFile;
    RoundButton view;

    // Lookup results, kept until everything is cleared or the app closes
    readonly Dictionary<string, IpInfo> known = new Dictionary<string, IpInfo>();
    CancellationTokenSource lookup;

    public MainForm()
    {
        Text = "Email Header Analyzer " + GetType().Assembly.GetName().Version.ToString(3);
        using (var icon = GetType().Assembly.GetManifestResourceStream("window.ico")) Icon = new Icon(icon);
        Font = Theme.MakeFont(Theme.FontSize);
        ForeColor = Theme.Ink;
        BackColor = Theme.Surface;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(Theme.Scale(1020), Theme.Scale(820));
        MinimumSize = new Size(Theme.Scale(860), Theme.Scale(640));
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        var inputField = new Field(9);
        inputBox = inputField.Box;
        inputBox.MaxLength = 0;
        inputBox.AccessibleName = "Email headers";

        // Keep room for five lines so the buttons below don't move when a result appears
        detailLabel.Height = TextRenderer.MeasureText("A\r\nA\r\nA\r\nA\r\nA", Font).Height + Theme.Scale(4);

        // Stack the steps from top to bottom, with the results filling the space in the middle
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = Theme.Pad(14, 8, 14, 14) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void addRow(Control control, SizeType size = SizeType.AutoSize)
        {
            layout.RowStyles.Add(new RowStyle(size, 100));
            layout.Controls.Add(control, 0, layout.RowStyles.Count - 1);
        }
        addRow(MakeHeading("1. Paste the email headers"));
        addRow(MakeExampleRow(inputField));
        addRow(MakeRow(openButton, clearButton, fileLabel));
        addRow(MakeHeading("2. Read the result"));
        addRow(verdictLabel);
        addRow(detailLabel);
        addRow(MakeRow(findingsButton, routeButton, addressButton, headersButton, lookupButton, lookupLabel));
        addRow(grid, SizeType.Percent);
        addRow(MakeHeading("3. Keep a report (optional)"));
        addRow(MakeRow(findingsBox, routeBox, addressBox, headersBox, redactBox, copyButton, saveButton, reportLabel));
        Controls.Add(layout);

        StyleGrid();
        inputBox.TextChanged += (s, e) => { typingTimer.Stop(); typingTimer.Start(); };
        typingTimer.Tick += (s, e) => { typingTimer.Stop(); Run(Analyze); };
        openButton.Click += (s, e) => Browse();
        lookupButton.Click += async (s, e) => { if (lookup != null) lookup.Cancel(); else await LookUp(new IpLookup()); };
        FormClosing += (s, e) => lookup?.Cancel();
        clearButton.Click += (s, e) => ClearEverything();
        foreach (var button in new[] { findingsButton, routeButton, addressButton, headersButton }) button.Click += (s, e) => { view = button; ShowView(); };
        foreach (var box in new[] { findingsBox, routeBox, addressBox, headersBox }) box.CheckedChanged += (s, e) => UpdateButtons();
        copyButton.Click += (s, e) => Run(CopyReport);
        saveButton.Click += (s, e) => Run(SaveReport);
        DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) Run(() => LoadFile(files[0])); };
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
        var header = grid.ColumnHeadersDefaultCellStyle;
        header.BackColor = header.SelectionBackColor = Theme.Page;
        header.ForeColor = Theme.Muted;
        header.Font = Theme.MakeFont(9f, FontStyle.Bold);
        header.Padding = Theme.Pad(4, 0, 0, 0);
        var cell = grid.DefaultCellStyle;
        cell.BackColor = Theme.Surface;
        cell.ForeColor = cell.SelectionForeColor = Theme.Ink;
        cell.SelectionBackColor = Theme.Soft;
        cell.Padding = Theme.Pad(4, 5, 4, 5);
        cell.Alignment = DataGridViewContentAlignment.TopLeft;
        cell.WrapMode = DataGridViewTriState.True;
    }

    static Label MakeHeading(string text) => new Label { Text = text, AutoSize = true, Font = Theme.MakeFont(Theme.FontSize, FontStyle.Bold), Margin = Theme.Pad(0, 8, 0, 4) };

    static Label MakeLabel(string text) => new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = Theme.Pad(0, 0, 6, 0), UseMnemonic = false };

    static CheckBox MakeCheckBox(string text, bool ticked) => new CheckBox { Text = text, Checked = ticked, AutoSize = true, Anchor = AnchorStyles.Left, Cursor = Cursors.Hand, Margin = Theme.Pad(2, 0, 14, 0) };

    static FlowLayoutPanel MakeRow(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0) };
        row.Controls.AddRange(controls);
        return row;
    }

    // Keep the instructions next to the box so they stay visible after pasting
    static TableLayoutPanel MakeExampleRow(Field field)
    {
        var example = MakeLabel(WhereToFind);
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
        try { action(); }
        catch (InvalidDataException error) { ShowProblem(error.Message); }
        catch (ExternalException) { reportLabel.Text = "Another app is using the clipboard. Try again."; }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { ShowProblem(error.Message + " Close the file if it is open elsewhere, check access to the folder, and try again."); }
    }

    void ShowProblem(string message)
    {
        verdictLabel.ForeColor = Theme.Fail;
        verdictLabel.Text = "That didn't work";
        detailLabel.Text = message;
    }

    void ClearEverything()
    {
        inputBox.Clear();
        inputBox.ClearUndo();
        openedFile = null;
        view = findingsButton;
        findingsBox.Checked = routeBox.Checked = addressBox.Checked = redactBox.Checked = true;
        known.Clear();
        headersBox.Checked = false;
        Analyze();
        inputBox.Select();
    }

    void Browse()
    {
        using (var dialog = new OpenFileDialog { Title = "Open an email", Filter = "Emails (*.eml;*.txt)|*.eml;*.txt|All files (*.*)|*.*" })
            if (dialog.ShowDialog(this) == DialogResult.OK) Run(() => LoadFile(dialog.FileName));
    }

    // Show only the headers, not the message itself
    void LoadFile(string path)
    {
        ClearEverything();
        var headers = EmailHeaders.Parse(EmailHeaders.ReadFile(path));
        if (headers.All.Count == 0) throw new InvalidDataException("No email headers were found in " + Path.GetFileName(path) + ". Choose an .eml file, or a text file that starts with the headers.");
        inputBox.Text = string.Join("\r\n", headers.All.Select(h => h.Name + ": " + h.Raw));
        openedFile = Path.GetFullPath(path);
        Analyze();
    }

    void Analyze()
    {
        typingTimer.Stop();
        lookup?.Cancel();

        // Forget the last email first, so its result can never be shown beside a new one
        check = null;
        try { check = SenderCheck.Run(inputBox.Text); }
        catch (Exception error)
        {
            ShowView();
            UpdateButtons();
            lookupLabel.Text = reportLabel.Text = "";
            throw new InvalidDataException("These headers have something this app can't read (" + error.GetType().Name + "), so the email was not checked. Don't trust it until you have checked it another way.");
        }
        check?.AddLookups(known);
        reportLabel.Text = "";
        ShowVerdict();
        ShowView();
        UpdateButtons();
        var wanted = check == null ? 0 : check.FindLookups().Count;
        lookupLabel.Text = check == null ? "" : wanted == 0 ? "No public IP addresses to look up" : "Sends IPs to RIPEstat. The sender may notice.";
    }

    void ShowVerdict()
    {
        if (check != null)
        {
            verdictLabel.ForeColor = LevelColor(check.Verdict);
            verdictLabel.Text = check.Headline;
            detailLabel.Text = check.NextStep + "\r\nWhy: " + Shorten(check.Why) + "\r\nLikely true source: " + Shorten(check.DescribeSource(known)) + "\r\nFrom: " + Shorten(check.FromText == "" ? "not found" : check.FromText) + "\r\nSubject: " + Shorten(check.Subject == "" ? "none" : check.Subject);
        }
        else
        {
            bool empty = inputBox.Text.Trim() == "";
            verdictLabel.ForeColor = empty ? Theme.Muted : Theme.Fail;
            verdictLabel.Text = empty ? "Nothing to check yet" : "Those don't look like email headers";
            detailLabel.Text = empty ? "Nothing you paste is kept. The app works offline until you click Look up IPs, which sends only the IP addresses." : "Follow the steps beside the box to copy the headers. Copying the message itself won't work.";
        }
    }

    // Ask about every public address, and fill in the tables as answers arrive
    async Task LookUp(IpLookup service)
    {
        var current = check;
        var origin = check.Hops.FirstOrDefault(h => h.IsOrigin)?.FromIp;
        var wanted = check.FindLookups();
        if (wanted.Count == 0) return;
        var stop = lookup = new CancellationTokenSource();
        lookupButton.Text = "Stop";
        view = addressButton;
        int finished = 0;
        void show()
        {
            if (stop.IsCancellationRequested || IsDisposed) return;
            current.AddLookups(known);
            lookupLabel.Text = "Looked up " + finished + " of " + wanted.Count + "...";
            ShowVerdict();
            ShowView();
        }
        UpdateButtons();
        show();
        try
        {
            await Task.WhenAll(wanted.Select(async ip =>
            {
                // Add to what an earlier click found, so a retry that fails can't lose it
                if (!known.TryGetValue(ip, out var info)) info = known[ip] = new IpInfo { Ip = ip };
                await service.Look(info, ip == origin, show, stop.Token);
                finished++;
                show();
            }));
            bool gaps = wanted.Any(ip => known[ip].Failed.Count > 0);
            lookupLabel.Text = !gaps ? "Done" : wanted.All(ip => known[ip].Failed.Count >= 5) ? "Couldn't reach RIPEstat. Check your internet connection and try again." : "Done, but some answers are missing. Click again to retry.";
        }
        catch (OperationCanceledException) { if (!IsDisposed && check == current) lookupLabel.Text = "Stopped"; if (!IsDisposed && check == current) ShowView(); }
        finally
        {
            lookup = null;
            stop.Dispose();
            if (!IsDisposed) { lookupButton.Text = LookupText; UpdateButtons(); }

            // Draw once more, so nothing keeps saying it is still being looked up.
            // Another email may be on screen by now, and it can share addresses with the first one.
            if (!IsDisposed && check != null)
            {
                check.AddLookups(known);
                ShowVerdict();
                ShowView();
            }
        }
    }

    static string Shorten(string text) => text.Length > 120 ? text.Substring(0, 120) + "..." : text;

    static Color LevelColor(Level level) => level == Level.Fail ? Theme.Fail : level == Level.Warn ? Theme.Warn : level == Level.Pass ? Theme.Pass : Theme.Muted;

    void UpdateButtons()
    {
        foreach (var button in new[] { findingsButton, routeButton, addressButton, headersButton }) button.Enabled = check != null;
        lookupButton.Enabled = lookup != null || (check != null && check.FindLookups().Count > 0);
        copyButton.Enabled = saveButton.Enabled = check != null && (findingsBox.Checked || routeBox.Checked || addressBox.Checked || headersBox.Checked);
    }

    void ShowView()
    {
        foreach (var button in new[] { findingsButton, routeButton, addressButton, headersButton }) button.Selected = check != null && button == view;

        // Keep the place in the table while lookup answers fill it in
        int top = lookup == null ? 0 : grid.FirstDisplayedScrollingRowIndex;
        grid.SuspendLayout();
        FillView();
        grid.ResumeLayout();
        grid.ClearSelection();
        if (top > 0 && top < grid.Rows.Count) grid.FirstDisplayedScrollingRowIndex = top;
    }

    void FillView()
    {
        grid.Rows.Clear();
        grid.Columns.Clear();
        if (check == null) return;
        if (view == findingsButton)
        {
            SetColumns("", 60, "Check", 95, "Result", 150, "What it means", 420);
            foreach (var f in check.Findings)
            {
                var row = grid.Rows[grid.Rows.Add(f.Level.ToString().ToUpperInvariant(), f.Check, f.Result, f.Meaning)];
                SetColor(row.Cells[0], LevelColor(f.Level));
                row.Cells[0].Style.Font = levelFont;
            }
        }
        else if (view == routeButton)
        {
            SetColumns("Stop", 42, "Local time", 145, "From", 175, "IP address and owner", 195, "To", 165, "Checks", 110, "Details", 175);
            for (int i = 0; i < check.Hops.Count; i++)
            {
                var hop = check.Hops[i];
                known.TryGetValue(hop.FromIp, out var info);
                var row = grid.Rows[grid.Rows.Add(i + 1,
                    Lines(hop.Time == null ? "Not stated" : MailRoute.DescribeTime(hop.Time), hop.Delay == null ? "" : "waited " + MailRoute.DescribeDelay(hop.Delay)),
                    Lines(hop.From == hop.FromIp ? "" : hop.From, hop.Claimed != hop.From && hop.Claimed != "" ? "called itself " + hop.Claimed : ""),
                    Lines(hop.FromIp, hop.Mismatch ? "Doesn't match " + hop.ClaimedIp : "", hop.FromIp == "" ? "" : !hop.FromInternet ? "Private address" : info == null ? "Not looked up" : Lines(info.Location, info.Owner)),
                    hop.By, Lines(MailRoute.DescribeChecks(hop).ToArray()), Lines(hop.Role, MailRoute.DescribeHandover(hop), hop.Id == "" ? "" : "ID " + hop.Id))];
                if (hop.IsOrigin) MarkOrigin(row);
                if (hop.Mismatch) SetColor(row.Cells[3], Theme.Warn);
                var result = check.JudgeStep(hop);
                if (result != Level.Info) SetColor(row.Cells[5], LevelColor(result));
            }
        }
        else if (view == addressButton)
        {
            SetColumns("IP address", 170, "Location", 120, "Owner and network", 330, "Server name and abuse contact", 230, "Blocklists", 150);
            var origin = check.Hops.FirstOrDefault(h => h.IsOrigin)?.FromIp;
            var wanted = check.FindLookups();
            foreach (var ip in check.FindAddresses())
            {
                known.TryGetValue(ip, out var info);
                var row = grid.Rows[!MailRoute.IsPublic(ip) ? grid.Rows.Add(Lines(ip, check.DescribeAddress(ip)), "Private address", "Used inside a network, so it can't be looked up", "", "")
                    : info == null ? grid.Rows.Add(Lines(ip, check.DescribeAddress(ip)), "Not looked up", wanted.Contains(ip) ? "Click " + LookupText + " to fill this in" : "Left out of lookups, because the sender could have made it up or the list is too long", "", "")
                    : grid.Rows.Add(Lines(ip, check.DescribeAddress(ip)), info.Location != "" ? info.Location : lookup != null && !info.Failed.Contains("location") ? "Looking up..." : "Unknown",
                        Lines(MailRoute.DescribeOwner(info).Concat(new[] { info.Failed.Count == 0 ? "" : "Could not get: " + string.Join(", ", info.Failed) }).ToArray()),
                        Lines(info.NameOrNone == "" ? "" : "Name: " + info.NameOrNone, info.Abuse == "" ? "" : "Report abuse to: " + info.Abuse),
                        info.ListsAsked ? MailRoute.DescribeBlocklists(info) : "Checked only for the likely true source")];
                if (ip == origin) MarkOrigin(row);
                if (info?.ListedOn.Count > 0) SetColor(row.Cells[4], Theme.Warn);
            }
        }
        else
        {
            SetColumns("Header", 170, "Value", 600);
            foreach (var header in check.Headers.All) grid.Rows.Add(header.Name, header.Value.Length > MaxShown ? header.Value.Substring(0, MaxShown) + "... (long header, the report has all of it)" : header.Value);
        }
    }

    static string Lines(params string[] lines) => string.Join("\r\n", lines.Where(l => !string.IsNullOrEmpty(l)));

    static void SetColor(DataGridViewCell cell, Color color) => cell.Style.ForeColor = cell.Style.SelectionForeColor = color;

    // Shade the server that most likely sent the email in, so it stands out
    static void MarkOrigin(DataGridViewRow row) => row.DefaultCellStyle.BackColor = Theme.Soft;

    void SetColumns(params object[] namesAndWidths)
    {
        for (int i = 0; i < namesAndWidths.Length; i += 2)
        {
            var column = new DataGridViewTextBoxColumn { HeaderText = (string)namesAndWidths[i], FillWeight = (int)namesAndWidths[i + 1], SortMode = DataGridViewColumnSortMode.NotSortable };
            grid.Columns.Add(column);
        }
    }

    string BuildReport() => Report.Build(check, Text, findingsBox.Checked, routeBox.Checked, addressBox.Checked, headersBox.Checked, redactBox.Checked, known);

    string Reminder => redactBox.Checked ? "Read it before you share it." : "It includes email addresses.";

    void CopyReport()
    {
        ShowVerdict();
        Clipboard.SetText(BuildReport());
        reportLabel.Text = "Copied. " + Reminder;
    }

    void SaveReport()
    {
        using (var dialog = new SaveFileDialog { FileName = ReportName, Filter = "Text files (*.txt)|*.txt", DefaultExt = "txt" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            // Bring the result back if an earlier save failed and its message is still showing
            ShowVerdict();
            if (string.Equals(Path.GetFullPath(dialog.FileName), openedFile, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("That would replace the email you opened. Save the report under a different name.");
            File.WriteAllText(dialog.FileName, BuildReport(), new UTF8Encoding(true));
            reportLabel.Text = "Saved. " + Reminder;
        }
    }

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}
