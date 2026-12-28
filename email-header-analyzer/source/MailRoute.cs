using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

// One stop on the way to the inbox, read from one Received header
class Hop
{
    public Header Source;
    public string From = "", Claimed = "", FromIp = "", ClaimedIp = "", By = "", Protocol = "", Tls = "", Id = "", For = "";
    public DateTimeOffset? Time;
    public TimeSpan? Delay;
    public bool Encrypted;

    // True when the receiving server looked the sending server's name up, instead of repeating what it called itself
    public bool NameChecked;

    // What part this stop played, such as the server that sent the email in
    public string Role = "";
    public bool IsOrigin;

    // True for stops from before the mail provider got the email, which the sender could have made up
    public bool CanBeFake;
    public bool FromInternet => FromIp != "" && MailRoute.IsPublic(FromIp);

    // True when the sending server gave a different address than the one the receiving server saw
    public bool Mismatch => ClaimedIp != "" && ClaimedIp != FromIp;

    // True when the sender signed in with a password, as mail apps do
    public bool SignedIn => Regex.IsMatch(Protocol, @"\b(UTF8|E)?SMTPS?A\b", RegexOptions.IgnoreCase);

    // True when the line can't be read with certainty, so nothing older than it is believed
    public bool Unclear;

    // The SPF, DKIM and DMARC results recorded at this stop. Unconfirmed ones could have been added by the sender.
    public List<AuthResult> Checks = new List<AuthResult>();
    public bool ChecksConfirmed;
}

static class MailRoute
{
    // List the stops oldest first. Each server adds its Received header to the top.
    public static List<Hop> Read(EmailHeaders headers)
    {
        var hops = headers.Named("Received").Select(ReadHop).Reverse().ToList();
        for (int i = 1; i < hops.Count; i++)
            if (hops[i].Time != null && hops[i - 1].Time != null) hops[i].Delay = hops[i].Time - hops[i - 1].Time;
        return hops;
    }

    static Hop ReadHop(Header header)
    {
        var hop = new Hop { Source = header };
        int dateStart = header.Start.LastIndexOf(';');
        var route = dateStart < 0 ? header.Start : header.Start.Substring(0, dateStart);
        hop.Time = HeaderText.ReadDate(dateStart < 0 ? header.Start : header.Start.Substring(dateStart + 1));

        // Split "from A (details) by B (details) with C id D" at the words outside parentheses
        var parts = new Dictionary<string, string>();
        string key = null;
        int start = 0, depth = 0;

        // The word after "from" is a name the sending server picked, so "by" or a bracket there must not count as part of the layout
        var opening = Regex.Match(route, @"^\s*from\s+\S+", RegexOptions.IgnoreCase);
        if (opening.Success)
        {
            key = "from";
            start = route.IndexOf("from", StringComparison.OrdinalIgnoreCase) + 4;
        }
        foreach (Match word in new Regex(@"[()]|(?<![^\s)])(from|by|with|id|via|for)(?=\s)", RegexOptions.IgnoreCase).Matches(route, opening.Length))
        {
            if (word.Value == "(") depth++;
            else if (word.Value == ")") depth = Math.Max(0, depth - 1);
            else if (depth == 0)
            {
                if (key != null && !parts.ContainsKey(key)) parts[key] = route.Substring(start, word.Index - start).Trim();
                key = word.Value.ToLowerInvariant();
                start = word.Index + word.Length;
            }
        }
        if (key != null && !parts.ContainsKey(key)) parts[key] = route.Substring(start).Trim();
        string part(string name) => parts.TryGetValue(name, out var value) ? value : "";

        var from = part("from");
        hop.By = part("by").Split(' ')[0].Trim('[', ']', ';').ToLowerInvariant();
        hop.Protocol = HeaderText.StripComments(part("with")).Trim();
        ReadAddresses(hop, from);
        hop.Id = part("id").Split(' ')[0].Trim(';');
        hop.For = part("for").Split(' ')[0].Trim('<', '>', ';');

        // Prefer the name the receiving server looked up over the name the sender claimed
        var afterName = Regex.Replace(from.Substring(from.Split(' ')[0].Length), Greeting, " ", RegexOptions.IgnoreCase);
        var looked = Regex.Match(afterName, @"\((?:[^()\s]+@)?([A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)*\.[A-Za-z][A-Za-z0-9-]*)\.?\s+\(?\[");
        hop.From = (looked.Success ? looked.Groups[1].Value : from.Split(' ')[0].Trim('[', ']')).ToLowerInvariant();
        var greeted = Regex.Match(from.Substring(from.Split(' ')[0].Length), Greeting, RegexOptions.IgnoreCase);
        hop.Claimed = (greeted.Success ? greeted.Groups[1].Value : from.Split(' ')[0]).Trim('[', ']').ToLowerInvariant();
        hop.NameChecked = looked.Success && from.IndexOf("may be forged", StringComparison.OrdinalIgnoreCase) < 0;
        if (hop.Mismatch && !looked.Success && FindIp(hop.Claimed) == hop.ClaimedIp) hop.From = hop.FromIp;
        var tls = Regex.Match(route, @"\bTLS\s?v?(1)[._]?([0-3])\b", RegexOptions.IgnoreCase);
        if (tls.Success) hop.Tls = "TLS " + tls.Groups[1].Value + "." + tls.Groups[2].Value;
        hop.Encrypted = Regex.IsMatch(part("with"), @"\b(E|UTF8|L)?SMTPSA?\b|LMTPS|HTTPS|TLS", RegexOptions.IgnoreCase) || Regex.IsMatch(route, @"\bTLS[\sv_=]*1|version=TLS|cipher=|using TLS", RegexOptions.IgnoreCase);
        return hop;
    }

