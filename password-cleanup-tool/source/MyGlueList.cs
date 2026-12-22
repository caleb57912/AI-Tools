using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

// ===================== VARIABLES =====================
static class MyGlueSettings
{
    public const string FileName = "MyGlue-Import.csv";
    public const string NameFormat = "{0} - {1}";
    public const string DefaultCategory = "Cloud";
    public const int MinimumNameLength = 3;
    public const int UppercaseUpTo = 3;
    public const string AndroidPrefix = "android://";
    public const string ChangedDateColumn = "timepasswordchanged";
    public static readonly string[] Header = { "name", "username", "password", "url", "password_category", "notes" };

    // Service names to use for a site and its subdomains; add your own here
    public static readonly Dictionary<string, string> ServiceNames = new Dictionary<string, string>
    {
        { "mail.google.com", "GMail" }, { "google.com", "Google" }, { "youtube.com", "YouTube" },
        { "microsoftonline.com", "O365" }, { "office.com", "O365" }, { "office365.com", "O365" }, { "live.com", "Microsoft" },
        { "myglue.com", "MyGlue" }, { "itglue.com", "IT Glue" }, { "icloud.com", "iCloud" }, { "firefoxaccounts", "Firefox" },
        { "quickbooks.intuit.com", "QuickBooks" }, { "paypal.com", "PayPal" }, { "linkedin.com", "LinkedIn" }, { "github.com", "GitHub" },
        { "godaddy.com", "GoDaddy" }, { "wordpress.com", "WordPress" }, { "docusign.com", "DocuSign" }, { "docusign.net", "DocuSign" },
        { "bankofamerica.com", "Bank of America" }, { "wellsfargo.com", "Wells Fargo" }, { "capitalone.com", "Capital One" },
        { "americanexpress.com", "American Express" }, { "aa.com", "American Airlines" }, { "ebay.com", "eBay" }, { "homedepot.com", "Home Depot" },
        { "bestbuy.com", "Best Buy" }, { "att.com", "AT&T" }, { "usps.com", "USPS" }, { "fedex.com", "FedEx" }, { "doordash.com", "DoorDash" },
        { "disneyplus.com", "Disney+" }, { "hbomax.com", "HBO Max" }
    };
}
// =====================================================

class MyGlueEntry
{
    public string Key, Name, Username, Password, Url, Category, Site;
    public List<string> Notes = new List<string>();
}

class MyGlueList
{
    public readonly List<MyGlueEntry> Entries = new List<MyGlueEntry>();
    public int SkippedNoPassword, RepeatedLogins, Flagged;

    public static MyGlueList Build(PasswordList list, string person, string category, string breachedText)
    {
        var result = new MyGlueList { SkippedNoPassword = list.Rows.Count(r => r.Get("password") == "") };
        var warnings = list.Audit(breachedText).Items.ToDictionary(i => i.Site + "\n" + i.Password, i => i.Reason, StringComparer.Ordinal);

        // Make one entry per site and password, merging notes and extra usernames
        foreach (var group in list.Rows.Where(r => r.Get("password") != "").GroupBy(EntryKey, StringComparer.Ordinal))
        {
            var main = group.FirstOrDefault(r => r.Usernames.Count > 0) ?? group.First();
            var url = main.Get("url").Trim();
            var entry = new MyGlueEntry
            {
                Key = group.Key,
                Site = PasswordList.GetSite(url),
                Username = main.Get("username").Trim(),
                Password = main.Get("password"),
                Url = IsWebAddress(url) ? url.Replace(" ", "%20") : "",
                Category = IsPublicSite(url) ? category : ""
            };
            entry.Name = string.Format(MyGlueSettings.NameFormat, person, ServiceName(entry.Site, url, main.Get("name")));

            // Fill the notes only with facts found in the exports
            entry.Notes.AddRange(group.Select(r => r.Note.Trim()).Where(n => n != "").Distinct());
            var others = PasswordList.MergeUsernames(group).Where(u => !u.Equals(entry.Username, StringComparison.OrdinalIgnoreCase)).ToList();
            if (others.Count > 0) entry.Notes.Add("Other usernames: " + string.Join("; ", others));
            if (entry.Url == "" && url != "") entry.Notes.Add("Saved for: " + (url.StartsWith(MyGlueSettings.AndroidPrefix) ? "Android app " + entry.Site : url));
            var changed = group.Select(r => ReadDate(r.Get(MyGlueSettings.ChangedDateColumn))).Max();
            if (changed != null) entry.Notes.Add("Password last changed in browser: " + Format(changed.Value));
            if (warnings.TryGetValue(entry.Site + "\n" + entry.Password, out var reason))
            {
                entry.Notes.Add("Change this password. Checked " + Format(DateTime.Now) + ": " + reason);
                result.Flagged++;
            }
            result.Entries.Add(entry);
        }

        result.MakeNamesUnique();
        return result;
    }

