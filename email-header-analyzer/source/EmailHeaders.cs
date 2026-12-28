using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

class Header
{
    public string Name;
    public string Raw;

    // Position in the email, counted from the top
    public int Place;

    // Checks read only the start of a header, so a giant fake one can't freeze the app
    public string Start => Raw.Length > 8000 ? Raw.Substring(0, 8000) : Raw;
    public string Value => HeaderText.Decode(Raw);
}

class MailAddress
{
    public string Name, Address;
    public string Domain => HeaderText.GetDomain(Address);
}

// Splits pasted text into headers. Email text is untrusted, so it is only ever read, never run or looked up online.
class EmailHeaders
{
    // Files are only read this far, because headers come first and attachments can be huge
    const int MaxCharacters = 2000000;

    public readonly List<Header> All = new List<Header>();
    public int IgnoredLines;

    public Header First(string name) => All.FirstOrDefault(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    public List<Header> Named(string name) => All.Where(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();

    public static string ReadFile(string path)
    {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            // Outlook .msg files are a different, binary format
            var start = new byte[4];
            int read = stream.Read(start, 0, 4);
            if (read == 4 && start[0] == 0xD0 && start[1] == 0xCF && start[2] == 0x11 && start[3] == 0xE0)
                throw new InvalidDataException("That is an Outlook .msg file, which this app can't read. In classic Outlook, open the email, click File, then Properties, and copy the \"Internet headers\" box into step 1.");
            stream.Position = 0;
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                var buffer = new char[(int)Math.Min(MaxCharacters, stream.Length + 1)];
                var text = new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
                if (text.IndexOf('\0') >= 0) throw new InvalidDataException("That file isn't a text email. Choose an .eml or .txt file.");
                return text;
            }
        }
    }

    public static EmailHeaders Parse(string text)
    {
        var lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('\uFEFF', '\n').Split('\n');

        // When every line is indented, the empty line that ends the headers is too, so undo that before looking for it
        var top = lines.SkipWhile(l => l.Trim() == "").TakeWhile(l => l.Trim() != "").ToList();
        int shared = top.Count == 0 ? 0 : top.Min(l => l.Length - l.TrimStart().Length);
        if (shared > 0) lines = lines.SkipWhile(l => l.Trim() == "").Select(l => l.Length - l.TrimStart().Length < shared ? l.TrimStart() : l.Substring(shared)).ToArray();
        int end = Array.FindIndex(lines, l => l.Length == 0);
        if (end >= 0)
        {
            // Headers end at the first empty line. Text below it is written by the sender, so it must not count as headers.
            // The exception is a paste with an empty line after every header.
            // There the next text is a new header, or more of a long first one, which copying can also strip of its leading space.
            var next = lines.Skip(end).FirstOrDefault(l => l.Length > 0) ?? "";
            bool wrapped = end == 1 && next != "" && (char.IsWhiteSpace(next[0]) || (lines.Length > 5 && lines[3] == "" && lines[5] == ""));
            bool doubleSpaced = lines.Take(end).Count(IsHeaderStart) < 3 && (IsHeaderStart(next) || wrapped);
            lines = doubleSpaced ? lines.Where(l => l.Length > 0).ToArray() : lines.Take(end).ToArray();
        }

        // A paste where every line is indented would look like one long header, so remove the shared part
        var filled = lines.Where(l => l.Trim() != "").ToList();
        int indent = filled.Count == 0 ? 0 : filled.Min(l => l.Length - l.TrimStart().Length);
        if (indent > 0) lines = lines.Select(l => l.Length < indent ? "" : l.Substring(indent)).ToArray();

        bool lostIndents = !lines.Any(l => l.Length > 0 && char.IsWhiteSpace(l[0]));

        var result = new EmailHeaders();
        StringBuilder value = null;
        foreach (var line in lines)
        {
            if (IsHeaderStart(line) && !result.IsFilterField(line) && !(lostIndents && result.IsSignedName(line, value)))
            {
                result.Finish(value);
                int colon = line.IndexOf(':');
                result.All.Add(new Header { Name = line.Substring(0, colon), Place = result.All.Count });
                value = new StringBuilder(line.Substring(colon + 1).Trim());
            }
            // Long headers wrap onto more lines, and copying can lose the spaces that mark them
            else if (value != null) value.Append(' ').Append(line.Trim());
            else result.IgnoredLines++;
        }
        result.Finish(value);
        return result;
    }