    // The first word is only what the sending server called itself. The address after it is what the receiving server saw.
    // Some servers write the greeting as helo=name or (HELO name), so set that aside too.
    const string Greeting = @"\b[HE][EH]LO[=\s]+([^\s()]+)";

    static void ReadAddresses(Hop hop, string from)
    {
        var first = from.Split(' ')[0];
        var rest = from.Substring(first.Length);
        var named = Regex.Match(rest, Greeting, RegexOptions.IgnoreCase);
        var addresses = FindIps(Regex.Replace(rest, Greeting, " ", RegexOptions.IgnoreCase));
        var recorded = addresses.FirstOrDefault(IsPublic) ?? addresses.FirstOrDefault() ?? "";
        var claimed = FindIp(first);
        hop.FromIp = recorded != "" ? recorded : claimed;
        hop.ClaimedIp = recorded != "" && claimed != "" ? claimed : FindIp(named.Value.Replace('=', ' '));
        if (hop.FromIp == "") { hop.FromIp = hop.ClaimedIp; hop.ClaimedIp = ""; }

        // Two different addresses, or an address in a line without a readable receiver, may be the sender's doing
        // An internet address in front of a private one is the same: servers that write the address they saw first put the greeting after it
        hop.Unclear = addresses.Count > 1 || (from != "" && hop.By == "") || (IsPublic(claimed) && recorded != "" && !IsPublic(recorded));
    }

    // True when the address is in one of the ranges, written like 192.0.2.0/24
    public static bool InRanges(string text, IEnumerable<string> ranges)
    {
        if (!IPAddress.TryParse(text, out var ip)) return false;
        var bytes = (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).GetAddressBytes();
        return ranges.Any(range =>
        {
            var parts = range.Split('/');
            var start = IPAddress.Parse(parts[0]).GetAddressBytes();
            return start.Length == bytes.Length && Enumerable.Range(0, int.Parse(parts[1])).All(bit => ((start[bit / 8] ^ bytes[bit / 8]) & (0x80 >> (bit % 8))) == 0);
        });
    }

    public static bool IsMicrosoftRelay(string ip) => InRanges(ip, CheckSettings.MicrosoftRelays);

    // True when the email came from another company's server. A name alone doesn't make a server Microsoft's, so its address must match too.
    static bool CameFromOutside(Hop hop)
    {
        if (hop.Unclear) return true;
        if (!hop.FromInternet) return false;
        var provider = SenderCheck.Provider(hop.By);
        if (SenderCheck.Provider(hop.From) != provider) return true;
        if (provider == "outlook.com") return !IsMicrosoftRelay(hop.FromIp) && !InRanges(hop.FromIp, CheckSettings.MicrosoftInside);

        // A stranger's server can greet with the provider's own name, so believe only a name the provider looked up.
        // Even then, customers and students can have a computer named under their provider's or school's domain.
        return !(hop.NameChecked && CheckSettings.NamesOnlyServers.Contains(provider));
    }

    // Find the server the email most likely started at, or null if the trail doesn't show one.
    // Microsoft 365 records honestly what it received, so its stops can be followed back past its own relays and a known filter.
    public static Hop FindSource(List<Hop> hops, List<Hop> providerStops, string filter)
    {
        var entry = providerStops.LastOrDefault();
        if (entry == null) return null;
        var follow = SenderCheck.Provider(entry.By);
        int at = hops.IndexOf(entry) - 1;
        Hop source = null;
        if (filter != "")
        {
            // The filter's own stops can be believed. If it got the email from a stranger and not from the mail provider, that is the source.
            var writer = SenderCheck.Provider(entry.From);
            for (int i = at; i >= 0 && SenderCheck.Provider(hops[i].By) == writer; i--)
                if (hops[i].Unclear || (hops[i].FromInternet && !IsMicrosoftRelay(hops[i].FromIp) && !(hops[i].NameChecked && SenderCheck.Provider(hops[i].From) == follow))) return hops[i];
            while (at >= 0 && SenderCheck.Provider(hops[at].By) != follow) at--;
        }
        else if (IsMicrosoftRelay(entry.FromIp)) { source = entry; follow = "outlook.com"; }
        else
        {
            // An email that never left Microsoft 365 has no outside server to name
            return follow == "outlook.com" && !CameFromOutside(entry) ? null : entry;
        }
        for (; at >= 0 && SenderCheck.Provider(hops[at].By) == follow; at--)
        {
            if (IsMicrosoftRelay(hops[at].FromIp)) { source = hops[at]; follow = "outlook.com"; }
            else if (CameFromOutside(hops[at])) return hops[at];

            // The email was written in a mailbox here, so anything older is made up
            if (hops[at].Protocol.IndexOf("mapi", StringComparison.OrdinalIgnoreCase) >= 0) break;
        }
        return source;
    }

