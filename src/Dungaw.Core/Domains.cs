using System.Net;

namespace Dungaw;

/// Hosts and the "site" they belong to, which decides first- versus third-party.
///
/// A site is one label more than the host's public suffix, by the Public Suffix
/// List (Data/suffixes.txt, from publicsuffix.org by tools/update-suffixes.ps1):
/// its ICANN part (co.uk, com.au) and its private part, where every subdomain is
/// somebody else's site (github.io, blogspot.com). Wildcard rules ("*.ck": every
/// name under ck is a suffix) and their exceptions ("!www.ck") are read as the
/// list defines them; a host the list doesn't know has its last label as suffix.
public static class Domains
{
    /// What a name is in the list. Node: the end of some rule ("uk" of "co.uk"),
    /// so a longer name may still match; a name that isn't one ends the search.
    [Flags]
    enum Rule : byte { Node = 1, Plain = 2, Wildcard = 4, Exception = 8 }

    /// Every rule and every end of one, with what it is: "co.uk" (plain), "ck"
    /// for "*.ck" (wildcard), "www.ck" for "!www.ck" (exception). One lookup per
    /// label of a host, from its end, no more than the list could match.
    static readonly Dictionary<string, Rule> Rules = new(StringComparer.Ordinal);
    static readonly Dictionary<string, Rule>.AlternateLookup<ReadOnlySpan<char>> RuleLookup;

