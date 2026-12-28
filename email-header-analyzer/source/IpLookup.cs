using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// ===================== VARIABLES =====================
static class LookupSettings
{
    // RIPEstat is run by RIPE NCC, the registry for Europe's IP addresses. It needs no account and allows 8 requests at once.
    // Terms: www.ripe.net/about-us/legal/ripestat-service-terms-and-conditions
    public const string Address = "https://stat.ripe.net/data/{0}/data.json?resource={1}&sourceapp=email-header-analyzer";
    public const string Credit = "IP data from RIPEstat (RIPE NCC). Locations are estimates from MaxMind GeoLite.";
    public const int AtOnce = 5;

    // The most addresses one click looks up, so an email stuffed with them can't start thousands of requests
    public const int MostAddresses = 20;
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    // Blocklists answer slowly, so ask again until they finish
    public static readonly TimeSpan BlocklistWait = TimeSpan.FromSeconds(6);
    public const int BlocklistTries = 12;
}
// =====================================================

// What is known about one IP address
class IpInfo
{
    public string Ip;
    public string City = "", Country = "", Owner = "", Network = "", Range = "", Registry = "", RegisteredIn = "", Since = "", ServerName = "", Abuse = "";
    public List<string> ListedOn = new List<string>();
    public int ListsChecked, ListsFailed;
    public bool ListsAsked, ListsDone, NameAsked;
    public readonly List<string> Failed = new List<string>();

    // For the IP details. Elsewhere a server without a name is left out.
    public string NameOrNone => ServerName == "" && NameAsked ? "none" : ServerName;
    public string Location => City == "" ? Country : City + ", " + Country;
}

// Asks RIPEstat about public IP addresses. Runs only when the button is clicked, and sends nothing but the address itself.
class IpLookup
{
    readonly Func<string, CancellationToken, Task<string>> fetch;
    readonly SemaphoreSlim turns = new SemaphoreSlim(LookupSettings.AtOnce);
    static HttpClient client;

    // Tests pass in their own answers instead of using the internet
    public IpLookup(Func<string, CancellationToken, Task<string>> fetch = null) => this.fetch = fetch ?? Download;

