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
    /// The list's rules, split by kind: plain ("co.uk"), wildcard ("*.ck", kept as
    /// "ck") and exception ("!www.ck", kept as "www.ck").
    static readonly HashSet<string> Suffixes = new(StringComparer.Ordinal);
    static readonly HashSet<string> WildcardSuffixes = new(StringComparer.Ordinal);
    static readonly HashSet<string> ExceptionSuffixes = new(StringComparer.Ordinal);

    static Domains()
    {
        using var stream = typeof(Domains).Assembly.GetManifestResourceStream("Dungaw.Data.suffixes.txt")
            ?? throw new InvalidOperationException("Data/suffixes.txt isn't built in.");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line[0] == '!') ExceptionSuffixes.Add(line[1..]);
            else if (line.StartsWith("*.", StringComparison.Ordinal)) WildcardSuffixes.Add(line[2..]);
            else Suffixes.Add(line);
        }
        SuffixLookup = Suffixes.GetAlternateLookup<ReadOnlySpan<char>>();
        WildcardLookup = WildcardSuffixes.GetAlternateLookup<ReadOnlySpan<char>>();
        ExceptionLookup = ExceptionSuffixes.GetAlternateLookup<ReadOnlySpan<char>>();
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

    static bool IsIpAddress(ReadOnlySpan<char> host) =>
        host.Length > 0 && (host[0] == '[' || IPAddress.TryParse(host, out _));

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

    static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> SuffixLookup, WildcardLookup, ExceptionLookup;

    /// part (a view into host) as a string: host itself when it is all of it.
    static string Same(string host, ReadOnlySpan<char> part) => part.Length == host.Length ? host : part.ToString();

    /// The longest rule that matches wins, an exception before anything else, as
    /// the list defines. Walked from the whole host down, one label at a time:
    /// views into the host, nothing made.
    static ReadOnlySpan<char> SuffixOf(ReadOnlySpan<char> host)
    {
        if (host.Length == 0 || IsIpAddress(host)) return [];
        var candidate = host;
        while (true)
        {
            int dot = candidate.IndexOf('.');
            // "!www.ck": www.ck is not a suffix, but what follows its first label is.
            if (ExceptionLookup.Contains(candidate)) return dot < 0 ? candidate : candidate[(dot + 1)..];
            if (SuffixLookup.Contains(candidate)) return candidate;
            if (dot < 0) return candidate; // The last label: the list's default rule ("*").
            var parent = candidate[(dot + 1)..];
            // "*.ck": any one label in front of ck is a suffix.
            if (WildcardLookup.Contains(parent)) return candidate;
            candidate = parent;
        }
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
