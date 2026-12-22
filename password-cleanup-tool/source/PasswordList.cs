using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// ===================== VARIABLES =====================
static class Settings
{
    public const string DedupedName = "Logins-Deduped.csv";
    public const string ReportName = "Passwords-To-Change.xlsx";
    public static readonly int[] ReportWidths = { 8, 34, 40, 50, 30 };
    public const string CompromisedLabel = "Compromised";
    public const string CompromisedColor = "FFC00000";
    public static readonly string[] MatchColumns = { "url", "password", "note" };
    public static readonly string[] RequiredColumns = { "url", "username", "password" };
    public const string OtherUsernamesColumn = "Other usernames";
    public const string OtherUsernamesSeparator = "; ";
    public const bool IgnoreUrlPath = true;
    public const int ReuseThreshold = 2;
    public static readonly string PasswordMask = new string('\u2022', 8);
}
// =====================================================

class LoginRow
{
    public List<string> Sources = new List<string>();
    public List<string> Usernames = new List<string>();
    public Dictionary<string, string> Data;
    public string Get(string column) => Data.TryGetValue(column, out var value) ? value : "";
    public string Note => Get("note") != "" ? Get("note") : Get("extra");
    public bool FromLastPass => Data.ContainsKey("grouping");
    public bool IsSecureNote => Get("url").Trim() == LastPassSettings.NoteUrl || (FromLastPass && Get("url").Trim() == "" && Get("username").Trim() == "" && Get("password") == "");
}

class ChangeItem
{
    public int Group;
    public string Reason, Site, Usernames, Password, Sources;
    public bool Compromised;
}

class AuditResult
{
    public List<ChangeItem> Items = new List<ChangeItem>();
    public int CompromisedPasswords, ReusedPasswords, EntriesEntered, EntriesMatched;
}

class PasswordList
{
    public readonly List<LoginRow> Rows = new List<LoginRow>();
    readonly List<string> columns = new List<string>();
    readonly List<string> titles = new List<string>();
    static readonly string OtherUsernamesKey = Settings.OtherUsernamesColumn.ToLowerInvariant();