    void Finish(StringBuilder value)
    {
        if (value != null) All[All.Count - 1].Raw = value.ToString().Trim();
    }

    // Microsoft's spam report wraps into lines such as CIP:192.0.2.1;CTRY:US that look like headers when copying loses their spaces
    bool IsFilterField(string line) => All.Count > 0 && All[All.Count - 1].Name.StartsWith("X-Forefront-Antispam-Report", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(line, @"^[A-Z]{2,5}:[^;]*;");

    // A signature lists the headers it covers, such as h=Date:Subject:To: and then From:Sender; on the next line
    bool IsSignedName(string line, StringBuilder value) => All.Count > 0 && Regex.IsMatch(All[All.Count - 1].Name, "^(DKIM-Signature|ARC-Message-Signature|X-Google-DKIM-Signature)$", RegexOptions.IgnoreCase)
        && value.Length < 8000 && Regex.IsMatch(value.ToString(), @"(^|;)\s*h\s*=[^;]*$") && Regex.IsMatch(line, @"^[\w-]+(:[\w-]+)*:?\s*(;|$)");

    static bool IsHeaderStart(string line) => Regex.IsMatch(line, @"^[A-Za-z][A-Za-z0-9_\-.]*:(?!//)");
}

static class HeaderText
{
    // Turn =?utf-8?B?...?= text back into readable letters and drop invisible characters
    public static string Decode(string raw)
    {
        if (raw == null) return "";
        raw = Regex.Replace(raw, @"(=\?[^?\s]+\?[BbQq]\?[^?\s]*\?=)\s+(?==\?[^?\s]+\?[BbQq]\?)", "$1");
        return Clean(Regex.Replace(raw, @"=\?([^?\s]+)\?([BbQq])\?([^?\s]*)\?=", DecodeWord));
    }

    static string DecodeWord(Match word)
    {
        try
        {
            var encoding = Encoding.GetEncoding(word.Groups[1].Value.Split('*')[0]);
            var data = word.Groups[3].Value;
            if (word.Groups[2].Value.ToUpperInvariant() == "B") return encoding.GetString(Convert.FromBase64String(data.TrimEnd('=').PadRight((data.TrimEnd('=').Length + 3) / 4 * 4, '=')));
            var bytes = new List<byte>();
            for (int i = 0; i < data.Length; i++)
            {
                if (data[i] == '=' && i + 2 < data.Length && byte.TryParse(data.Substring(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code)) { bytes.Add(code); i += 2; }
                else if (data[i] == '_') bytes.Add((byte)' ');
                else bytes.AddRange(encoding.GetBytes(data[i].ToString()));
            }
            return encoding.GetString(bytes.ToArray());
        }
        catch (Exception error) when (error is ArgumentException || error is FormatException) { return word.Value; }
    }

    // Turn lookalike symbols such as wide letters into plain ones. Characters that aren't valid text would make that fail.
    public static string Simplify(string text)
    {
        try { return Regex.Replace(text, "[\\p{Cs}\uFDD0-\uFDEF\uFFFE\uFFFF]", "").Normalize(NormalizationForm.FormKC); }
        catch (ArgumentException) { return text; }
    }

    // Characters that flip the direction of text can disguise a name or address
    public static bool HasDirectionTricks(string text) => Regex.IsMatch(text, "[\u202A-\u202E\u2066-\u2069]");

    public static string Clean(string text) => Regex.Replace(Regex.Replace(text, "[\u00AD\u2060-\u2064\u202A-\u202E\u2066-\u2069\u200B\u200E\u200F\uFEFF]", ""), @"[\x00-\x1F\x7F-\x9F]+", " ").Trim();

    // Read "Name <user@example.com>, other@example.com", minding quotes and (comments)
    public static List<MailAddress> ReadAddresses(string raw)
    {
        var found = new List<MailAddress>();
        StringBuilder name = new StringBuilder(), address = null;
        string finished = null;
        bool quoted = false;
        int depth = 0;
        void add()
        {
            var words = name.ToString().Trim();
            var mail = finished ?? address?.ToString() ?? (words.Contains("@") ? words : null);
            if (mail != null) found.Add(new MailAddress { Name = mail == words ? "" : Decode(words), Address = Clean(mail).Replace(" ", "") });
            name.Clear();
            address = null;
            finished = null;
        }
        raw = raw ?? "";
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            var target = address ?? name;
            if (c == '\\' && (quoted || depth > 0) && i + 1 < raw.Length) { if (depth == 0) target.Append(raw[i + 1]); i++; }
            else if (depth > 0) depth += c == '(' ? 1 : c == ')' ? -1 : 0;
            else if (c == '"') quoted = !quoted;
            else if (quoted) target.Append(c);
            else if (c == '(') depth++;
            else if (c == '<' && address == null) address = new StringBuilder();
            else if (c == '>' && address != null) { finished = address.ToString(); address = null; }
            else if ((c == ',' || c == ';') && address == null) add();
            else if (c == ':' && address == null) name.Clear();
            else target.Append(c);
        }
        add();
        return found;
    }

