using System.Net;
using System.Text.RegularExpressions;

namespace Plain.Address;

public sealed record SearchEngine(string Id, string Name, string Template)
{
    public string UrlFor(string words) => Template.Replace("%s", Uri.EscapeDataString(words));
}

/// The one field's decision: is what was typed an address, or words to search for?
public static partial class Omnibox
{
    public static readonly IReadOnlyList<SearchEngine> Engines =
    [
        new("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q=%s"),
        new("google", "Google", "https://www.google.com/search?q=%s"),
        new("bing", "Bing", "https://www.bing.com/search?q=%s"),
        new("startpage", "Startpage", "https://www.startpage.com/do/search?q=%s"),
        new("brave", "Brave Search", "https://search.brave.com/search?q=%s"),
        new("ecosia", "Ecosia", "https://www.ecosia.org/search?q=%s"),
        new("kagi", "Kagi", "https://kagi.com/search?q=%s"),
    ];

    public static SearchEngine EngineById(string? id) =>
        Engines.FirstOrDefault(e => e.Id == id) ?? Engines[0];

    static readonly string[] PassThroughSchemes =
        ["http:", "https:", "file:", "about:", "view-source:", "data:", "mailto:", "edge:", "blob:"];

    /// File extensions that look like two-letter country domains ("readme.md",
    /// "app.js"); typed alone, they are more likely a search.
    static readonly HashSet<string> NotTopLevelDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "js", "py", "rb", "cs", "ts", "md", "gz", "db", "pl", "sh", "rs", "go", "kt",
    };

    [GeneratedRegex(@"^(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+(?:[a-z]{2,63}|xn--[a-z0-9-]{2,59})$",
        RegexOptions.IgnoreCase)]
    private static partial Regex HostName();

    /// The URL to open for what was typed; null when it's empty.
    public static string? Resolve(string input, SearchEngine engine)
    {
        var text = input.Trim();
        if (text.Length == 0) return null;
        return AsAddress(text) ?? engine.UrlFor(text);
    }

    /// The URL text stands for when it's an address, else null.
    public static string? AsAddress(string text)
    {
        if (text.Any(char.IsWhiteSpace)) return null;

        foreach (var scheme in PassThroughSchemes)
            if (text.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return text;

        // Split off "host[:port]" from "/path?query#fragment".
        int pathStart = text.IndexOfAny(['/', '?', '#']);
        var authority = pathStart < 0 ? text : text[..pathStart];
        bool hasPath = pathStart >= 0;
        if (authority.Contains('@')) return null; // user@host typed alone is likelier an email search

        var host = authority;
        int colon = authority.LastIndexOf(':');
        if (authority.StartsWith('['))
        {
            int close = authority.IndexOf(']');
            if (close < 0) return null;
            host = authority[..(close + 1)];
            colon = authority.IndexOf(':', close);
            if (colon > 0 && !authority[(colon + 1)..].All(char.IsAsciiDigit)) return null;
        }
        else if (colon > 0)
        {
            var port = authority[(colon + 1)..];
            if (port.Length == 0 || !port.All(char.IsAsciiDigit)) return null;
            host = authority[..colon];
        }
        if (host.Length == 0) return null;

        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
            return "http://" + text;

        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip)
            && (host.Count(c => c == '.') == 3 || host.StartsWith('[')))
            return (IsLocal(ip) ? "http://" : "https://") + text;

        if (!HostName().IsMatch(host)) return null;
        var tld = host[(host.LastIndexOf('.') + 1)..];
        if (!hasPath && colon <= 0 && NotTopLevelDomains.Contains(tld)) return null;
        return "https://" + text;
    }

    static bool IsLocal(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 192 && b[1] == 168)
            || (b[0] == 172 && b[1] is >= 16 and <= 31));
    }

    /// What the field shows for a page's address: the URL as is, minus a bare trailing slash.
    public static string Display(string url) =>
        url.EndsWith('/') && url.Count(c => c == '/') == 3 ? url[..^1] : url;
}