    // Items saved without a site are told apart by name
    static string EntryKey(LoginRow row)
    {
        var site = PasswordList.GetSite(row.Get("url"));
        return (site == "" ? "name:" + row.Get("name").Trim() : site) + "\n" + row.Get("password");
    }

    // MyGlue treats the same name and username as one entry, so tell those rows apart
    void MakeNamesUnique()
    {
        foreach (var group in Entries.GroupBy(MatchKey).Where(g => g.Select(e => e.Site).Distinct().Count() > 1).ToList())
            foreach (var entry in group) entry.Name += " (" + entry.Site + ")";

        foreach (var group in Entries.Where(e => e.Site != "").GroupBy(e => e.Site + "\n" + e.Username.ToLowerInvariant()).Where(g => g.Count() > 1))
        {
            RepeatedLogins++;
            foreach (var entry in group) entry.Notes.Add("This login was saved with " + group.Count() + " different passwords. Check which one is current.");
        }

        var used = new HashSet<string>();
        foreach (var entry in Entries)
        {
            var name = entry.Name;
            for (int number = 2; !used.Add(MatchKey(entry)); number++) entry.Name = name + " (" + number + ")";
        }
    }

    static string MatchKey(MyGlueEntry entry) => entry.Name.Trim().ToLowerInvariant() + "\n" + entry.Username.ToLowerInvariant();

    // Stop before saving if an edited name is too short or repeats another entry
    public void Validate()
    {
        var tooShort = Entries.FirstOrDefault(e => e.Name.Trim().Length < MyGlueSettings.MinimumNameLength);
        if (tooShort != null) throw new InvalidDataException("The name for " + tooShort.Site + " is too short. Double-click it and type a longer one.");
        var repeated = Entries.GroupBy(MatchKey).FirstOrDefault(g => g.Count() > 1);
        if (repeated != null) throw new InvalidDataException("\"" + repeated.First().Name + "\" is used twice with the same username, so one would overwrite the other in MyGlue. Double-click one and rename it.");
    }

    public void Save(string path)
    {
        Validate();
        var table = new List<IEnumerable<string>> { MyGlueSettings.Header };
        table.AddRange(Entries.Select(e => new[] { e.Name.Trim(), e.Username, e.Password, e.Url, e.Category, string.Join("\n", e.Notes) }));
        File.WriteAllText(path, PasswordList.ToCsv(table), new UTF8Encoding(false));
    }

    // Turn a site into a short service name, using the list above first
    public static string ServiceName(string site, string url, string exportName)
    {
        if (site == "") return exportName.Trim() == "" ? "Unknown" : exportName.Trim();
        var host = Regex.Replace(site, @":\d+$", "");
        for (var part = host; part != ""; part = part.Contains(".") ? part.Substring(part.IndexOf('.') + 1) : "")
            if (MyGlueSettings.ServiceNames.TryGetValue(part, out var known)) return known;

        var labels = host.Split('.');
        if (labels.Length < 2 || IPAddress.TryParse(host.Trim('[', ']'), out _)) return site;
        string word;
        if (url.StartsWith(MyGlueSettings.AndroidPrefix)) word = labels[1];
        else
        {
            // Skip two-part endings such as co.uk
            bool longEnding = labels.Length > 2 && labels.Last().Length == 2 && Regex.IsMatch(labels[labels.Length - 2], "^(co|com|org|net|gov|edu|ac)$");
            word = labels[labels.Length - (longEnding ? 3 : 2)];
        }
        return word.Length <= MyGlueSettings.UppercaseUpTo ? word.ToUpperInvariant() : char.ToUpperInvariant(word[0]) + word.Substring(1);
    }

    static bool IsWebAddress(string url) => Regex.IsMatch(url, "^https?://", RegexOptions.IgnoreCase);

    // Treat only internet sites as cloud; leave local devices without a category
    static bool IsPublicSite(string url)
    {
        if (!IsWebAddress(url)) return false;
        var host = Regex.Replace(PasswordList.GetSite(url), @":\d+$", "");
        return host.Contains(".") && !IPAddress.TryParse(host.Trim('[', ']'), out _) && !Regex.IsMatch(host, @"\.(local|lan|internal|home|localdomain)$|\.home\.arpa$");
    }

    // Firefox stores dates as milliseconds since 1970
    static DateTime? ReadDate(string text)
    {
        if (!long.TryParse(text, out var milliseconds) || milliseconds < 946684800000 || milliseconds > 4102444800000) return null;
        return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).LocalDateTime;
    }

    static string Format(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
