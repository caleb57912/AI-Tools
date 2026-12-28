using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// ===================== VARIABLES =====================
static class CheckSettings
{
    // Warn when the date typed into the email is this far from when it was sent
    public static readonly TimeSpan DateGap = TimeSpan.FromHours(24);

    // Point out a stop that took longer than this
    public static readonly TimeSpan SlowStop = TimeSpan.FromMinutes(30);

    // Mail providers whose servers use more than one domain
    public static readonly string[][] SameProvider =
    {
        new[] { "outlook.com", "office365.com", "exchangelabs.com", "microsoft.com", "hotmail.com" },
        new[] { "icloud.com", "me.com", "mac.com", "apple.com" },
        new[] { "google.com", "gmail.com" },
        new[] { "yahoo.com", "aol.com", "yahoodns.net" }
    };

    // Free mail services, where every person shares the same domain, so the part before the @ matters too
    public static readonly string[] SharedDomains =
    {
        "gmail.com", "googlemail.com", "outlook.com", "hotmail.com", "live.com", "msn.com", "yahoo.com", "ymail.com", "aol.com",
        "icloud.com", "me.com", "mac.com", "proton.me", "protonmail.com", "mail.com", "zoho.com",
        "web.de", "t-online.de", "orange.fr", "free.fr", "laposte.net", "libero.it", "yandex.ru", "mail.ru", "qq.com", "163.com",
        "comcast.net", "att.net", "verizon.net", "sbcglobal.net", "bellsouth.net", "cox.net", "btinternet.com"
    };

    // Free mail services with a domain for many countries, such as yahoo.co.uk and gmx.de
    public static readonly string[] SharedBrands = { "yahoo", "hotmail", "live", "outlook", "gmx", "aol", "yandex" };

    // Mail providers that put their results just below their own Received header. The standard, RFC 8601, says above it,
    // so anywhere else a result down there could have been added by the sender.
    public static readonly string[] ResultsBelow = { "google.com" };

    // Mail providers that don't name customers' computers under their own domain
    public static readonly string[] NamesOnlyServers = { "google.com", "yahoo.com", "icloud.com" };

    // Mail filters that receive an email first and pass it on. Their servers make the final SPF, DKIM and DMARC checks fail.
    // Inky's addresses are from its public SPF record, spf-1.inkyphishfence.com, read on 2026-12-23
    public static readonly Dictionary<string, string[]> FilterServers = new Dictionary<string, string[]>
    {
        { "Inky", new[] { "100.24.129.5", "3.231.237.226", "3.132.222.232", "3.132.108.44", "13.52.203.50", "54.176.221.149", "34.210.15.192", "100.21.157.149", "52.60.91.15", "99.79.118.75" } }
    };

    // Microsoft 365's shared sending servers, from its public SPF record, spf.protection.outlook.com, read on 2026-12-23
    public static readonly string[] MicrosoftRelays =
    {
        "40.92.0.0/15", "40.107.0.0/16", "52.100.0.0/15", "52.102.0.0/16", "52.103.0.0/17", "104.47.0.0/17",
        "2a01:111:f400::/48", "2a01:111:f403::/49", "2a01:111:f403:8000::/51", "2a01:111:f403:c000::/51", "2a01:111:f403:f000::/52"
    };

    // Addresses Microsoft 365 uses between its own servers, which appear in the headers it writes. Microsoft doesn't list these.
    public static readonly string[] MicrosoftInside = { "2603:1096::/32", "2603:10a6::/32", "2603:10b6::/32", "2603:10c6::/32", "2603:10d6::/32" };

    // Signs that a program wrote the email. Nodemailer starts its boundaries with _NmP and greets servers as [127.0.0.1] by default (nodemailer 10 source).
    public const string NodemailerBoundary = "_NmP";
    public static readonly string[] ScriptNames = { "nodemailer", "phpmailer", "swiftmailer", "python", "sendemail", "curl" };

    // Whose ARC records to believe. Anyone can add one, so list only mail systems you trust.
    public static readonly string[] TrustedSealers = { "microsoft.com", "google.com", "inkyphishfence.com", "inky.com" };
    public static readonly string[] FilterSealers = { "inkyphishfence.com", "inky.com" };

    // Microsoft 365 threat categories, from learn.microsoft.com/defender-office-365/message-headers-eop-mdo
    public static readonly Dictionary<string, string> DangerCategories = new Dictionary<string, string>
    {
        { "AMP", "malware" }, { "BIMP", "brand impersonation" }, { "DIMP", "domain impersonation" }, { "FTBP", "a blocked attachment type" }, { "GIMP", "impersonation" },
        { "HPHSH", "high confidence phishing" }, { "HPHISH", "high confidence phishing" }, { "INTOS", "phishing from inside the organization" }, { "MALW", "malware" },
        { "PHSH", "phishing" }, { "SAP", "an unsafe attachment" }, { "SPOOF", "spoofing" }, { "UIMP", "user impersonation" }
    };
    public static readonly Dictionary<string, string> SpamCategories = new Dictionary<string, string>
    {
        { "BULK", "bulk mail" }, { "HSPM", "high confidence spam" }, { "OSPM", "outbound spam" }, { "SPM", "spam" }
    };
}
// =====================================================

enum Level { Fail, Warn, Pass, Info }

class Finding
{
    public Level Level;
    public string Check, Result, Meaning;
    public bool FromLookup;
}

// One "method=result" from an Authentication-Results header, such as spf=pass smtp.mailfrom=example.com
class AuthResult
{
    public string Method, Result, Note = "";
    public readonly Dictionary<string, string> Details = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public string Get(string name) => Details.TryGetValue(name, out var value) ? value : "";
}

class SenderCheck
{
    public EmailHeaders Headers;
    public List<Hop> Hops;
    public List<Finding> Findings = new List<Finding>();
    public Level Verdict;
    public string Headline, NextStep, Why = "", FromText = "", Subject = "";

    string fromDomain = "", fromAddress = "", checkedBy = "", filter = "";
    bool trusted, misplaced;

    // The headers the final results were read from
    readonly List<Header> used = new List<Header>();
    List<Hop> providerStops;
    ArcRecord arc;

    // The server the email most likely started at, or null, and the first Microsoft 365 relay after it
    Hop source, relay;

