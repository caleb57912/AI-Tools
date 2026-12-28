using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;

// Finds the part of a domain that its owner registered, so mail.example.co.uk belongs to example.co.uk and not co.uk.
// Uses the built-in copy of the Public Suffix List, the same list mail systems use.
static class DomainList
{
    static readonly HashSet<string> Endings = Load();

    static HashSet<string> Load()
    {
        using (var packed = typeof(DomainList).Assembly.GetManifestResourceStream("domain-endings.txt.gz"))
        using (var reader = new StreamReader(new GZipStream(packed, CompressionMode.Decompress)))
            return new HashSet<string>(reader.ReadToEnd().Split('\n').Where(l => l != "" && l[0] != '#'), StringComparer.Ordinal);
    }

    public static string GetOwner(string domain)
    {
        domain = HeaderText.ToAscii((domain ?? "").Trim().TrimEnd('.'));
        var parts = domain.Split('.');
        if (parts.Length < 2 || IPAddress.TryParse(domain.Trim('[', ']'), out _)) return domain;

        // Find the longest matching ending. "!" marks an exception and "*." matches any one name.
        int endingStart = parts.Length - 1;
        for (int i = 0; i < parts.Length; i++)
        {
            var rest = string.Join(".", parts.Skip(i));
            if (Endings.Contains("!" + rest)) { endingStart = i + 1; break; }
            if (Endings.Contains(rest) || Endings.Contains("*." + string.Join(".", parts.Skip(i + 1)))) { endingStart = i; break; }
        }
        return string.Join(".", parts.Skip(Math.Max(0, endingStart - 1)));
    }

    public static bool SameOwner(string a, string b) => !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && GetOwner(a) == GetOwner(b);
}