    public static string FindIp(string text) => FindIps(text).FirstOrDefault() ?? "";

    static List<string> FindIps(string text)
    {
        var found = new List<string>();
        foreach (Match match in Regex.Matches(text, @"(?:IPv6:)?([0-9A-Fa-f:]*:[0-9A-Fa-f:.]+|[0-9]{1,3}(?:\.[0-9]{1,3}){3})(?![\w.-])", RegexOptions.IgnoreCase))
        {
            // Skip numbers that are part of a longer name such as 1.2.3.4.example.com
            if (match.Index > 0 && (char.IsLetterOrDigit(text[match.Index - 1]) || ".-".IndexOf(text[match.Index - 1]) >= 0)) continue;
            if (IPAddress.TryParse(match.Groups[1].Value, out var ip)) found.Add((ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString());
        }
        return found.Distinct().ToList();
    }

    public static bool IsPublic(string text)
    {
        if (!IPAddress.TryParse(text, out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (b[0] == 0x20 && b[1] == 0x02) return IsPublic(new IPAddress(b.Skip(2).Take(4).ToArray()).ToString());
            return (b[0] & 0xE0) == 0x20;
        }
        return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224 || (b[0] == 100 && (b[1] & 0xC0) == 64) || (b[0] == 169 && b[1] == 254)
            || (b[0] == 172 && (b[1] & 0xF0) == 16) || (b[0] == 192 && b[1] == 168));
    }

    // Stops from the one where the message reached the recipient's mail provider, newest first.
    // Only these were written by the provider. A sender can invent anything older.
    // connectingIp is the outside address Microsoft 365 records, or empty for other providers.
    public static List<Hop> FindProviderStops(List<Hop> hops, string connectingIp)
    {
        var stops = new List<Hop>();
        foreach (var hop in Enumerable.Reverse(hops))
        {
            stops.Add(hop);
            if (CameFromOutside(hop) || (hop.FromInternet && hop.FromIp == connectingIp)) break;
        }
        return stops;
    }

    // How the email was handed over, for the path table and the report
    public static string DescribeHandover(Hop hop)
    {
        var protocol = hop.Protocol == "" ? "" : hop.Protocol.Length > 40 ? hop.Protocol.Substring(0, 40) : hop.Protocol;
        return string.Join(", ", new[] { hop.Encrypted ? "encrypted" + (hop.Tls == "" ? "" : " with " + hop.Tls) : "encryption not stated", protocol }.Where(p => p != ""));
    }

    // The results recorded at one stop, one per line
    public static List<string> DescribeChecks(Hop hop)
    {
        var lines = new[] { "spf", "dkim", "dmarc" }.Select(m => Tuple.Create(m, hop.Checks.Where(r => r.Method == m).OrderByDescending(r => r.Result == "pass").FirstOrDefault()))
            .Where(p => p.Item2 != null).Select(p => p.Item1.ToUpperInvariant() + " " + p.Item2.Result).ToList();
        if (lines.Count > 0 && !hop.ChecksConfirmed) lines.Add("(not confirmed)");
        return lines;
    }

    // Everything the lookup found about an address, one fact per line
    public static List<string> DescribeOwner(IpInfo info)
    {
        var lines = new List<string>();
        void add(string label, string value) { if (value != "") lines.Add(label + ": " + value); }
        add("Owner", info.Owner);
        add("Network", info.Network);
        add("Address range", info.Range);
        add("Registered in", info.RegisteredIn);
        add("Registered since", info.Since);
        add("Registry", info.Registry);
        return lines;
    }

    public static string DescribeBlocklists(IpInfo info)
    {
        if (!info.ListsAsked) return "";
        var missed = info.ListsFailed == 0 ? "" : ". " + info.ListsFailed + " could not be checked";
        if (info.ListedOn.Count > 0) return "Listed on " + string.Join(", ", info.ListedOn) + missed;
        if (!info.ListsDone) return info.Failed.Contains("blocklists") ? "Could not be checked" : "Still checking...";
        return info.ListsChecked == 0 ? "Could not be checked" : "Not on the " + info.ListsChecked + " lists that answered" + missed;
    }

    public static string DescribeDelay(TimeSpan? delay)
    {
        if (delay == null) return "";
        var time = delay.Value.Duration();
        var text = time.TotalSeconds < 60 ? (int)time.TotalSeconds + " s"
            : time.TotalMinutes < 60 ? (int)time.TotalMinutes + " min " + time.Seconds + " s"
            : time.TotalDays < 2 ? (int)time.TotalHours + " h " + time.Minutes + " min"
            : (int)time.TotalDays + " days";
        return (delay.Value < TimeSpan.Zero ? "-" : "") + text;
    }

    public static string DescribeTime(DateTimeOffset? time) => time == null ? "" : time.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
}
