using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// Hides recipients, tenant IDs and message IDs in a report, and keeps the evidence about the sender
class Redactor
{
    // ===================== VARIABLES =====================
    // Only these headers are shown in a redacted report. Any other header may hold private data in a form this app can't read.
    static readonly string[] ShownHeaders =
    {
        "Received", "X-Received", "Authentication-Results", "Authentication-Results-Original", "ARC-Authentication-Results", "Received-SPF",
        "From", "Sender", "Reply-To", "Return-Path", "Subject", "Date", "MIME-Version", "Content-Type",
        "X-Mailer", "User-Agent", "X-Originating-IP", "X-Forefront-Antispam-Report", "X-Spam-Flag", "X-Spam-Status"
    };
    static readonly string[] RecipientHeaders =
    {
        "To", "Cc", "Bcc", "Delivered-To", "X-Original-To", "X-Delivered-To", "Envelope-To", "X-Envelope-To", "Apparently-To", "X-Apparently-To", "X-Rcpt-To", "X-Forwarded-To", "X-Forwarded-For",
        "Resent-To", "Resent-Cc", "X-MS-Exchange-Organization-OriginalEnvelopeRecipients"
    };
    // Server IDs this short identify nothing, and hiding one such as "1" would hide every 1 in the report
    const int ShortId = 5;

    // Longer text is cut in a redacted report, because searching a giant fake subject would freeze the app
    const int LongestText = 8000;
    // =====================================================

    // Text to hide and what to show instead
    readonly List<Tuple<Regex, string>> rules = new List<Tuple<Regex, string>>();