    static Domains()
    {
        using var stream = typeof(Domains).Assembly.GetManifestResourceStream("Dungaw.Data.suffixes.txt")
            ?? throw new InvalidOperationException("Data/suffixes.txt isn't built in.");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            var (name, kind) = line[0] == '!' ? (line[1..], Rule.Exception)
                : line.StartsWith("*.", StringComparison.Ordinal) ? (line[2..], Rule.Wildcard)
                : (line, Rule.Plain);
            Rules[name] = Rules.GetValueOrDefault(name) | kind | Rule.Node;
            for (int dot = name.IndexOf('.'); dot >= 0; dot = name.IndexOf('.', dot + 1))
            {
                var end = name[(dot + 1)..];
                Rules[end] = Rules.GetValueOrDefault(end) | Rule.Node;
            }
        }
        RuleLookup = Rules.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    /// The lower-case host of a URL, "www." and all; "" when it has none.
    public static string HostOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "";
        return uri.IdnHost.ToLowerInvariant();
    }

    /// A host (or an address without its scheme) without a leading "www.", the way
    /// people say and type it: "www.example.com" is shown as example.com.
    public static string WithoutWww(string host) =>
        host.Length > 4 && host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;

    /// Whether an address is a web page's (http or https), not a file, data or the browser's own.
    public static bool IsWeb(string url) =>
        url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    public static bool IsHttps(string url) => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    public static bool IsIpAddress(string host) => IsIpAddress(host.AsSpan());

    /// An address ends in a digit (IPv4) or has a colon (IPv6, bracketed in URLs):
    /// a name doesn't need parsing to be told apart.
    static bool IsIpAddress(ReadOnlySpan<char> host) =>
        host.Length > 0 && (host[0] == '['
            || ((char.IsAsciiDigit(host[^1]) || host.Contains(':')) && IPAddress.TryParse(host, out _)));

    /// The public suffix of a host: "co.uk" for "news.bbc.co.uk", "com" for "example.com".
    public static string PublicSuffix(string host) => Same(host, SuffixOf(host));

    /// The site a host belongs to: "bbc.co.uk" for "news.bbc.co.uk".
    public static string Site(string host) => Same(host, SiteOf(host));

    /// Whether the two hosts are on different sites. Asked for every request a
    /// page makes, so it compares views into the two names rather than making new ones.
    public static bool IsThirdParty(string requestHost, string pageHost)
    {
        if (requestHost.Length == 0 || pageHost.Length == 0) return false;
        return !SiteOf(requestHost).SequenceEqual(SiteOf(pageHost));
    }

    /// part (a view into host) as a string: host itself when it is all of it.
    static string Same(string host, ReadOnlySpan<char> part) => part.Length == host.Length ? host : part.ToString();

    /// The longest rule that matches wins, and an exception over a wildcard, as
    /// the list defines. Walked from the host's last label outward, while the
    /// name so far is the end of some rule: views into the host, nothing made.
    static ReadOnlySpan<char> SuffixOf(ReadOnlySpan<char> host)
    {
        if (host.Length == 0 || IsIpAddress(host)) return [];
        int start = host.LastIndexOf('.') + 1;
        // The list's default rule ("*"): the last label.
        var best = host[start..];
        while (true)
        {
            var name = host[start..];
            if (!RuleLookup.TryGetValue(name, out var rule)) break;
            // "!www.ck": www.ck is not a suffix, but what follows its first label is.
            if ((rule & Rule.Exception) != 0) return name[(name.IndexOf('.') + 1)..];
            if ((rule & Rule.Plain) != 0) best = name;
            if (start == 0) break;
            int next = host[..(start - 1)].LastIndexOf('.') + 1;
            // "*.ck": any one label in front of ck is a suffix (unless an exception says
            // otherwise, which the next turn finds: exceptions are ends of rules too).
            if ((rule & Rule.Wildcard) != 0) best = host[next..];
            start = next;
        }
        return best;
    }

    static ReadOnlySpan<char> SiteOf(ReadOnlySpan<char> host)
    {
        if (host.Length == 0 || IsIpAddress(host)) return host;
        var suffix = SuffixOf(host);
        if (suffix.Length >= host.Length) return host;
        // host = ...label.suffix — keep one label before the suffix.
        int beforeSuffix = host.Length - suffix.Length - 1;
        if (beforeSuffix <= 0) return host;
        int start = host[..beforeSuffix].LastIndexOf('.');
        return start < 0 ? host : host[(start + 1)..];
    }

    /// Whether host is domain or one of its subdomains. A domain ending in ".*"
    /// is an "entity" (uBlock syntax): "example.*" matches example.com, example.co.uk
    /// and their subdomains.
    public static bool Matches(string host, string domain)
    {
        if (host.Length == 0 || domain.Length == 0) return false;
        if (domain.EndsWith(".*", StringComparison.Ordinal))
        {
            var name = domain[..^2];
            var suffix = PublicSuffix(host);
            if (suffix.Length == 0 || suffix.Length >= host.Length) return false;
            var withoutSuffix = host[..(host.Length - suffix.Length - 1)];
            return withoutSuffix == name || withoutSuffix.EndsWith("." + name, StringComparison.Ordinal);
        }
        return host == domain
            || (host.Length > domain.Length
                && host.EndsWith(domain, StringComparison.Ordinal)
                && host[host.Length - domain.Length - 1] == '.');
    }

    /// Chat and mail that keep a live connection open for new messages. Freezing
    /// their tabs drops it, and they don't always pick it up again when shown.
    static readonly string[] LiveSites =
    [
        "facebook.com", "messenger.com", "web.whatsapp.com", "discord.com", "app.slack.com",
        "teams.microsoft.com", "teams.live.com", "web.telegram.org", "mail.google.com",
        "chat.google.com", "outlook.live.com", "outlook.office.com", "instagram.com",
    ];

    /// Whether host is a chat or mail site that must keep its live connection (never frozen).
    public static bool IsLiveSite(string host)
    {
        var h = host.Trim().ToLowerInvariant();
        return LiveSites.Any(site => Matches(h, site));
    }

    /// The host and each of its parents: a.b.example.com, b.example.com, example.com, com.
    public static IEnumerable<string> SelfAndParents(string host)
    {
        if (host.Length == 0) yield break;
        if (IsIpAddress(host)) { yield return host; yield break; }
        var current = host;
        while (true)
        {
            yield return current;
            int dot = current.IndexOf('.');
            if (dot < 0 || dot == current.Length - 1) yield break;
            current = current[(dot + 1)..];
        }
    }

    /// The entity key of a host for uBlock's "example.*" syntax: "example.*" for
    /// www.example.co.uk; null for hosts without a suffix.
    public static string? EntityOf(string host)
    {
        var site = Site(host);
        var suffix = PublicSuffix(host);
        if (suffix.Length == 0 || site.Length <= suffix.Length) return null;
        return site[..(site.Length - suffix.Length - 1)] + ".*";
    }
}
