using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// One numbered set of ARC headers. A mail system adds a set to record what it saw before it changed or passed on the email.
class ArcSet
{
    public int Number;
    public string Sealer = "";
    public bool ByProvider;

    // The recipient's domain, which Microsoft 365 records
    public string SentTo = "";
    public Header Source;

    // True when the provider vouched for the record and every mail system since this set is trusted
    public bool Confirmed;
    public List<AuthResult> Results = new List<AuthResult>();
}

// Reads the ARC sets. The app is offline and can't check the seals itself, so it relies on what the recipient's mail provider reported.
class ArcRecord
{
    public List<ArcSet> Sets;

    // The highest number whose set is missing, repeated or unreadable. Nothing older than it can be believed.
    int gap;

    // Sets from before the recipient's mail provider received the email, newest first
    public List<ArcSet> Earlier = new List<ArcSet>();

    // The provider's own answer for the whole record: pass, fail, none, or empty if it didn't say
    public string Answer = "";

    public static ArcRecord Read(EmailHeaders headers, Func<Header, bool> addedByProvider, Func<string, bool> isProvider)
    {
        var record = new ArcRecord();
        var results = headers.Named("ARC-Authentication-Results").ToLookup(ReadNumber);
        var seals = headers.Named("ARC-Seal").ToLookup(ReadNumber);
        var sets = new List<ArcSet>();
        foreach (int number in results.Select(g => g.Key).Where(n => n > 0).OrderByDescending(n => n))
        {
            // Two sets with one number, or a set without a seal, can't be read
            if (results[number].Count() != 1 || seals[number].Count() != 1) continue;
            var result = results[number].First();
            var seal = seals[number].First();
            var sealer = ReadTag(seal, "d").ToLowerInvariant();
            sets.Add(new ArcSet
            {
                Number = number, Sealer = sealer, Source = result, Results = SenderCheck.ReadResultList(result.Start),
                ByProvider = addedByProvider(result) && addedByProvider(seal) && isProvider(sealer),
                SentTo = Regex.Match(result.Start, @"\bsmtp\.rcpttodomain=([A-Za-z0-9.-]+)", RegexOptions.IgnoreCase).Groups[1].Value.Trim('.').ToLowerInvariant()
            });
        }

        // The provider's set is the newest one, and it says whether the sets before it were intact
        var newest = sets.FirstOrDefault();
        if (newest != null && newest.ByProvider)
        {
            var answer = newest.Results.FirstOrDefault(r => r.Method == "arc");
            record.Answer = answer != null ? answer.Result : ReadTag(seals[newest.Number].First(), "cv").ToLowerInvariant();
        }
        // The set that can't be read may be the one a scammer added, so it must not be skipped quietly
        var numbers = results.Concat(seals).Select(g => g.Key).ToList();
        int highest = numbers.DefaultIfEmpty(0).Max();
        record.gap = numbers.Contains(0) ? int.MaxValue : Enumerable.Range(1, highest).Where(n => results[n].Count() != 1 || seals[n].Count() != 1).DefaultIfEmpty(0).Max();
        record.Sets = sets;
        record.Earlier = sets.Where(s => !s.ByProvider).ToList();
        return record;
    }

    // Decide which sets can be believed, starting at the newest
    public void Confirm(Func<string, bool> isTrusted)
    {
        bool known = Answer == "pass";
        foreach (var set in Sets)
        {
            if (!set.ByProvider) known = known && set.Number > gap && isTrusted(set.Sealer);
            set.Confirmed = set.ByProvider || known;
        }
    }

    static int ReadNumber(Header header)
    {
        var match = Regex.Match(header.Start, @"(?:^|;)\s*i\s*=\s*([0-9]{1,2})\s*(?:;|$)");
        return match.Success ? int.Parse(match.Groups[1].Value) : 0;
    }

    static string ReadTag(Header header, string tag) => Regex.Match(header.Start, @"(?:^|;)\s*" + tag + @"\s*=\s*([^;\s]+)").Groups[1].Value;
}