    public Redactor(SenderCheck check)
    {
        var headers = check.Headers;
        var people = RecipientHeaders.SelectMany(headers.Named).SelectMany(h => HeaderText.ReadAddresses(h.Raw)).ToList();
        var addresses = people.Select(p => p.Address).Concat(check.Hops.Select(h => h.For)).Where(a => a.Contains("@")).ToList();

        // Microsoft 365 often records only the domain that received the email
        var receivedAt = headers.All.SelectMany(h => Regex.Matches(h.Start, @"smtp\.rcpttodomain=([A-Za-z0-9.-]+)", RegexOptions.IgnoreCase).Cast<Match>()).Select(m => m.Groups[1].Value.Trim('.')).ToList();
        var domains = addresses.Select(HeaderText.GetDomain).Concat(receivedAt)
            .Where(d => d.Contains(".")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // To and Cc are written by the sender. These are written on delivery, so they show who really got the email.
        var delivered = RecipientHeaders.Where(n => !Regex.IsMatch(n, "^(Resent-)?(To|Cc|Bcc)$|^Apparently-To$")).SelectMany(headers.Named).SelectMany(h => HeaderText.ReadAddresses(h.Raw)).Select(p => p.Address)
            .Concat(check.Hops.Select(h => h.For)).ToList();

        // Scammers often put their own address in To and hide the real recipient, so keep the sender's address when someone else received it
        var sender = HeaderText.ReadAddresses(headers.First("From")?.Start).FirstOrDefault();
        if (sender != null && !delivered.Contains(sender.Address, StringComparer.OrdinalIgnoreCase) && !receivedAt.Any(d => DomainList.SameOwner(d, sender.Domain)) && domains.Any(d => !DomainList.SameOwner(d, sender.Domain)))
        {
            addresses.RemoveAll(a => a.Equals(sender.Address, StringComparison.OrdinalIgnoreCase));
            people.RemoveAll(p => p.Address.Equals(sender.Address, StringComparison.OrdinalIgnoreCase));
            if (!addresses.Any(a => DomainList.SameOwner(HeaderText.GetDomain(a), sender.Domain))) domains.RemoveAll(d => DomainList.SameOwner(d, sender.Domain));
        }

        // Hide IDs first, because some contain a recipient's domain
        foreach (var header in new[] { "Message-ID", "In-Reply-To", "References", "X-Google-Original-Message-ID", "Resent-Message-ID" }.SelectMany(headers.Named))
            foreach (Match id in Regex.Matches(header.Start, @"[^\s<>]+@[^\s<>]+")) Hide(Regex.Escape(id.Value), "[message ID]");
        foreach (var hop in check.Hops.Where(h => h.Id.Length > ShortId && !Regex.IsMatch(h.Id, @"^[0-9]+(\.[0-9]+)+$"))) Hide(Edge(hop.Id), "[server ID]");
        Hide(@"\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b", "[ID]");

        // Gmail's automatic forwarding writes the owner's address as sam+caf_=lee=example.com@gmail.com
        Hide(@"[^\s<>@]{1,320}\+caf_=[^\s<>@]{0,320}@[A-Za-z0-9.-]+", "[recipient]");

        foreach (var address in addresses.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(a => a.Length))
        {
            // Extra text after a plus sign still reaches the same person
            int at = address.LastIndexOf('@');
            var person = address.Substring(0, at).Split('+')[0];
            if (person != "") Hide(@"(?<![A-Za-z0-9])" + Regex.Escape(person) + @"(\+[^\s<>@]{0,320})?" + Regex.Escape(address.Substring(at)) + @"(?![A-Za-z0-9])", "[recipient]");
            Hide(Edge(address), "[recipient]");

            // Mailing services put the recipient in the bounce address as sam=example.com
            if (person != "") Hide(@"(?<![A-Za-z0-9])" + Regex.Escape(person) + @"(\+[^\s<>@=]{0,320})?=" + Regex.Escape(address.Substring(at + 1)) + @"(?![A-Za-z0-9])", "[recipient]");
            Hide(Edge(address.Replace('@', '=')), "[recipient]");
        }

        // Mailing lists write the recipient into the bounce address, as in list+sam=example.com@lists.example.org, even when no other header names them.
        // This comes after the known addresses, because it stops at a plus sign and would leave the name in front of it.
        // Labels such as smtp.mailfrom= look alike, and what follows those is the sender.
        Hide(@"(?<![^\s<>@=+])(?!(?:smtp|header|policy)\.[a-z]+=|envelope-from=)[^\s<>@=+]{1,320}=(?=[A-Za-z0-9.-]{1,255}@)[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+(?=@)", "[recipient]");

        // When only the domain is known, the full address can still be in the subject or a name, so hide everyone there
        foreach (var domain in receivedAt.Where(d => d.Contains(".") && domains.Contains(d, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase))
            Hide(@"(?<![^\s<>@""'(=:;,\[])[^\s<>@""'(=:;,\[]{1,320}@" + Regex.Escape(domain) + @"(?![A-Za-z0-9])", "[someone at recipient domain]");

        // Tenant names come after whole addresses, or the part before the @ would stay
        Hide(@"\b[A-Za-z0-9-]+\.(?:mail\.)?onmicrosoft\.com\b", "[tenant]");
        foreach (var name in people.Select(p => p.Name).Where(n => n.Length > 2 && !n.Contains("@")).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length)) Hide(NamePattern(name), "[recipient name]");

        // Keep domains like outlook.com and gmail.com, which say nothing about one person and name the mail servers too
        foreach (var domain in domains.Where(d => !CheckSettings.SameProvider.Any(f => f.Contains(DomainList.GetOwner(d)))).OrderByDescending(d => d.Length))
        {
            Hide(Edge(domain), "[recipient domain]");
            Hide(Edge(domain.Replace('.', '-')), "[recipient domain]");
        }
    }

    // Match only whole names, so hiding "Sam" leaves "same" alone
    static string Edge(string text) => @"(?<![A-Za-z0-9])" + Regex.Escape(text) + @"(?![A-Za-z0-9])";

    // A name can match part of the sender's address, a server name or the report's own labels such as [INFO], which must stay
    static string NamePattern(string name) => (Regex.IsMatch(name, "^(PASS|WARN|FAIL|INFO)$", RegexOptions.IgnoreCase) ? @"(?<!\[)" : "")
        + "(?=" + Regex.Escape(name) + @")(?<![A-Za-z0-9]\.)(?<!@[^\s<>]{0,320})" + Edge(name) + @"(?!\.[A-Za-z0-9])(?![^\s<>]{0,320}@)";

    void Hide(string pattern, string label) => rules.Add(Tuple.Create(new Regex(pattern, RegexOptions.IgnoreCase), label));

    public string Clean(string text)
    {
        foreach (var rule in rules) text = rule.Item1.Replace(text, rule.Item2.Replace("$", "$$"));
        return text;
    }

    public static string Shorten(string text) => text.Length <= LongestText ? text : text.Substring(0, LongestText) + "... (cut, " + text.Length + " letters long)";

    public string ShowHeader(Header header)
    {
        if (RecipientHeaders.Contains(header.Name, StringComparer.OrdinalIgnoreCase)) return "[recipient]";
        return ShownHeaders.Contains(header.Name, StringComparer.OrdinalIgnoreCase) ? Shorten(header.Value) : "[hidden]";
    }
}
