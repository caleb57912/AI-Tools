using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

// Builds the plain text report from the sections that are ticked
static class Report
{
    public static string Build(SenderCheck check, string appName, bool findings, bool route, bool addresses, bool allHeaders, bool redact, Dictionary<string, IpInfo> known)
    {
        var redactor = redact ? new Redactor(check) : null;
        var text = new StringBuilder();
        text.AppendLine(appName + " report");
        text.AppendLine("Made: " + MailRoute.DescribeTime(DateTimeOffset.Now));
        text.AppendLine();
        if (redact) text.AppendLine("Private details hidden: recipients, tenant IDs and message IDs. Names written in the subject can remain, so read this before you share it.").AppendLine();
        text.AppendLine("From: " + check.FromText);
        text.AppendLine("Subject: " + (redact ? Redactor.Shorten(check.Subject) : check.Subject));
        text.AppendLine("RESULT: " + check.Headline);
        text.AppendLine("WHY: " + check.Why);
        text.AppendLine("LIKELY TRUE SOURCE: " + check.DescribeSource(known).Replace(". Click Look up IPs for its country and owner.", ""));
        text.AppendLine("NEXT STEP: " + check.NextStep.Replace("orange rows under \"What we found\"", "WARN lines"));
        if (findings)
        {
            AddTitle(text, "What we found");
            foreach (var f in check.Findings) text.AppendLine("[" + f.Level.ToString().ToUpperInvariant() + "] " + f.Check + ": " + f.Result).AppendLine("    " + f.Meaning);
        }
        if (route)
        {
            AddTitle(text, "Delivery path, oldest first");
            if (check.Hops.Count == 0) text.AppendLine("No Received headers.");
            for (int i = 0; i < check.Hops.Count; i++)
            {
                var hop = check.Hops[i];
                text.AppendLine((i + 1) + ". " + (hop.Time == null ? "No time" : MailRoute.DescribeTime(hop.Time)) + (hop.Delay == null ? "" : " (waited " + MailRoute.DescribeDelay(hop.Delay) + ")"));
                text.AppendLine("    From: " + (hop.From == "" ? "not stated" : hop.From) + (hop.FromIp == "" || hop.FromIp == hop.From ? "" : " [" + hop.FromIp + "]"));
                if (hop.Mismatch) text.AppendLine("    DOESN'T MATCH: it called itself " + hop.ClaimedIp);
                if (known.TryGetValue(hop.FromIp, out var info) && info.Location != "") text.AppendLine("    Location: " + info.Location + (info.Owner == "" ? "" : ", " + info.Owner));
                text.AppendLine("    To: " + (hop.By == "" ? "not stated" : hop.By));
                if (hop.Checks.Count > 0) text.AppendLine("    Checks: " + string.Join(", ", MailRoute.DescribeChecks(hop)).Replace(", (", " ("));
                text.AppendLine("    Details: " + hop.Role + ", " + MailRoute.DescribeHandover(hop) + (hop.Id == "" ? "" : ", ID " + hop.Id));
            }
        }
        if (addresses)
        {
            AddTitle(text, "IP details");
            foreach (var ip in check.FindAddresses())
            {
                text.AppendLine(ip + " (" + check.DescribeAddress(ip) + ")");
                if (!MailRoute.IsPublic(ip)) text.AppendLine("    Private address inside a network, so it can't be looked up");
                else if (!known.TryGetValue(ip, out var info)) text.AppendLine("    Not looked up" + (check.FindLookups().Contains(ip) ? "" : ". The sender could have made it up, or the list is too long"));
                else
                {
                    if (info.Location != "") text.AppendLine("    Location: " + info.Location);
                    foreach (var line in MailRoute.DescribeOwner(info)) text.AppendLine("    " + line);
                    if (info.NameOrNone != "") text.AppendLine("    Server name: " + info.NameOrNone);
                    if (info.Abuse != "") text.AppendLine("    Report abuse to: " + info.Abuse);
                    if (info.ListsAsked) text.AppendLine("    Blocklists: " + MailRoute.DescribeBlocklists(info));
                    if (info.Failed.Count > 0) text.AppendLine("    Could not get: " + string.Join(", ", info.Failed));
                }
            }
            if (known.Count > 0) text.AppendLine(LookupSettings.Credit);
        }
        if (allHeaders)
        {
            AddTitle(text, "All headers");
            foreach (var header in check.Headers.All) text.AppendLine(header.Name + ": " + (redact ? redactor.ShowHeader(header) : header.Raw));
        }

        // Excel starts a new cell at each tab and runs one that starts with = as a formula, and the sender may have written it
        var report = text.ToString().Replace('\t', ' ');
        return redact ? redactor.Clean(report) : report;
    }

    static void AddTitle(StringBuilder text, string title) => text.AppendLine().AppendLine(title).AppendLine(new string('-', title.Length));
}