    public static SenderCheck Run(string text)
    {
        var check = new SenderCheck { Headers = EmailHeaders.Parse(text) };
        if (check.Headers.All.Count == 0) return null;
        check.Hops = MailRoute.Read(check.Headers);
        check.providerStops = MailRoute.FindProviderStops(check.Hops, check.MicrosoftField("CIP"));
        check.filter = CheckSettings.FilterServers.FirstOrDefault(f => f.Value.Contains(check.providerStops.LastOrDefault()?.FromIp)).Key ?? "";
        check.Subject = check.Headers.First("Subject")?.Value ?? "";
        var final = check.ReadResults();
        check.ReadArc(final);
        check.LabelStops();
        check.ReadSteps();
        check.CheckFrom();
        check.CheckFirstStep();
        check.CheckAuthentication(final);
        check.CheckReplyAddresses();
        check.CheckProviderVerdict();
        check.CheckRoute();
        check.CheckScriptSigns();
        check.Findings = check.Findings.OrderBy(f => f.Level).ToList();
        check.Decide();
        return check;
    }

    void Add(Level level, string check, string result, string meaning) => Findings.Add(new Finding { Level = level, Check = check, Result = result, Meaning = meaning });

    // ---------- Who it says it's from ----------
    void CheckFrom()
    {
        var headers = Headers.Named("From");
        var senders = headers.SelectMany(h => HeaderText.ReadAddresses(h.Start)).ToList();
        if (senders.Count == 0)
        {
            Add(Level.Warn, "From address", "Missing", "There is no readable From address. Check that you copied all of the headers.");
            return;
        }
        var from = senders[0];
        fromDomain = from.Domain;
        fromAddress = from.Address;
        if (fromDomain == "") Add(Level.Warn, "From address", "Not readable", "The From line is broken, so this app can't tell which address was checked. Your mail app may show a different one.");
        FromText = (from.Name == "" ? "" : from.Name + " ") + "<" + from.Address + ">";

        if (headers.Count > 1) Add(Level.Fail, "From address", headers.Count + " From headers", "A real email has one. Extra ones are used to show you a different sender than the one that was checked: " + string.Join(", ", senders.Select(s => s.Address)) + ".");
        else if (senders.Count > 1) Add(Level.Warn, "From address", senders.Count + " addresses", "The email names more than one sender, which is rare: " + string.Join(", ", senders.Select(s => s.Address)) + ".");

        // A name that looks like an address hides the real one, because many mail apps show only the name
        // Lookalike symbols and invisible characters are undone first, so they can't hide the address from this check.
        var name = Regex.Replace(HeaderText.Simplify(from.Name), @"\p{Cf}", "");
        var shown = Regex.Match(name, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+");
        if (shown.Success && !DomainList.SameOwner(HeaderText.GetDomain(shown.Value), fromDomain))
            Add(Level.Fail, "Sender name", "Shows a different address", "The name says " + shown.Value + ", but the real address is " + from.Address + ". This is a common trick.");
        else if (shown.Success && IsOtherPerson(shown.Value, from.Address))
            Add(Level.Warn, "Sender name", "Shows a different address", "The name says " + shown.Value + ", but the real address is " + from.Address + ". Anyone can get an address at " + fromDomain + ", so these may be two different people.");
        if (headers.Any(h => HeaderText.HasDirectionTricks(h.Start) || HeaderText.HasDirectionTricks(RawDecoded(h.Start))))
            Add(Level.Warn, "Sender name", "Has hidden characters", "The sender's name has invisible characters that change the direction of text. They can disguise a name.");
        CheckLookalike("From address", fromDomain);
    }

    // True for two addresses at the same free mail service that don't belong to the same person
    static bool IsOtherPerson(string first, string second)
    {
        var domain = HeaderText.GetDomain(first).ToLowerInvariant();
        bool shared = CheckSettings.SharedDomains.Contains(domain) || (CheckSettings.SharedBrands.Contains(domain.Split('.')[0]) && DomainList.GetOwner(domain) == domain);
        return shared && Mailbox(first) != Mailbox(second);
    }

    // Gmail ignores dots, and text after a plus sign doesn't change who gets the email
    static string Mailbox(string address)
    {
        var name = address.Substring(0, Math.Max(0, address.LastIndexOf('@'))).Trim(' ', '<', '"').ToLowerInvariant().Split('+')[0];
        return HeaderText.GetDomain(address).Equals("gmail.com", StringComparison.OrdinalIgnoreCase) ? name.Replace(".", "") : name;
    }

    // Decode without cleaning, so hidden characters can still be seen
    static string RawDecoded(string raw)
    {
        var text = new StringBuilder();
        foreach (Match word in Regex.Matches(raw, @"=\?utf-8\?B\?([^?\s]*)\?=", RegexOptions.IgnoreCase))
            try { text.Append(Encoding.UTF8.GetString(Convert.FromBase64String(word.Groups[1].Value))); } catch (FormatException) { }
        if (Regex.IsMatch(raw, "=E2=80=A[A-E]|=E2=81=A[6-9]", RegexOptions.IgnoreCase)) text.Append('\u202E');
        return text.ToString();
    }

    void CheckLookalike(string check, string domain)
    {
        if (domain.Split('.').Any(p => p.StartsWith("xn--")))
            Add(Level.Warn, check, "Uses special letters", "The domain " + domain + " has letters from outside the English alphabet. Some look the same as English letters, so compare it with the real website's address.");
    }

    // ---------- SPF, DKIM and DMARC ----------
    // Name the company behind a mail server
    public static string Provider(string domain)
    {
        var owner = DomainList.GetOwner(domain);
        var family = CheckSettings.SameProvider.FirstOrDefault(f => f.Contains(owner));
        return family == null ? owner : family[0];
    }

    // Use only the results the recipient's mail provider added. Copies further down can be faked by the sender.
    List<AuthResult> ReadResults()
    {
        var results = new List<AuthResult>();
        string firstWriter = null;
        foreach (var header in Headers.All)
        {
            if (firstWriter != null && header.Name.Equals("Received", StringComparison.OrdinalIgnoreCase)) break;
            if (!header.Name.Equals("Authentication-Results", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = SplitResults(header.Start);
            var writer = parts.Count > 0 && !Regex.IsMatch(parts[0], @"^[\w-]+\s*=") ? HeaderText.StripComments(parts[0]).Trim().Split(' ')[0].ToLowerInvariant() : "";
            if (firstWriter == null) firstWriter = writer;
            else if (writer == "" || Provider(writer) != Provider(firstWriter)) continue;
            results.AddRange(ReadResultList(header.Start));
            used.Add(header);

            // Below the provider's own stop the sender's headers begin, so never read a second one there
            if (!AddedByProvider(header)) break;
        }
        if (firstWriter == null) return results;

        // Microsoft 365 leaves its own name out, so its results are recognized by its servers
        var writtenBy = firstWriter == "" ? "outlook.com" : Provider(firstWriter);
        var providers = providerStops.Select(h => Provider(h.By)).ToList();
        checkedBy = firstWriter == "" ? "a server that didn't give its name" : firstWriter;

        // Yahoo and iCloud record their servers as a private address or a short name, so those can't be compared
        bool named = providers.Contains(writtenBy) || (providers.Count > 0 && providers.All(p => p == writtenBy || !HasDomain(p)));
        misplaced = named && !AddedByProvider(used[0]) && !(providers.Contains(writtenBy) && CheckSettings.ResultsBelow.Contains(writtenBy));
        trusted = named && !misplaced && (AddedByProvider(used[0]) || AboveNextStop(used[0]));
        if (trusted && firstWriter == "") checkedBy = "Microsoft 365";
        return results;
    }

    static bool HasDomain(string server) => server.Contains(".") && !System.Net.IPAddress.TryParse(server, out _);

    // Servers add headers to the top, so everything above the stop where the email reached the provider was added by the provider
    bool AddedByProvider(Header header) => providerStops.Count > 0 && header.Place < providerStops.Last().Source.Place;

    // True when a header is above the first stop the provider didn't write
    bool AboveNextStop(Header header) => providerStops.Count > 0 && (Hops.Count == providerStops.Count || header.Place < Hops[Hops.Count - providerStops.Count - 1].Source.Place);

    // One header holds one SPF and one DMARC result. If there are more, a sender may have slipped one in, so keep the worst.
    public static List<AuthResult> ReadResultList(string text)
    {
        var results = SplitResults(text).Select(ReadResult).Where(r => r != null).ToList();
        foreach (var method in new[] { "spf", "dmarc" })
        {
            var worst = results.Where(r => r.Method == method).OrderByDescending(r => r.Result == "fail").ThenBy(r => r.Result == "pass").FirstOrDefault();
            results.RemoveAll(r => r.Method == method && r != worst);
        }
        if (!QuoteInComment(text)) return results;
        results.RemoveAll(r => r.Method == "compauth");
        foreach (var result in results.Where(r => r.Result == "pass")) result.Result = "unclear";
        return results;
    }

    // Some servers repeat the sender's address in a (comment). A quoted address there can hold brackets that end the comment early,
    // so what follows may be the sender's own text and a pass can't be believed.
    static bool QuoteInComment(string text)
    {
        bool quoted = false;
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\' && (quoted || depth > 0)) i++;
            else if (c == '"' && depth > 0) return true;
            else if (c == '"') quoted = !quoted;
            else if (!quoted) depth = Math.Max(0, depth + (c == '(' ? 1 : c == ')' ? -1 : 0));
        }
        return false;
    }

    // Split at semicolons that are not inside quotes or (comments)
    static List<string> SplitResults(string text)
    {
        var parts = new List<string>();
        var part = new StringBuilder();
        bool quoted = false;
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            // A backslash makes the next character plain text. Without this, a sender's address could end the quotes early.
            if (c == '\\' && (quoted || depth > 0) && i + 1 < text.Length) { part.Append(c).Append(text[++i]); continue; }
            if (c == '"' && depth == 0) quoted = !quoted;
            if (!quoted) depth = Math.Max(0, depth + (c == '(' ? 1 : c == ')' ? -1 : 0));
            if (c == ';' && !quoted && depth == 0) { parts.Add(part.ToString().Trim()); part.Clear(); }
            else part.Append(c);
        }
        parts.Add(part.ToString().Trim());
        return parts.Where(p => p != "").ToList();
    }

    static AuthResult ReadResult(string text)
    {
        var start = Regex.Match(text, @"^([\w-]+)(?:/[0-9]+)?\s*=\s*([\w-]+)\s*(?:\(([^)]*)\))?");
        if (!start.Success) return null;
        var result = new AuthResult { Method = start.Groups[1].Value.ToLowerInvariant(), Result = start.Groups[2].Value.ToLowerInvariant(), Note = start.Groups[3].Value.Trim() };

        // Take a quoted value to its real end, so "a@example.com"@example.net stays an address at example.net
        int end = start.Groups[2].Index + start.Groups[2].Length;
        foreach (Match detail in Regex.Matches(HeaderText.StripComments(text.Substring(end)), @"(?<![^\s])([\w.-]+)\s*=\s*((?:""(?:[^""\\]|\\.)*""|[^\s""])+)"))
            if (!result.Details.ContainsKey(detail.Groups[1].Value)) result.Details[detail.Groups[1].Value] = detail.Groups[2].Value.Trim('"');
        return result;
    }

    static string SpfDomain(AuthResult spf) => spf == null ? "" : HeaderText.GetDomain(spf.Get("smtp.mailfrom") != "" ? spf.Get("smtp.mailfrom") : spf.Get("smtp.helo"));

    static string Signer(AuthResult dkim) => dkim == null ? "" : HeaderText.GetDomain(dkim.Get("header.d") != "" ? dkim.Get("header.d") : dkim.Get("header.i"));

    // True when the results tie the email to the From address people see
    bool ProvesFrom(List<AuthResult> results)
    {
        var dmarc = results.FirstOrDefault(r => r.Method == "dmarc");
        var about = dmarc == null ? "" : HeaderText.GetDomain(dmarc.Get("header.from"));
        if (fromDomain == "" || (about != "" && !DomainList.SameOwner(about, fromDomain))) return false;
        if (dmarc?.Result == "pass") return true;
        if (dmarc?.Result == "fail") return false;
        var spf = results.FirstOrDefault(r => r.Method == "spf");
        return (spf?.Result == "pass" && DomainList.SameOwner(SpfDomain(spf), fromDomain)) || results.Any(r => r.Method == "dkim" && r.Result == "pass" && DomainList.SameOwner(Signer(r), fromDomain));
    }

    // Read the ARC record and what the provider said about it
    void ReadArc(List<AuthResult> final)
    {
        var providers = providerStops.Select(h => Provider(h.By)).ToList();
        arc = ArcRecord.Read(Headers, AddedByProvider, sealer => providers.Contains(Provider(sealer)));
        var direct = trusted ? final.FirstOrDefault(r => r.Method == "arc") : null;
        if (direct != null) arc.Answer = direct.Result;
        arc.Confirm(sealer => CheckSettings.TrustedSealers.Contains(DomainList.GetOwner(sealer)));
    }

    // Match every recorded set of results to the stop it was about
    void ReadSteps()
    {
        var found = Headers.All.Where(h => Regex.IsMatch(h.Name, "^(X-MS-Exchange-)?Authentication-Results(-Original)?$", RegexOptions.IgnoreCase))
            .Select(h => Tuple.Create(h, ReadResultList(h.Start), trusted && (used.Contains(h) || AddedByProvider(h)) && !h.Name.EndsWith("Original", StringComparison.OrdinalIgnoreCase)))
            .Concat(arc.Sets.Select(s => Tuple.Create(s.Source, s.Results, s.Confirmed)));
        foreach (var record in found.OrderByDescending(r => r.Item3))
        {
            if (!record.Item2.Any(r => r.Method == "spf" || r.Method == "dkim" || r.Method == "dmarc")) continue;

            // SPF names the address it looked at. Without one, the results belong to the next stop down.
            int place = record.Item1.Place;
            var below = Enumerable.Reverse(Hops).Where(h => h.Source.Place > place).ToList();
            // The note can repeat the bounce address, and a sender can put any IP address in that, so leave email addresses out.
            var note = record.Item2.FirstOrDefault(r => r.Method == "spf")?.Note ?? "";
            var ip = MailRoute.FindIp(Regex.Replace(note, @"\S*@\S*", " "));
            var hop = ip == "" ? null : below.FirstOrDefault(h => h.FromIp == ip) ?? Hops.LastOrDefault(h => h.FromIp == ip);

            // Gmail writes its results below its own stop, so the next stop down isn't the one they are about
            if (hop == null && providerStops.Count > 0 && used.Contains(record.Item1) && place > providerStops.Last().Source.Place) hop = providerStops.Last();
            if (hop == null && !record.Item1.Name.EndsWith("Original", StringComparison.OrdinalIgnoreCase)) hop = below.FirstOrDefault();
            if (hop == null) continue;
            if (hop.Checks.Count > 0)
            {
                // iCloud and some others write each result in its own header, so put the provider's own together
                if (hop.ChecksConfirmed && used.Contains(record.Item1)) hop.Checks = hop.Checks.Concat(record.Item2.Where(r => !hop.Checks.Any(c => c.Method == r.Method))).ToList();
                continue;
            }
            hop.Checks = record.Item2;
            hop.ChecksConfirmed = record.Item3;
        }
    }

    // A Microsoft 365 relay can turn a fail into a pass, because later checks look at the relay. So look at the first server on its own.
    void CheckFirstStep()
    {
        var checkedStops = Hops.Where(h => h.Checks.Count > 0).ToList();
        if (checkedStops.Count > 1)
            Add(Level.Info, "Checks at each step", string.Join(", ", checkedStops.Select(h => "stop " + (Hops.IndexOf(h) + 1) + " " + StepResult(h))),
                string.Join(" ", checkedStops.Select(h => "Stop " + (Hops.IndexOf(h) + 1) + ": " + string.Join(", ", MailRoute.DescribeChecks(h)).Replace(", (", " (") + "."))
                + (filter != "" && providerStops.Last().Checks.Count > 0 ? " The last one looked at " + filter + "'s server, so a fail there is expected." : ""));
        if (relay == null) return;

        var name = fromDomain == "" ? "the From address" : fromDomain;
        const string harmless = " An office scanner, a company's own app or an email signature service can also cause this.";
        if (source.Checks.Count == 0)
        {
            Add(Level.Warn, "First server", "Never checked", "The email started at " + source.FromIp + " and then went through a Microsoft 365 relay. No check of that first server was recorded, and later results are only about the relay." + harmless);
            story = "Started at a server nobody checked, then went through a Microsoft 365 relay.";
            return;
        }
        if (ProvesFrom(source.Checks))
        {
            if (source.ChecksConfirmed) return;
            story = "Started at a server whose pass isn't confirmed, then went through a Microsoft 365 relay.";
            Add(Level.Warn, "First server", "Not confirmed", "The headers say " + source.FromIp + " passed, but your mail provider didn't confirm that. A sender can add such a result, so don't rely on it." + harmless);
            return;
        }
        var spf = source.Checks.FirstOrDefault(r => r.Method == "spf")?.Result ?? "";
        bool failed = spf == "fail" || source.Checks.Any(r => r.Method == "dmarc" && r.Result == "fail");
        bool passedLater = Hops.Skip(Hops.IndexOf(source) + 1).Any(h => h.Checks.Count > 0 && ProvesFrom(h.Checks));
        story = "Started at a server " + (spf == "fail" || spf == "softfail" ? "not allowed to send for " : "that didn't prove it can send for ") + name + ", then " + (passedLater ? "passed after" : "went through") + " a Microsoft 365 relay.";
        Add(failed ? Level.Fail : Level.Warn, "First server", (failed ? "Failed" : "Not proven") + (passedLater ? ", then passed" : ""), story + (passedLater ? " The later pass is about the relay, not about " + source.FromIp + ", so don't rely on it." : "") + harmless);
    }

    // How the results at one stop should be colored. A fail caused by the filter passing the email on says nothing.
    public Level JudgeStep(Hop hop)
    {
        if (hop.Checks.Count == 0 || (filter != "" && hop == providerStops.Last())) return Level.Info;
        var result = StepResult(hop);

        // A pass from the relay is no good sign when the first server failed or was never checked
        if (relay != null && story != "" && hop != source && (result == "pass" || ProvesFrom(hop.Checks))) return Level.Warn;
        if (hop.ChecksConfirmed && ProvesFrom(hop.Checks)) return Level.Pass;
        return result == "fail" ? Level.Fail : result == "pass" ? Level.Info : Level.Warn;
    }

    // The result that matters most at one stop
    static string StepResult(Hop hop) => (hop.Checks.FirstOrDefault(r => r.Method == "dmarc") ?? hop.Checks.FirstOrDefault(r => r.Method == "spf") ?? hop.Checks[0]).Result;

    void CheckAuthentication(List<AuthResult> results)
    {
        if (!(trusted && ProvesFrom(results)) && UseEarlierCheck(results)) return;
        Judge(results, trusted, false);
    }

    // When a filter such as Inky passes the email on, the final checks look at the filter instead of the sender.
    // ARC keeps the results from before that, so judge the sender by those.
    bool UseEarlierCheck(List<AuthResult> final)
    {
        // Start at the newest set. A filter's own check can fail for the same reason as the final one, so look past it.
        ArcSet earlier = null;
        foreach (var set in arc.Earlier)
        {
            earlier = set;
            if (ProvesFrom(set.Results) || !CheckSettings.FilterSealers.Contains(DomainList.GetOwner(set.Sealer))) break;
        }
        bool intact = earlier != null && earlier.Confirmed;
        if (filter == "" && !(intact && ProvesFrom(earlier.Results))) return false;

        // Anyone with an account at Google or Microsoft can receive a real email, change it and send it on with a trusted seal.
        // So believe saved results only when a known filter passed the email on and they are about the recipient's own mailbox.
        bool confirmed = intact && filter != "" && SavedHere(earlier);

        var passer = filter == "" ? "another mail system" : filter;
        var parts = final.Where(r => r.Method == "spf" || r.Method == "dkim" || r.Method == "dmarc").Select(r => r.Method + "=" + r.Result);
        Add(Level.Info, "Final check", string.Join(", ", parts.DefaultIfEmpty("not found")), "This looked at " + (filter == "" ? "the mail system that passed the email on" : filter + "'s server") + " instead of the original sender, so a fail here is " + (filter == "" ? "common." : "expected."));
        if (earlier == null)
        {
            Add(Level.Warn, "ARC", "Not found", passer + " passed this email on, and there is no ARC record of the check made before that. Nothing here proves who sent it. Look the email up in " + passer + "'s dashboard.");
            return true;
        }
        if (filter == "")
        {
            Add(Level.Warn, "ARC", "Passed earlier only", "This passed at " + earlier.Sealer + " before another mail system sent it on, but it failed when it reached you. Forwarding can cause that, and so can someone changing the email on the way, so nothing here proves who wrote it.");
            if (final.Any(r => r.Method == "compauth" && r.Result == "fail")) Add(Level.Fail, "Microsoft 365 check", "compauth=fail", "Microsoft's combined check says the sender isn't proven.");
        }
        else if (confirmed) Add(Level.Pass, "ARC", "pass", "Your mail provider confirmed the results saved before " + passer + " passed the email on. The rows for DMARC, SPF and DKIM use those results, recorded by " + earlier.Sealer + ".");
        else if (intact) Add(Level.Warn, "ARC", "From another mailbox", "The saved results were recorded when a different mailbox received the email, not yours. Someone there could have changed it before sending it on, so these results prove nothing.");
        else if (arc.Answer == "pass") Add(Level.Warn, "ARC", "Unknown sealer", "The saved results were sealed by a mail system that isn't on this app's trusted list. Anyone can add a seal, so these results prove nothing.");
        else Add(Level.Warn, "ARC", arc.Answer == "" ? "Not confirmed" : arc.Answer, "There are saved results from before " + passer + " passed the email on, but your mail provider did not confirm them. This can happen when " + passer + " changes the email, such as adding a banner. Compare them with " + passer + "'s dashboard.");
        Judge(earlier.Results, confirmed, true);
        return true;
    }

    // True when the results were recorded by the recipient's own mail provider or a known filter, for the recipient's domain
    bool SavedHere(ArcSet set)
    {
        if (CheckSettings.FilterSealers.Contains(DomainList.GetOwner(set.Sealer))) return true;
        var final = arc.Sets.FirstOrDefault(s => s.ByProvider);
        return providerStops.Any(h => Provider(h.By) == Provider(set.Sealer)) && (final == null || final.SentTo == "" || set.SentTo == "" || final.SentTo == set.SentTo);
    }

    // Explain SPF, DKIM and DMARC. Only results that are believed can count as a pass.
    void Judge(List<AuthResult> results, bool believed, bool saved)
    {
        AuthResult find(string method) => results.FirstOrDefault(r => r.Method == method);
        var spf = find("spf");
        var dmarc = find("dmarc");
        var compauth = find("compauth");
        string spfDomain = SpfDomain(spf);

        // An email can have several signatures. The one that matters matches the From address.
        var dkim = results.Where(r => r.Method == "dkim").OrderByDescending(r => r.Result == "pass").ThenByDescending(r => DomainList.SameOwner(Signer(r), fromDomain)).FirstOrDefault();
        string dkimDomain = Signer(dkim);

        if (results.Count == 0 && !saved)
        {
            Add(Level.Warn, "Sender verification", "No results found", "There are no SPF, DKIM or DMARC results in these headers, so nothing here proves who sent this. Check that you copied all of the headers.");
            var received = Headers.First("Received-SPF");
            if (received != null)
            {
                var word = received.Value.Split(' ')[0].ToLowerInvariant();
                Add(word == "fail" ? Level.Fail : word == "softfail" ? Level.Warn : Level.Info, "SPF", word, word.EndsWith("fail") ? "The sending server isn't on the list its domain allows." : "This alone doesn't prove the From address is real.");
            }
            return;
        }

        bool spfMatches = spf?.Result == "pass" && DomainList.SameOwner(spfDomain, fromDomain);
        bool dkimMatches = dkim?.Result == "pass" && DomainList.SameOwner(dkimDomain, fromDomain);
        bool matched = dmarc?.Result == "pass" || spfMatches || dkimMatches;
        bool overruled = compauth != null && compauth.Result != "fail";

        // After a relay, a pass can be about the relay instead of the server the email started at
        bool aboutRelay = relay != null && story != "";
        var good = believed && !aboutRelay && fromDomain != "" ? Level.Pass : Level.Info;

        // A matching pass proves the sender only when it is believed and is about the server the email started at
        bool proven = matched && good == Level.Pass;
        var claims = believed ? "" : "Not confirmed: ";

        if (!believed && !saved)
            Add(Level.Warn, "Who ran the checks", checkedBy, misplaced
                ? "These results are below the point where the email reached your mail provider, where a sender can add fake ones. Some mail servers put real ones there too. Trust them only if other emails you know are real show the same."
                : "These results don't match a server at the mail provider that received the email. A sender can add fake results, so trust them only if you recognize " + checkedBy + " as your mail provider or spam filter.");

        // DMARC is the check that ties the other two to the From address people see
        string about = dmarc == null ? "" : HeaderText.GetDomain(dmarc.Get("header.from"));
        if (about != "" && fromDomain != "" && !DomainList.SameOwner(about, fromDomain))
        {
            Add(Level.Fail, "DMARC", "Checked a different address", "The provider checked " + about + ", but the email shows " + fromDomain + ".");
            proven = matched = false;
        }
        else if (dmarc?.Result == "pass") Add(good, "DMARC", "pass", fromDomain == "" ? "A pass was recorded" + (about == "" ? "" : " for " + about) + ", but the From line can't be read, so compare it with the address your mail app shows." : aboutRelay ? "This pass was recorded after a Microsoft 365 relay, so it doesn't prove the email came from " + fromDomain + ". See the First server row." : believed ? "The email really came from " + fromDomain + ". This proves the domain, not that the person or message is honest." : "This result says the email came from " + fromDomain + ", but it isn't confirmed.");
        else if (dmarc?.Result == "fail" && overruled)
            Add(Level.Warn, "DMARC", "fail, overruled by Microsoft", "The email didn't prove it came from " + fromDomain + ", but Microsoft 365 let it through (compauth=" + compauth.Result + ", reason " + (compauth.Get("reason") == "" ? "not given" : compauth.Get("reason")) + "). This happens when mail passes through another filter first.");
        else if (dmarc?.Result == "fail")
        {
            Add(Level.Fail, "DMARC", "fail", "The email did not prove it came from " + fromDomain + ". It may be forged. Forwarding and mailing lists can also cause this.");
            proven = matched = false;
        }
        else if (matched) Add(good, "DMARC", dmarc == null ? "not checked" : dmarc.Result, "No DMARC pass was recorded, but " + (dkimMatches ? "the DKIM signature" : "SPF") + " matches " + fromDomain + (aboutRelay ? ". That was after a Microsoft 365 relay, so it proves nothing here." : believed ? ", which proves the same thing." : ". That isn't confirmed, so it proves nothing."));
        else if (dmarc == null || dmarc.Result == "none") Add(Level.Warn, "DMARC", dmarc == null ? "not checked" : "none", "Nothing ties this email to " + (fromDomain == "" ? "its From address" : fromDomain) + ". The From address could be made up.");
        else Add(Level.Warn, "DMARC", dmarc.Result, "The check couldn't finish, so the From address isn't proven.");

        // Once the From address is proven, a miss on one of these two is normal
        if (spf == null) Add(proven ? Level.Info : Level.Warn, "SPF", "not checked", "SPF checks that the sending server is allowed to send for its domain.");
        else if (spf.Result == "pass") Add(spfMatches ? good : Level.Info, "SPF", "pass", claims + (aboutRelay ? "The relay" : "The sending server") + " is allowed to send for " + (spfDomain == "" ? "its domain" : spfDomain) + "." + (spfMatches ? "" : " That isn't the From domain, so on its own it proves nothing about the From address."));
        else Add(proven ? Level.Info : spf.Result == "fail" && !overruled && !matched ? Level.Fail : Level.Warn, "SPF", spf.Result, DescribeSpf(spf.Result, spfDomain) + (proven ? " The From address is proven another way, so this is probably from forwarding or a mailing service." : matched ? " Another result says the From address is real, but nothing confirms it." : ""));

        if (dkim == null || dkim.Result == "none") Add(proven ? Level.Info : Level.Warn, "DKIM", dkim == null ? "not checked" : "none", "The email has no verified signature.");
        else if (dkim.Result == "pass") Add(dkimMatches ? good : Level.Info, "DKIM", "pass", claims + "Signed by " + (dkimDomain == "" ? "an unnamed domain" : dkimDomain) + (saved ? ", and not changed before that check." : ", and not changed since.") + (aboutRelay && dkimMatches ? " The relay may have added this signature." : "") + (dkimMatches ? "" : " That isn't the From domain, so on its own it proves nothing about the From address."));
        else Add(proven ? Level.Info : Level.Warn, "DKIM", dkim.Result, "The signature" + (dkimDomain == "" ? "" : " from " + dkimDomain) + " could not be verified" + (dkim.Note == "" ? "" : " (" + dkim.Note + ")") + ". The email was changed on the way or the signature is wrong.");

        if (compauth?.Result == "fail" && dmarc?.Result != "fail") Add(Level.Fail, "Microsoft 365 check", "compauth=fail", "Microsoft's combined check says the sender isn't proven" + (compauth.Get("reason") == "" ? "" : " (reason " + compauth.Get("reason") + ")") + ".");
    }

    static string DescribeSpf(string result, string domain)
    {
        var name = domain == "" ? "its domain" : domain;
        if (result == "fail") return "The sending server is not allowed to send for " + name + ".";
        if (result == "softfail") return "The sending server is probably not allowed to send for " + name + ".";
        if (result == "none" || result == "neutral") return "No list of allowed servers settles this for " + name + ".";
        return "The check for " + name + " couldn't finish.";
    }

    // ---------- Where replies and bounces go ----------
    void CheckReplyAddresses()
    {
        var replies = Headers.Named("Reply-To").SelectMany(h => HeaderText.ReadAddresses(h.Start)).ToList();
        var other = replies.FirstOrDefault(r => fromDomain != "" && r.Domain != "" && !DomainList.SameOwner(r.Domain, fromDomain));
        if (other != null)
        {
            Add(Level.Warn, "Reply-To", other.Address, "Replies go to a different domain than the From address. Newsletters and help desks do this, and so do scammers.");
            CheckLookalike("Reply-To", other.Domain);
        }
        else if (fromDomain != "" && replies.FirstOrDefault(r => IsOtherPerson(r.Address, fromAddress)) is MailAddress person)
            Add(Level.Warn, "Reply-To", person.Address, "Replies go to a different " + fromDomain + " address. Anyone can get one, so it may belong to someone else.");
        else if (replies.Count > 0 && replies[0].Domain != "" && fromDomain != "") Add(Level.Info, "Reply-To", replies[0].Address, "Replies go to the same domain as the From address.");

        var bounce = HeaderText.ReadAddresses(Headers.First("Return-Path")?.Start).FirstOrDefault();
        if (bounce != null && bounce.Address != "" && fromDomain != "" && !DomainList.SameOwner(bounce.Domain, fromDomain))
            Add(Level.Info, "Return-Path", bounce.Address, "Bounced mail goes to a different domain. This is normal when a company uses a mailing service.");
    }

    // ---------- What the mail provider's spam filter decided ----------
    string MicrosoftField(string name) => Regex.Match(Headers.First("X-Forefront-Antispam-Report")?.Start ?? "", @"(?:^|;)\s*" + name + ":([^;]*)").Groups[1].Value.Trim();

    void CheckProviderVerdict()
    {
        var category = MicrosoftField("CAT").ToUpperInvariant();
        var filter = MicrosoftField("SFV").ToUpperInvariant();
        if (CheckSettings.DangerCategories.TryGetValue(category, out var danger)) Add(Level.Fail, "Microsoft 365 filter", category, "Microsoft marked this email as " + danger + ".");
        else if (CheckSettings.SpamCategories.TryGetValue(category, out var spam)) Add(Level.Warn, "Microsoft 365 filter", category, "Microsoft marked this email as " + spam + ".");
        else if (filter == "BLK" || filter == "SKB") Add(Level.Warn, "Microsoft 365 filter", filter, "The sender is on a blocked senders list.");
        else if (filter == "SPM" || filter == "SKS") Add(Level.Warn, "Microsoft 365 filter", filter, "The email was marked as spam.");
        else if (filter == "SFE" || filter == "SKA" || filter == "SKI" || filter == "SKN") Add(Level.Info, "Microsoft 365 filter", filter, this.filter != "" ? "Microsoft skipped spam filtering when " + this.filter + " passed the email back, so " + this.filter + "'s verdict is the one to check." : "Spam filtering was skipped because of an allow list or a mail rule, so this email was not fully checked.");
        else if (filter == "NSPM") Add(Level.Info, "Microsoft 365 filter", filter, "Microsoft did not mark this email as spam.");

        var flag = Headers.First("X-Spam-Flag")?.Value ?? "";
        var status = Headers.First("X-Spam-Status")?.Value ?? "";
        if (flag.StartsWith("YES", StringComparison.OrdinalIgnoreCase) || status.StartsWith("Yes", StringComparison.OrdinalIgnoreCase))
            Add(Level.Warn, "Spam filter", "Marked as spam", "A spam filter on the way flagged this email." + Score(status));
        else if (status != "") Add(Level.Info, "Spam filter", "Not marked as spam", "A sender can add this header too, so don't rely on it." + Score(status));
    }

    static string Score(string status)
    {
        var score = Regex.Match(status, @"score=(-?[0-9.]+)");
        return score.Success ? " Score: " + score.Groups[1].Value + "." : "";
    }

    // ---------- The route and the dates ----------
    // Say what part each stop played. Stops older than the provider's first one are only the sender's claims.
    void LabelStops()
    {
        if (Hops.Count == 0) return;
        source = MailRoute.FindSource(Hops, providerStops, filter);
        if (source != null) source.IsOrigin = source.FromIp != "";
        int sourceAt = Hops.IndexOf(source), entryAt = Hops.Count - providerStops.Count;
        var provider = Provider(providerStops.Last().By);
        const string shared = "Microsoft 365 relay, shared, don't block";
        for (int i = 0; i < Hops.Count; i++)
        {
            var hop = Hops[i];
            bool microsoft = MailRoute.IsMicrosoftRelay(hop.FromIp), inside = Provider(hop.By) == provider || Provider(hop.By) == "outlook.com";
            hop.CanBeFake = i < sourceAt || (i < entryAt - 1 && !inside);
            if (hop.CanBeFake) hop.Role = "Claimed by the sender, can be fake";
            else if (filter != "" && i == entryAt) hop.Role = filter + " passed it back. Your filter, don't block";
            else if (filter != "" && i == entryAt - 1 && Provider(hop.By) != provider) hop.Role = "Handed to " + filter + (microsoft ? " by a " + shared : "");
            else if (microsoft && i <= entryAt)
            {
                hop.Role = shared;
                if (relay == null && i > sourceAt && sourceAt >= 0 && !MailRoute.IsMicrosoftRelay(source.FromIp)) relay = hop;
            }
            else if (i == sourceAt) hop.Role = hop.IsOrigin ? "Likely true source" : "Arrived at the mail provider";
            else hop.Role = i < entryAt && Provider(hop.By) == "outlook.com" ? "Inside Microsoft 365" : "Inside the mail provider";
        }
    }

    // Every IP address in the headers that says something about the route, in the order the email met them
    public List<string> FindAddresses()
    {
        var found = Hops.Select(h => h.FromIp).ToList();
        found.Add(Headers.First("X-Originating-IP")?.Start.Trim('[', ']', ' ') ?? "");
        return found.Where(ip => System.Net.IPAddress.TryParse(ip, out _) && (ip.Contains(".") || ip.Contains(":"))).Select(ip => System.Net.IPAddress.Parse(ip).ToString()).Distinct().ToList();
    }

    // Addresses worth looking up, the likely true source first. Ones the sender could have made up are left out,
    // because looking up an address the sender controls could tell them the email was checked.
    public List<string> FindLookups() => Hops.Where(h => !h.CanBeFake && h.FromInternet).OrderByDescending(h => h.IsOrigin).Select(h => h.FromIp).Distinct().Take(LookupSettings.MostAddresses).ToList();

    public string DescribeAddress(string ip)
    {
        var roles = Hops.Where(h => h.FromIp == ip).Select(h => h.Role).Distinct().ToList();
        return roles.Count == 0 ? "The sender's computer, can be fake" : string.Join("; ", roles);
    }

    // One line about where the email started, with the lookup's answers once they are in
    public string DescribeSource(Dictionary<string, IpInfo> known)
    {
        if (source == null || source.FromIp == "") return Hops.Count == 0 ? "no route in these headers" : "not shown, the trail starts inside " + (filter != "" || Provider(providerStops.Last().By) == "outlook.com" ? "Microsoft 365" : "the mail provider");
        var place = source.FromIp;
        if (MailRoute.IsMicrosoftRelay(source.FromIp)) return place + ", a Microsoft 365 relay many senders share. Don't block it.";
        if (!known.TryGetValue(source.FromIp, out var info)) return place + (source.From == source.FromIp ? "" : ", " + source.From) + (source.FromInternet ? ". Click Look up IPs for its country and owner." : ", a private address");
        var facts = new[] { info.Location, info.ServerName != "" ? info.ServerName : source.From == source.FromIp ? "" : source.From, info.Owner };
        return string.Join(", ", new[] { place }.Concat(facts.Where(f => f != "")));
    }

    // Point out programs that send email. Honest shops and alerts use them too.
    void CheckScriptSigns()
    {
        var signs = new List<string>();
        if (Headers.Named("Content-Type").Any(h => Regex.IsMatch(h.Start, @"boundary\s*=\s*""?-*" + CheckSettings.NodemailerBoundary))) signs.Add("Nodemailer's " + CheckSettings.NodemailerBoundary + " boundary");
        bool local = source != null && source.Mismatch && !source.SignedIn && System.Net.IPAddress.IsLoopback(System.Net.IPAddress.Parse(source.ClaimedIp));
        if (local) signs.Add("[" + source.ClaimedIp + "] greeting");
        foreach (var header in Headers.Named("X-Mailer").Concat(Headers.Named("User-Agent")))
            if (CheckSettings.ScriptNames.Any(n => header.Start.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)) signs.Add(header.Name + ": " + (header.Value.Length > 60 ? header.Value.Substring(0, 60) : header.Value));
        if (signs.Count == 0) return;
        Add(local || Findings.Any(f => f.Level == Level.Fail) ? Level.Warn : Level.Info, "Sent by a script", string.Join(", ", signs),
            "A program probably sent this, not a person using a mail app. That is normal for receipts and alerts. It is a bad sign when the email reads like a person wrote it to you.");
    }

    void CheckRoute()
    {
        if (Hops.Count == 0) Add(Level.Warn, "Delivery path", "Missing", "There are no Received headers, so the route can't be shown. This is normal for a draft or a sent copy. Otherwise, some headers weren't copied.");
        else
        {
            if (source == null) Add(Level.Info, "Likely true source", "Not shown", "The trail starts inside the mail system. It may have been written by someone with an account there.");
            else if (MailRoute.IsMicrosoftRelay(source.FromIp)) Add(Level.Info, "Likely true source", "Microsoft 365", "The trail stops at " + source.FromIp + ", a relay that many Microsoft 365 customers share. The sender probably used a Microsoft 365 account. Don't block this address.");
            else if (source.FromIp != "" || source.From != "") Add(Level.Info, "Likely true source", (source.From + (source.FromIp == "" || source.FromIp == source.From ? "" : " [" + source.FromIp + "]")).Trim(), "Recorded by " + (source.By == "" ? "the mail provider" : source.By) + (source == providerStops.Last() ? "" : " before the email was passed on") + ". Any earlier stops are only what the sender claims.");
            if (source != null && source.Mismatch)
                Add(source.SignedIn ? Level.Info : Level.Warn, "Server greeting", "Doesn't match", "The sending server called itself " + source.ClaimedIp + ", but the receiving server saw " + source.FromIp + ". " + (source.SignedIn ? "This is normal for a mail app at home or at work." : "Trust the second one. A properly set up mail server gives its own name."));
        }

        if (filter != "") Add(Level.Info, "Mail filter", filter, "This filter checked the email and passed it on from " + providerStops.Last().FromIp + ", which is one of its known servers. Don't block it.");

        var origin = Headers.First("X-Originating-IP")?.Value.Trim('[', ']', ' ') ?? "";
        if (origin != "") Add(Level.Info, "Sender's computer", origin, "The IP address the sender's mail service recorded. A sender can fake this.");

        // Compare the date typed into the email with when the servers saw it
        var date = Headers.First("Date");
        var sent = HeaderText.ReadDate(date?.Start);
        var seen = providerStops.Select(h => h.Time).LastOrDefault(t => t != null);
        if (date == null) Add(Level.Warn, "Date", "Missing", "Real mail apps always add a date. Check that you copied all of the headers.");
        else if (sent == null) Add(Level.Warn, "Date", "Not readable", "The date is not written in the standard way. The email says: " + date.Start);
        else if (seen != null && (seen.Value - sent.Value).Duration() > CheckSettings.DateGap)
            Add(Level.Warn, "Date", MailRoute.DescribeDelay((seen.Value - sent.Value).Duration()) + " off", "The email says " + MailRoute.DescribeTime(sent) + ", but it arrived " + MailRoute.DescribeTime(seen) + ". The date may be wrong or fake, or delivery was delayed.");

        if (Headers.First("Message-ID") == null) Add(Level.Warn, "Message-ID", "Missing", "Almost every real email has one. Check that you copied all of the headers.");

        var slow = Hops.Where(h => h.Delay > CheckSettings.SlowStop).OrderByDescending(h => h.Delay).FirstOrDefault();
        if (slow != null) Add(Level.Info, "Slowest stop", MailRoute.DescribeDelay(slow.Delay), "The email waited this long before " + (slow.By == "" ? "the next server" : slow.By) + " took it.");
    }

    // ---------- What the IP lookup adds ----------
    public void AddLookups(Dictionary<string, IpInfo> known)
    {
        Findings.RemoveAll(f => f.FromLookup);
        int before = Findings.Count;
        var origin = Hops.FirstOrDefault(h => h.IsOrigin);
        IpInfo info = null;
        if (origin != null) known.TryGetValue(origin.FromIp, out info);
        if (info != null && info.Location != "")
            Add(Level.Info, "Sent from", info.Location, "Where the likely true source, " + info.Ip + ", appears to be." + (info.ServerName == "" ? "" : " Its name is " + info.ServerName + ".") + (info.Owner == "" ? "" : " It belongs to " + info.Owner + ".") + " This is the server's place, not always the person's.");
        if (info != null && info.ListedOn.Count > 0)
            Add(Level.Warn, "Blocklists", "Listed on " + info.ListedOn.Count, "The likely true source is on these lists that mail systems use to block senders: " + string.Join(", ", info.ListedOn) + ".");

        // Name each country once in a row, starting where the email really entered
        var countries = new List<string>();
        foreach (var hop in Hops.Skip(origin == null ? 0 : Hops.IndexOf(origin)))
            if (known.TryGetValue(hop.FromIp, out var stop) && stop.Country != "" && countries.LastOrDefault() != stop.Country) countries.Add(stop.Country);
        if (countries.Count > 1) Add(Level.Info, "Countries on the way", string.Join(" > ", countries), "The order the email moved between servers, starting at the likely true source.");
        for (int i = before; i < Findings.Count; i++) Findings[i].FromLookup = true;
        Findings = Findings.OrderBy(f => f.Level).ToList();
        Decide();
    }

    // ---------- The answer ----------
    // Why the email got its verdict, in one sentence
    string story = "";

    static string FirstSentence(string text) => Regex.Match(text, @"^.*?[.](?=\s|$)").Value;

    void Decide()
    {
        Verdict = Findings.Any(f => f.Level == Level.Fail) ? Level.Fail : Findings.Any(f => f.Level == Level.Warn) ? Level.Warn : Level.Pass;
        int count = Findings.Count(f => f.Level == Verdict);
        if (Verdict == Level.Fail)
        {
            Headline = "[FAIL] Don't trust this email yet. " + count + (count == 1 ? " check" : " checks") + " failed.";
            NextStep = "Don't click links, open attachments or reply. Contact the sender another way, such as a phone number you already have.";
        }
        else if (Verdict == Level.Warn)
        {
            Headline = "[WARN] Look closer. " + count + (count == 1 ? " thing needs" : " things need") + " a second look.";
            NextStep = "Read the orange rows under \"What we found\" before you trust this email.";
        }
        else
        {
            Headline = "[PASS] The sender address is real: " + fromDomain;
            NextStep = "Make sure " + fromDomain + " is the domain you expect. Scammers can pass these checks with a domain they own.";
        }
        var top = Findings.FirstOrDefault(f => f.Level == Verdict);
        Why = story != "" && Findings.Any(f => f.Check == "First server" && f.Level == Verdict) ? story
            : Verdict == Level.Pass && filter != "" ? "Passed when it first arrived. Any later fail came from " + filter + " passing it on, which is expected."
            : Verdict == Level.Pass ? "The checks tie this email to " + fromDomain + "."
            : top.Check + ": " + FirstSentence(top.Meaning);
    }
}
