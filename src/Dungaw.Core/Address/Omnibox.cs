using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Dungaw.Address;

/// A search engine: where its results are, and where it suggests searches as you
/// type (OpenSearch's JSON: ["typed", ["suggestion", ...]]).
public sealed record SearchEngine(string Id, string Name, string Template, string? SuggestTemplate = null)
{
    public string UrlFor(string words) => Template.Replace("%s", Uri.EscapeDataString(words));

    public string? SuggestUrlFor(string words) => SuggestTemplate?.Replace("%s", Uri.EscapeDataString(words));
}

/// The one field's decision: is what was typed an address, or words to search for?
public static partial class Omnibox
{
    public static readonly IReadOnlyList<SearchEngine> Engines =
    [
        new("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q=%s", "https://duckduckgo.com/ac/?q=%s&type=list"),
        new("google", "Google", "https://www.google.com/search?q=%s",
            "https://suggestqueries.google.com/complete/search?client=firefox&ie=utf-8&oe=utf-8&q=%s"),
        new("bing", "Bing", "https://www.bing.com/search?q=%s", "https://api.bing.com/osjson.aspx?form=OSDJAS&query=%s"),
        new("startpage", "Startpage", "https://www.startpage.com/do/search?q=%s", "https://www.startpage.com/osuggestions?q=%s"),
        new("brave", "Brave Search", "https://search.brave.com/search?q=%s", "https://search.brave.com/api/suggest?q=%s"),
        new("ecosia", "Ecosia", "https://www.ecosia.org/search?q=%s", "https://ac.ecosia.org/autocomplete?q=%s&type=list"),
        new("kagi", "Kagi", "https://kagi.com/search?q=%s", "https://kagi.com/api/autosuggest?q=%s"),
    ];

    /// Whether what's typed may be sent to the engine for suggestions: words, not
    /// an address (which may be private: an intranet page, a file, a local server).
    public static bool MaySuggestOnline(string typed)
    {
        var text = typed.Trim();
        if (text.Length == 0 || text.Length > 200) return false;
        if (AsAddress(text) is not null) return false;
        // Looks like the start of one ("localhost:30", "192.168.", "C:\").
        if (text.Contains("://") || text.Contains('\\') || text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)) return false;
        if (!text.Contains(' ') && text.Count(c => c == '.') >= 2 && text.All(c => char.IsAsciiDigit(c) || c is '.' or ':')) return false;
        return true;
    }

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
        // A full web address with spaces in it is one the field showed decoded
        // (or one pasted that way): it's still that address.
        if (Domains.IsWeb(text))
            return text.Replace(" ", "%20");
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

    /// The field at rest, with Settings' minimal address: only the site, as
    /// "github.com" for "https://www.github.com/a/b?c" (with its port, if it isn't
    /// the scheme's own). Anything but a web address is shown whole, as Display has it.
    public static string Minimal(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0)
            return Display(url);
        var host = Domains.WithoutWww(uri.IdnHost.ToLowerInvariant());
        return uri.IsDefaultPort ? host : host + ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
    }

    /// What the field shows for a page's address: readable (spaces and accented
    /// letters decoded, a bare trailing slash dropped), but with every escape that
    /// changes what the address means — &amp;, =, /, ?, #, % and the like — left alone.
    public static string Display(string url)
    {
        if (url.EndsWith('/') && url.Count(c => c == '/') == 3) url = url[..^1];
        if (!url.Contains('%')) return url;

        var sb = new StringBuilder(url.Length);
        int i = 0;
        while (i < url.Length)
        {
            if (url[i] != '%' || !IsEscape(url, i)) { sb.Append(url[i++]); continue; }
            // A run of escapes may be one UTF-8 character, or several.
            int start = i;
            var bytes = new List<byte>();
            while (i < url.Length && url[i] == '%' && IsEscape(url, i))
            {
                bytes.Add(Convert.ToByte(url.Substring(i + 1, 2), 16));
                i += 3;
            }
            sb.Append(ReadableOrOriginal(bytes, url[start..i]));
        }
        return sb.ToString();
    }

    static bool IsEscape(string s, int i) =>
        i + 2 < s.Length && char.IsAsciiHexDigit(s[i + 1]) && char.IsAsciiHexDigit(s[i + 2]);

    const string KeepEscaped = "%/?#&=+;:@$,[]!'()*\"<>\\^`{|}";

    /// Decodes bytes where each resulting character is safe to show; any
    /// character that isn't keeps its original escape.
    static string ReadableOrOriginal(List<byte> bytes, string original)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes.ToArray()); }
        catch (DecoderFallbackException) { return original; }

        var sb = new StringBuilder();
        int byteIndex = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            int length = rune.Utf8SequenceLength;
            bool show = rune.Value == ' '
                || (!(rune.IsAscii && KeepEscaped.Contains((char)rune.Value))
                    && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format
                        or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator
                        or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse
                        or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate));
            sb.Append(show ? rune.ToString() : original.Substring(byteIndex * 3, length * 3));
            byteIndex += length;
        }
        return sb.ToString();
    }
}
