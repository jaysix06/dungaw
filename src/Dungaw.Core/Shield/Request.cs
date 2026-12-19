namespace Dungaw.Shield;

/// What kind of thing a page is loading. The app maps WebView2's resource
/// contexts onto these; filter-list options ($script, $image, ...) name them.
[Flags]
public enum ResourceType
{
    None = 0,
    Document = 1 << 0,
    Subdocument = 1 << 1,
    Stylesheet = 1 << 2,
    Script = 1 << 3,
    Image = 1 << 4,
    Font = 1 << 5,
    Media = 1 << 6,
    XmlHttpRequest = 1 << 7,
    WebSocket = 1 << 8,
    Ping = 1 << 9,
    Object = 1 << 10,
    Other = 1 << 11,
    /// A new tab or window a page opens ($popup): only rules that name it apply,
    /// as in uBlock; a rule with no type option leaves pop-ups alone.
    Popup = 1 << 12,
    /// The page a pop-up came from, sent on to an ad as the pop-up opens
    /// ($popunder): only rules that name it apply.
    Popunder = 1 << 13,

    /// What a rule with no type option applies to: everything but the page itself.
    AllSubresources = Subdocument | Stylesheet | Script | Image | Font | Media
        | XmlHttpRequest | WebSocket | Ping | Object | Other,
}

/// One request, prepared once for matching against every rule: the URL in lower
/// case, where its host sits in it, and how it relates to the page making it.
public sealed class Request
{
    public string Url { get; }
    public string Host { get; }
    public int HostStart { get; }
    public int HostEnd { get; }
    public string PageHost { get; }
    public ResourceType Type { get; }
    /// "GET", "POST" and so on, in capitals ($method).
    public string Method { get; private init; } = "GET";
    public bool ThirdParty { get; }
    /// The host is an IP address, which has no parent domains to look rules up by.
    internal bool HostIsIp { get; }

    Request(string url, int hostStart, int hostEnd, string pageHost, ResourceType type)
    {
        Url = url;
        HostStart = hostStart;
        HostEnd = hostEnd;
        Host = url[hostStart..hostEnd];
        PageHost = pageHost;
        Type = type;
        ThirdParty = Domains.IsThirdParty(Host, pageHost);
        HostIsIp = Domains.IsIpAddress(Host);
    }

    /// pageUrl is the address of the tab's page; null or empty for the page itself.
    public static Request Create(string url, string? pageUrl, ResourceType type, string method = "GET")
    {
        var lower = url.ToLowerInvariant();
        var (start, end) = HostRange(lower);
        return new Request(lower, start, end, PageHostOf(pageUrl), type)
        {
            Method = method.Length == 0 || method == "GET" ? "GET" : method.ToUpperInvariant(),
        };
    }

    /// The page's host in lower case. Only the host is lowered (HostRange finds it
    /// the same in any case), not the whole address, for every request the page makes.
    static string PageHostOf(string? pageUrl)
    {
        if (string.IsNullOrEmpty(pageUrl)) return "";
        var (start, end) = HostRange(pageUrl);
        return pageUrl[start..end].ToLowerInvariant();
    }

    /// Where the host is in a lower-case URL: after "scheme://" and any "user@",
    /// up to the port, path, query or fragment.
    internal static (int Start, int End) HostRange(string url)
    {
        int scheme = url.IndexOf("://", StringComparison.Ordinal);
        if (scheme < 0) return (0, 0);
        int start = scheme + 3;
        int end = start;
        while (end < url.Length && url[end] is not ('/' or '?' or '#')) end++;
        int at = url.LastIndexOf('@', end - 1, end - start);
        if (at >= 0) start = at + 1;
        int hostEnd = start;
        if (hostEnd < end && url[hostEnd] == '[')
        {
            int close = url.IndexOf(']', hostEnd, end - hostEnd);
            hostEnd = close < 0 ? end : close + 1;
        }
        else
        {
            while (hostEnd < end && url[hostEnd] != ':') hostEnd++;
        }
        return (start, hostEnd);
    }
}
