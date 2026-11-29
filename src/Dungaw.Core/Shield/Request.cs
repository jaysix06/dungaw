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
    public bool ThirdParty { get; }

    Request(string url, int hostStart, int hostEnd, string pageHost, ResourceType type)
    {
        Url = url;
        HostStart = hostStart;
        HostEnd = hostEnd;
        Host = url[hostStart..hostEnd];
        PageHost = pageHost;
        Type = type;
        ThirdParty = Domains.IsThirdParty(Host, pageHost);
    }

    /// pageUrl is the address of the tab's page; null or empty for the page itself.
    public static Request Create(string url, string? pageUrl, ResourceType type)
    {
        var lower = url.ToLowerInvariant();
        var (start, end) = HostRange(lower);
        var pageHost = string.IsNullOrEmpty(pageUrl) ? "" : HostOfLower(pageUrl.ToLowerInvariant());
        return new Request(lower, start, end, pageHost, type);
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

    static string HostOfLower(string url)
    {
        var (start, end) = HostRange(url);
        return url[start..end];
    }
}