    public static string GetDomain(string address)
    {
        if (string.IsNullOrEmpty(address)) return "";
        return ToAscii(address.Substring(address.LastIndexOf('@') + 1).Trim(' ', '<', '>', '"', '.'));
    }

    // Write international domains the way computers compare them, such as xn--bcher-kva.example
    public static string ToAscii(string domain)
    {
        try { return new IdnMapping().GetAscii(domain).ToLowerInvariant(); }
        catch (ArgumentException) { return domain.ToLowerInvariant(); }
    }

    static readonly Dictionary<string, int> ZoneHours = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        { "UT", 0 }, { "UTC", 0 }, { "GMT", 0 }, { "Z", 0 }, { "EST", -5 }, { "EDT", -4 }, { "CST", -6 }, { "CDT", -5 }, { "MST", -7 }, { "MDT", -6 }, { "PST", -8 }, { "PDT", -7 }
    };

    public static DateTimeOffset? ReadDate(string text)
    {
        var match = Regex.Match(StripComments(text ?? ""), @"\b([0-9]{1,2})[\s-]+(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*[\s-]+([0-9]{4}|[0-9]{2})\s+([0-9]{1,2}):([0-9]{2})(?::([0-9]{2}))?(?:\.[0-9]+)?\s*([+-][0-9]{4}|[A-Za-z]{1,3})?", RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        int number(int group) => match.Groups[group].Success ? int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
        int year = number(3), month = "janfebmaraprmayjunjulaugsepoctnovdec".IndexOf(match.Groups[2].Value.ToLowerInvariant(), StringComparison.Ordinal) / 3 + 1;
        if (year < 100) year += year < 50 ? 2000 : 1900;
        var zone = match.Groups[7].Value;
        var offset = TimeSpan.Zero;
        if (zone.Length == 5) offset = new TimeSpan(int.Parse(zone.Substring(1, 2)), int.Parse(zone.Substring(3, 2)), 0);
        else if (ZoneHours.TryGetValue(zone, out int hours)) offset = TimeSpan.FromHours(hours);
        if (zone.StartsWith("-")) offset = offset.Negate();
        try { return new DateTimeOffset(year, month, number(1), number(4), number(5), Math.Min(number(6), 59), offset); }
        catch (ArgumentException) { return null; }
    }

    public static string StripComments(string text)
    {
        var kept = new StringBuilder();
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\' && depth > 0) i++;
            else if (c == '(') depth++;
            else if (c == ')' && depth > 0) { depth--; kept.Append(' '); }
            else if (depth == 0) kept.Append(c);
        }
        return kept.ToString();
    }
}
