using System.Net;

namespace Dungaw;

/// Hosts and the "site" they belong to, which decides first- versus third-party.
///
/// This is a heuristic, not the full Public Suffix List: a site is the last two
/// labels of a host, or three when the last two are a known shared suffix such as
/// co.uk or github.io. It covers the hosts that matter for blocking; a wrong answer
/// only means a rule's $third-party option is judged on the wrong side.
public static class Domains
{
    static readonly HashSet<string> MultiLabelSuffixes = new(StringComparer.Ordinal)
    {
        "co.uk", "org.uk", "ac.uk", "gov.uk", "me.uk", "ltd.uk", "plc.uk", "net.uk", "sch.uk",
        "com.au", "net.au", "org.au", "edu.au", "gov.au", "asn.au", "id.au",
        "co.nz", "org.nz", "net.nz", "govt.nz", "ac.nz",
        "co.jp", "ne.jp", "or.jp", "ac.jp", "go.jp", "gr.jp",
        "com.br", "net.br", "org.br", "gov.br", "edu.br",
        "com.cn", "net.cn", "org.cn", "gov.cn", "edu.cn",
        "com.mx", "org.mx", "gob.mx", "com.tr", "org.tr", "gov.tr", "com.tw", "org.tw", "idv.tw",
        "co.kr", "or.kr", "go.kr", "co.in", "net.in", "org.in", "firm.in", "gen.in", "ind.in", "gov.in",
        "co.za", "org.za", "gov.za", "com.sg", "edu.sg", "gov.sg", "com.my", "com.hk", "org.hk",
        "com.ph", "com.ar", "com.co", "com.pe", "com.ve", "com.ua", "co.il", "org.il",
        "co.id", "or.id", "ac.id", "com.vn", "com.pk", "com.ng", "com.eg", "com.sa", "co.th", "in.th",
        "com.pl", "net.pl", "org.pl", "co.at", "or.at", "com.es", "org.es", "com.pt", "com.gr",
        "com.ru", "org.ru", "com.bd", "com.np", "com.lk", "co.ke", "co.tz", "co.ug",
        // Shared hosting, where every subdomain is somebody else's site.
        "github.io", "gitlab.io", "blogspot.com", "herokuapp.com", "appspot.com", "netlify.app",
        "vercel.app", "pages.dev", "workers.dev", "web.app", "firebaseapp.com", "azurewebsites.net",
        "cloudfront.net", "s3.amazonaws.com", "fly.dev", "onrender.com", "glitch.me", "neocities.org",
    };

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

    static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> MultiLabelLookup =
        MultiLabelSuffixes.GetAlternateLookup<ReadOnlySpan<char>>();

    /// part (a view into host) as a string: host itself when it is all of it.
    static string Same(string host, ReadOnlySpan<char> part) => part.Length == host.Length ? host : part.ToString();

    static ReadOnlySpan<char> SuffixOf(ReadOnlySpan<char> host)
    {
        if (host.Length == 0 || IsIpAddress(host)) return [];
        int last = host.LastIndexOf('.');
        if (last <= 0) return host;
        int secondLast = host[..last].LastIndexOf('.');
        var lastTwo = secondLast < 0 ? host : host[(secondLast + 1)..];
        if (MultiLabelLookup.Contains(lastTwo)) return lastTwo;
        return host[(last + 1)..];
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
