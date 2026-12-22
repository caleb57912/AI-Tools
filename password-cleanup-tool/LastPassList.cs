using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// ===================== VARIABLES =====================
static class LastPassSettings
{
    public const string FileName = "LastPass-Import.csv";
    public const string DefaultFolders = "Clients, Work, Personal, Finance, Shopping";
    public const string NoteUrl = "http://sn";
    public const string SharedFolderPrefix = "Shared-";
    public const int MaxRowsPerFile = 199;
    public static readonly string[] Header = { "url", "username", "password", "extra", "name", "grouping", "fav", "totp" };

    // Sites placed in a folder automatically, only when that folder is in the app's folder box
    public static readonly Dictionary<string, string[]> FolderSites = new Dictionary<string, string[]>
    {
        { "Finance", new[] { "chase.com", "bankofamerica.com", "wellsfargo.com", "capitalone.com", "citi.com", "usbank.com", "pnc.com", "ally.com", "discover.com", "americanexpress.com",
            "paypal.com", "venmo.com", "fidelity.com", "vanguard.com", "schwab.com", "robinhood.com", "coinbase.com", "irs.gov", "intuit.com", "creditkarma.com", "experian.com", "equifax.com", "transunion.com" } },
        { "Shopping", new[] { "amazon.com", "ebay.com", "walmart.com", "target.com", "bestbuy.com", "homedepot.com", "lowes.com", "costco.com", "samsclub.com", "etsy.com", "newegg.com", "wayfair.com",
            "kohls.com", "macys.com", "nike.com", "chewy.com", "aliexpress.com" } },
        { "Personal", new[] { "netflix.com", "hulu.com", "disneyplus.com", "spotify.com", "facebook.com", "instagram.com", "twitter.com", "x.com", "reddit.com", "pinterest.com", "tiktok.com", "snapchat.com",
            "discord.com", "steampowered.com", "epicgames.com", "playstation.com", "xbox.com", "nintendo.com", "roblox.com", "twitch.tv" } },
        { "Work", new[] { "itglue.com", "myglue.com", "kaseya.com", "datto.com", "centrastage.net", "connectwise.com", "myconnectwise.net", "autotask.net", "screenconnect.com", "sentinelone.net", "axcient.com",
            "n-able.com", "ninjarmm.com", "huntress.io", "pax8.com" } }
    };
}
// =====================================================

class LastPassEntry
{
    public string Key, Url, Username, Password, Notes, Name, Folder, Favorite, Totp;
    public bool NameWasGenerated;
}

class LastPassList
{
    public List<LastPassEntry> Entries = new List<LastPassEntry>();
    public List<string> Folders = new List<string>();
    public int DuplicatesMerged, SecureNotes, SharedItems, EncodedPasswords;

    public static LastPassList Build(PasswordList list, IEnumerable<string> folders)
    {
        var result = new LastPassList { Folders = folders.ToList() };

        // Leave secure notes and shared items alone; everything else becomes one login per username
        var logins = new List<KeyValuePair<LoginRow, string>>();
        foreach (var row in list.Rows)
        {
            if (row.IsSecureNote) { result.SecureNotes++; continue; }
            if (row.Get("grouping").StartsWith(LastPassSettings.SharedFolderPrefix, StringComparison.OrdinalIgnoreCase)) { result.SharedItems++; continue; }
            foreach (var username in row.Usernames.Count > 0 ? row.Usernames : new List<string> { "" }) logins.Add(new KeyValuePair<LoginRow, string>(row, username));
        }

        // Merge only when the site, username and password all match, keeping every note
        foreach (var group in logins.GroupBy(l => LoginKey(l.Key, l.Value), StringComparer.Ordinal))
        {
            var rows = group.Select(l => l.Key).ToList();
            string first(string column) => rows.Select(r => r.Get(column).Trim()).FirstOrDefault(v => v != "") ?? "";
            var entry = new LastPassEntry
            {
                Key = group.Key,
                Url = rows[0].Get("url").Trim(),
                Username = group.First().Value,
                Password = rows[0].Get("password"),
                Notes = string.Join("\n", rows.Select(r => r.Note.Trim()).Where(n => n != "").Distinct()),
                Favorite = rows.Any(r => r.Get("fav").Trim() == "1") ? "1" : "0",
                Totp = first("totp"),
                Name = Regex.Replace(first("name"), @"\s+", " ")
            };
            var site = PasswordList.GetSite(entry.Url);
            if (IsRawName(entry.Name, site))
            {
                entry.Name = MyGlueList.ServiceName(site, entry.Url, entry.Name);
                entry.NameWasGenerated = true;
            }
            entry.Folder = result.PickFolder(first("grouping"), site);
            if (Regex.IsMatch(entry.Password, "&(amp|lt|gt|quot|#0?39);")) result.EncodedPasswords++;
            result.Entries.Add(entry);
        }
        result.DuplicatesMerged = logins.Count - result.Entries.Count;

        // Add the username where several cleaned-up names would look the same
        foreach (var group in result.Entries.GroupBy(e => e.Name.ToLowerInvariant()).Where(g => g.Count() > 1).ToList())
            foreach (var entry in group.Where(e => e.NameWasGenerated && e.Username != "")) entry.Name += " (" + entry.Username + ")";

        // Show items without a folder first so they are easy to sort
        result.Entries = result.Entries.OrderBy(e => e.Folder != "").ThenBy(e => e.Folder, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return result;
    }

    static string LoginKey(LoginRow row, string username)
    {
        var site = PasswordList.GetSite(row.Get("url"));
        return string.Join("\n", site == "" ? "name:" + row.Get("name").Trim() : site, username.ToLowerInvariant(), row.Get("password"));
    }

    // Treat blank names, web addresses and bare domains as names to clean up; keep names a person typed
    static bool IsRawName(string name, string site)
    {
        return name == "" || name.Contains("://") || (site != "" && PasswordList.GetSite("http://" + name) == site) || Regex.IsMatch(name, @"^[a-z0-9-]+(\.[a-z0-9-]+)*\.[a-z]{2,}$");
    }

    // Keep an existing folder; otherwise place only sites on the list above
    string PickFolder(string existing, string site)
    {
        if (existing != "" && existing != "(none)")
        {
            var match = Folders.FirstOrDefault(f => f.Equals(existing, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
            Folders.Add(existing);
            return existing;
        }
        var folder = LastPassSettings.FolderSites.FirstOrDefault(f => f.Value.Any(s => site == s || site.EndsWith("." + s))).Key;
        return Folders.FirstOrDefault(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase)) ?? "";
    }

    // Name one file per batch, because LastPass can fail on 200 or more items
    public List<string> BatchPaths(string path)
    {
        int count = (Entries.Count + LastPassSettings.MaxRowsPerFile - 1) / LastPassSettings.MaxRowsPerFile;
        if (count <= 1) return new List<string> { path };
        return Enumerable.Range(1, count).Select(n => Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + "-" + n + "-of-" + count + ".csv")).ToList();
    }

    public void Save(List<string> paths)
    {
        for (int i = 0; i < paths.Count; i++)
        {
            var table = new List<IEnumerable<string>> { LastPassSettings.Header };
            table.AddRange(Entries.Skip(i * LastPassSettings.MaxRowsPerFile).Take(LastPassSettings.MaxRowsPerFile)
                .Select(e => new[] { e.Url, e.Username, e.Password, e.Notes, e.Name, e.Folder, e.Favorite, e.Totp }));
            File.WriteAllText(paths[i], PasswordList.ToCsv(table), new UTF8Encoding(false));
        }
    }
}