    static async Task<string> Download(string address, CancellationToken stop)
    {
        if (client == null)
        {
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, LookupSettings.AtOnce);
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = LookupSettings.Limit, MaxResponseContentBufferSize = 2000000 };
        }
        using (var answer = await client.GetAsync(address, stop))
        {
            answer.EnsureSuccessStatusCode();
            return await answer.Content.ReadAsStringAsync();
        }
    }

    // Look up everything about one address. Each part can fail without losing the others.
    public async Task Look(IpInfo info, bool blocklists, Action changed, CancellationToken stop)
    {
        if (!MailRoute.IsPublic(info.Ip)) return;
        var parts = new List<Task>
        {
            Ask(info, "maxmind-geo-lite", "location", ReadLocation, changed, stop),
            Ask(info, "prefix-overview", "network", ReadNetwork, changed, stop),
            Ask(info, "whois", "owner", ReadWhois, changed, stop),
            Ask(info, "reverse-dns-ip", "server name", ReadServerName, changed, stop),
            Ask(info, "abuse-contact-finder", "abuse contact", ReadAbuse, changed, stop)
        };
        if (blocklists) parts.Add(AskBlocklists(info, changed, stop));
        await Task.WhenAll(parts);
    }

    async Task Ask(IpInfo info, string call, string part, Action<IpInfo, IDictionary<string, object>> read, Action changed, CancellationToken stop)
    {
        // Stopping early must not look like an answer, so note the part as missing until it arrives
        try { await turns.WaitAsync(stop); }
        catch (OperationCanceledException) { AddFailed(info, part); throw; }
        try
        {
            var text = await fetch(string.Format(LookupSettings.Address, call, Uri.EscapeDataString(info.Ip)), stop);
            var answer = new JavaScriptSerializer().DeserializeObject(text) as IDictionary<string, object>;
            if (Text(answer, "status") != "ok" || !(Get(answer, "data") is IDictionary<string, object> data)) throw new FormatException();
            read(info, data);
            info.Failed.Remove(part);
        }
        catch (Exception error) when (!stop.IsCancellationRequested && (error is HttpRequestException || error is OperationCanceledException || error is ArgumentException || error is FormatException || error is InvalidOperationException))
        {
            AddFailed(info, part);
        }
        catch (Exception) when (stop.IsCancellationRequested) { AddFailed(info, part); throw new OperationCanceledException(stop); }
        finally { turns.Release(); }
        stop.ThrowIfCancellationRequested();
        changed();
    }

    async Task AskBlocklists(IpInfo info, Action changed, CancellationToken stop)
    {
        // When asking again, the finished answer from last time stays until there is a new one
        var before = info.ListsDone ? Tuple.Create(info.ListedOn, info.ListsChecked, info.ListsFailed) : null;
        info.ListsAsked = true;
        info.ListsDone = false;
        try { await WaitForBlocklists(info, changed, stop); }
        finally
        {
            if (!info.ListsDone && before != null)
            {
                info.ListedOn = before.Item1;
                info.ListsChecked = before.Item2;
                info.ListsFailed = before.Item3;
                info.ListsDone = true;
            }
        }
        changed();
    }

    async Task WaitForBlocklists(IpInfo info, Action changed, CancellationToken stop)
    {
        // Wait while RIPEstat is still working, but give up soon when it can't be reached
        int failures = 0;
        for (int i = 0; i < LookupSettings.BlocklistTries && !info.ListsDone && failures < 2; i++)
        {
            if (i > 0)
                try { await Task.Delay(LookupSettings.BlocklistWait, stop); }
                catch (OperationCanceledException) { AddFailed(info, "blocklists"); throw; }
            await Ask(info, "dns-blocklists", "blocklists", ReadBlocklists, changed, stop);
            failures = info.Failed.Contains("blocklists") ? failures + 1 : 0;
        }
        if (!info.ListsDone) AddFailed(info, "blocklists");
    }

    static void AddFailed(IpInfo info, string part) { if (!info.Failed.Contains(part)) info.Failed.Add(part); }

    static void ReadLocation(IpInfo info, IDictionary<string, object> data)
    {
        var place = Items(data, "located_resources").SelectMany(r => Items(r, "locations")).FirstOrDefault();
        if (place == null) return;
        info.Country = CountryName(Text(place, "country"));
        info.City = Text(place, "city");
    }

    static void ReadNetwork(IpInfo info, IDictionary<string, object> data)
    {
        info.Network = string.Join("; ", Items(data, "asns").Take(3).Select(a => "AS" + Text(a, "asn") + " " + Text(a, "holder")));
        if (info.Range == "") info.Range = Text(data, "resource");
    }

    // Registries use different names for the same facts
    static void ReadWhois(IpInfo info, IDictionary<string, object> data)
    {
        var records = (Get(data, "records") as IEnumerable ?? new object[0]).OfType<IEnumerable>()
            .Select(r => r.OfType<IDictionary<string, object>>().Select(f => new KeyValuePair<string, string>(Text(f, "key").ToLowerInvariant(), Text(f, "value"))).Where(f => f.Value != "").ToList()).ToList();
        string first(IEnumerable<KeyValuePair<string, string>> fields, params string[] names) => names.Select(n => fields.FirstOrDefault(f => f.Key == n).Value).FirstOrDefault(v => v != null) ?? "";

        // Of several networks, the smallest is the one that belongs to the actual customer
        var network = records.Where(r => first(r, "inetnum", "inet6num", "netrange", "cidr") != "").OrderByDescending(r => Size(first(r, "cidr", "inet6num", "inetnum", "netrange"))).FirstOrDefault() ?? new List<KeyValuePair<string, string>>();
        var all = records.SelectMany(r => r).ToList();
        var range = first(network, "cidr", "inetnum", "inet6num", "netrange");
        if (range != "") info.Range = range + (first(network, "netname") == "" ? "" : " (" + first(network, "netname") + ")");
        info.Owner = first(network, "organization", "owner");
        if (info.Owner == "") info.Owner = first(all, "org-name", "orgname");
        if (info.Owner == "") info.Owner = first(network, "descr", "netname");
        info.RegisteredIn = CountryName(first(network, "country") != "" ? first(network, "country") : first(all, "country"));
        info.Since = Regex.Match(first(network, "regdate", "created"), @"^[0-9]{4}-[0-9]{2}-[0-9]{2}").Value;
        info.Registry = string.Join(", ", (Get(data, "authorities") as IEnumerable ?? new object[0]).OfType<string>().Take(3).Select(a => HeaderText.Clean(a).ToUpperInvariant()));
    }

    // Prefix length such as 24 in 8.8.8.0/24, worked out from the ends when only a range is given
    static int Size(string range)
    {
        var slash = Regex.Match(range, @"/([0-9]{1,3})");
        if (slash.Success) return int.Parse(slash.Groups[1].Value);
        var ends = range.Split('-').Select(e => IPAddress.TryParse(e.Trim(), out var ip) ? ip.GetAddressBytes() : null).ToList();
        if (ends.Count != 2 || ends[0] == null || ends[1] == null || ends[0].Length != ends[1].Length) return 0;
        for (int bit = 0; bit < ends[0].Length * 8; bit++)
            if (((ends[0][bit / 8] ^ ends[1][bit / 8]) & (128 >> (bit % 8))) != 0) return bit;
        return ends[0].Length * 8;
    }

    static void ReadServerName(IpInfo info, IDictionary<string, object> data)
    {
        var result = Get(data, "result");
        info.ServerName = string.Join(", ", (result is string one ? new[] { one } : (result as IEnumerable ?? new object[0]).OfType<string>()).Take(3).Select(HeaderText.Clean));
        info.NameAsked = true;
    }

    static void ReadAbuse(IpInfo info, IDictionary<string, object> data) =>
        info.Abuse = string.Join(", ", (Get(data, "abuse_contacts") as IEnumerable ?? new object[0]).OfType<string>().Take(3).Select(HeaderText.Clean));

    // A list that couldn't answer must never look like a clean result
    static void ReadBlocklists(IpInfo info, IDictionary<string, object> data)
    {
        var lists = Get(data, "blocklists") as IDictionary<string, object>;
        var results = (Get(data, "data") as IDictionary<string, object>)?.Select(r => new { r.Key, Status = Text(r.Value, "status") }).ToList();
        if (results == null) return;
        info.ListedOn = results.Where(r => r.Status == "listed").Select(r => (Text(Get(lists, r.Key), "operator") + " " + Text(Get(lists, r.Key), "name")).Trim()).Select(n => n == "" ? "unnamed list" : n).ToList();
        info.ListsChecked = results.Count(r => r.Status == "listed" || r.Status == "notlisted");
        info.ListsFailed = results.Count(r => r.Status != "listed" && r.Status != "notlisted" && r.Status != "unsupported");
        info.ListsDone = Get(data, "pending_results") is bool pending && !pending;
    }

    public static string CountryName(string code)
    {
        if (!Regex.IsMatch(code, "^[A-Za-z]{2}$")) return code == "?" ? "" : code;
        try { return new RegionInfo(code.ToUpperInvariant()).EnglishName; }
        catch (ArgumentException) { return code.ToUpperInvariant(); }
    }

    static object Get(object from, string name) => from is IDictionary<string, object> map && map.TryGetValue(name, out var value) ? value : null;
    static string Text(object from, string name) => HeaderText.Clean(Convert.ToString(Get(from, name), CultureInfo.InvariantCulture) ?? "");
    static IEnumerable<object> Items(object from, string name) => Get(from, name) is IEnumerable list && !(Get(from, name) is string) ? list.Cast<object>() : new object[0];
}