    // Read every selected export, or stop on the first one that is not valid
    public static PasswordList Load(IEnumerable<string> paths)
    {
        var list = new PasswordList();
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            var records = ParseCsv(ReadText(path), name);
            if (records.Count == 0) throw new InvalidDataException(name + " is empty. Choose another file.");

            var fileTitles = records[0].Select(h => h.Trim()).ToList();
            var header = fileTitles.Select(h => h.ToLowerInvariant()).ToList();
            var missing = Settings.RequiredColumns.Where(c => !header.Contains(c)).ToList();
            if (missing.Count > 0)
                throw new InvalidDataException(name + " is missing column(s): " + string.Join(", ", missing) + ". Use the original browser export with its header row.");

            for (int i = 0; i < header.Count; i++)
                if (header[i] != OtherUsernamesKey && !list.columns.Contains(header[i])) { list.columns.Add(header[i]); list.titles.Add(fileTitles[i]); }

            for (int r = 1; r < records.Count; r++)
            {
                if (records[r].Count > header.Count)
                    throw new InvalidDataException(name + " has too many columns in record " + (r + 1) + ". Fix that row or export the file again.");
                var data = new Dictionary<string, string>();
                for (int i = 0; i < header.Count; i++) data[header[i]] = i < records[r].Count ? records[r][i] : "";
                var row = new LoginRow { Data = data };
                row.Sources.Add(name);
                if (data["username"].Trim() != "") row.Usernames.Add(data["username"].Trim());
                row.Usernames.AddRange(row.Get(OtherUsernamesKey).Split(new[] { Settings.OtherUsernamesSeparator }, StringSplitOptions.RemoveEmptyEntries));
                list.Rows.Add(row);
            }
        }
        if (list.Rows.Count == 0) throw new InvalidDataException("No passwords found in the selected files. Choose another export.");
        return list;
    }

    // Read as UTF-8, falling back to the Windows code page Excel can save in
    static string ReadText(string path)
    {
        byte[] bytes;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var memory = new MemoryStream()) { stream.CopyTo(memory); bytes = memory.ToArray(); }
        try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { return Encoding.GetEncoding(1252).GetString(bytes); }
    }

    // Split CSV text into records, honoring quoted commas, quotes and line breaks
    static List<List<string>> ParseCsv(string text, string name)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool nextIs(char wanted) => i + 1 < text.Length && text[i + 1] == wanted;
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (nextIs('"')) { field.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && field.Length == 0) quoted = true;
            else if (c == ',') { record.Add(field.ToString()); field.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && nextIs('\n')) i++;
                record.Add(field.ToString()); field.Clear();
                records.Add(record); record = new List<string>();
            }
            else field.Append(c);
        }
        if (quoted) throw new InvalidDataException(name + " has an unclosed quote, so it may be cut off. Export it again.");
        if (field.Length > 0 || record.Count > 0) { record.Add(field.ToString()); records.Add(record); }
        return records.Where(r => r.Count > 1 || r[0] != "").ToList();
    }

    // Reduce a URL to its site name so /login and /signup on one site match
    public static string GetSite(string url)
    {
        url = url.Trim();
        var match = Regex.Match(url, @"^[a-z][a-z0-9+.-]*://(?:[^/?#]*@)?([^/?#]+)", RegexOptions.IgnoreCase);
        if (!Settings.IgnoreUrlPath || !match.Success) return url;
        var standardPort = url.StartsWith("https:", StringComparison.OrdinalIgnoreCase) ? ":443$" : ":80$";
        var site = Regex.Replace(match.Groups[1].Value.ToLowerInvariant(), standardPort, "");
        return Regex.Replace(site, @"^www\.", "");
    }

    // Build a comparison key; passwords and notes stay case-sensitive
    static string RowKey(LoginRow row, params string[] keyColumns)
    {
        var key = new StringBuilder();
        foreach (var column in keyColumns)
        {
            var value = column == "note" ? row.Note : row.Get(column);
            if (column == "url") value = GetSite(value);
            else if (column == "username") value = value.Trim().ToLowerInvariant();
            key.Append(value.Length).Append(':').Append(value);
        }
        return key.ToString();
    }

    // A LastPass export also compares usernames, and items without a site by name, so nothing separate is merged
    static string DuplicateKey(LoginRow row)
    {
        var key = RowKey(row, Settings.MatchColumns);
        if (row.FromLastPass) key += RowKey(row, "username", "totp");
        if (row.IsSecureNote || (row.FromLastPass && row.Get("url").Trim() == "")) key += RowKey(row, "name", "grouping");
        return key;
    }

    // Keep one copy of each login, preferring one that has a username filled in
    public List<LoginRow> RemoveDuplicates()
    {
        return Rows.GroupBy(r => DuplicateKey(r), StringComparer.Ordinal).Select(g => new LoginRow
        {
            Data = (g.FirstOrDefault(r => r.Usernames.Count > 0) ?? g.First()).Data,
            Sources = MergeSources(g),
            Usernames = MergeUsernames(g)
        }).ToList();
    }

    // Remember every file and username behind merged rows, for display only
    static List<string> MergeSources(IEnumerable<LoginRow> rows) => rows.SelectMany(r => r.Sources).Distinct().ToList();
    public static List<string> MergeUsernames(IEnumerable<LoginRow> rows) => rows.SelectMany(r => r.Usernames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // Find sites still saved with more than one password
    public static List<List<LoginRow>> FindConflicts(List<LoginRow> kept)
    {
        return kept.Where(r => r.Get("url").Trim() != "").GroupBy(r => RowKey(r, "url"), StringComparer.Ordinal)
            .Where(g => g.Select(r => r.Get("password")).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(g => g.ToList()).ToList();
    }

    // Save the clean list, then re-read it to confirm every unique login is there
    public bool SaveClean(List<LoginRow> kept, string path)
    {
        // Add a column for usernames from deleted duplicates only when there are any
        bool hasOthers = kept.Any(r => OtherUsernames(r) != "");
        var table = new List<IEnumerable<string>> { hasOthers ? titles.Concat(new[] { Settings.OtherUsernamesColumn }) : titles };
        table.AddRange(kept.Select(r => hasOthers ? columns.Select(r.Get).Concat(new[] { OtherUsernames(r) }) : columns.Select(r.Get)));
        File.WriteAllText(path, ToCsv(table), new UTF8Encoding(false));
        var saved = Load(new[] { path }).Rows.Select(r => DuplicateKey(r));
        return saved.SequenceEqual(kept.Select(r => DuplicateKey(r)), StringComparer.Ordinal);
    }

    // Name the usernames and emails from deleted duplicates of this row
    static string OtherUsernames(LoginRow row)
    {
        return string.Join(Settings.OtherUsernamesSeparator, row.Usernames.Where(u => !u.Equals(row.Get("username").Trim(), StringComparison.OrdinalIgnoreCase)));
    }

    // List every site whose password is reused or compromised
    public AuditResult Audit(string breachedText)
    {
        // Read each compromised line as a whole password and as username:password
        var entries = breachedText.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim() != "").Select(line =>
        {
            var options = new HashSet<string>(StringComparer.Ordinal) { line, line.Trim() };
            var pair = Regex.Match(line.Trim(), "^[^:]+:(.+)$");
            if (pair.Success) { options.Add(pair.Groups[1].Value); options.Add(pair.Groups[1].Value.Trim()); }
            return options;
        }).ToList();
        var breached = new HashSet<string>(entries.SelectMany(o => o), StringComparer.Ordinal);
        var inUse = new HashSet<string>(Rows.Select(r => r.Get("password")), StringComparer.Ordinal);
        var result = new AuditResult { EntriesEntered = entries.Count, EntriesMatched = entries.Count(o => o.Overlaps(inUse)) };

        var found = new List<List<ChangeItem>>();
        foreach (var group in Rows.Where(r => r.Get("password") != "").GroupBy(r => r.Get("password"), StringComparer.Ordinal))
        {
            // Count each site once and show every username saved with this password
            var sites = group.GroupBy(r => RowKey(r, "url"), StringComparer.Ordinal).Select(g => new ChangeItem
            {
                Site = GetSite(g.First().Get("url")),
                Usernames = string.Join(", ", MergeUsernames(g)),
                Password = group.Key,
                Sources = string.Join(", ", MergeSources(g))
            }).ToList();

            bool compromised = breached.Contains(group.Key), reused = sites.Count >= Settings.ReuseThreshold;
            if (!compromised && !reused) continue;
            if (compromised) result.CompromisedPasswords++;
            if (reused) result.ReusedPasswords++;
            var reasons = new List<string>();
            if (compromised) reasons.Add(Settings.CompromisedLabel);
            if (reused) reasons.Add("Reused on " + sites.Count + " sites");
            foreach (var site in sites) { site.Compromised = compromised; site.Reason = string.Join(", ", reasons); }
            found.Add(sites);
        }

        // Put compromised passwords first, then the most reused
        int number = 0;
        foreach (var sites in found.OrderByDescending(s => s[0].Compromised).ThenByDescending(s => s.Count))
        {
            number++;
            foreach (var site in sites) { site.Group = number; result.Items.Add(site); }
        }
        return result;
    }

    public static string ToCsv(IEnumerable<IEnumerable<string>> table)
    {
        return string.Concat(table.Select(r => string.Join(",", r.Select(v => "\"" + v.Replace("\"", "\"\"") + "\"")) + "\r\n"));
    }
}
