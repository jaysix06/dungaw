using System.Text;
using System.Text.RegularExpressions;

namespace Dungaw.Shield;

/// $csp: a Content Security Policy the lists add to the pages they match (most
/// often to stop a site's inline pop-up script or its workers). Dungaw puts it in
/// as the page starts, before any of its own scripts. @@ exceptions take one
/// policy (or, empty, all of them) back off a page.
public sealed class CspPolicies
{
    readonly List<NetworkRule> _rules;
    readonly List<NetworkRule> _exceptions;

    CspPolicies(List<NetworkRule> rules, List<NetworkRule> exceptions)
    {
        _rules = rules;
        _exceptions = exceptions;
    }

    public int Count => _rules.Count;

    /// The policies for a page, joined, or null when none applies.
    public string? For(string pageUrl)
    {
        if (_rules.Count == 0 || !Domains.IsWeb(pageUrl)) return null;
        var page = Request.Create(pageUrl, pageUrl, ResourceType.Document);
        List<string>? policies = null;
        foreach (var rule in _rules)
            if (rule.AppliesTo(page) && !(policies?.Contains(rule.Csp!) ?? false)) (policies ??= []).Add(rule.Csp!);
        if (policies is null) return null;
        foreach (var exception in _exceptions)
        {
            if (!exception.AppliesTo(page)) continue;
            if (exception.Csp!.Length == 0) return null;
            policies.Remove(exception.Csp);
        }
        return policies.Count == 0 ? null : string.Join("; ", policies);
    }

    public sealed class Builder
    {
        readonly List<NetworkRule> _rules = [], _exceptions = [];
        public void Add(NetworkRule rule) => (rule.IsException ? _exceptions : _rules).Add(rule);
        public CspPolicies Build() => new(_rules, _exceptions);
    }
}

/// $urlskip and $uritransform (uBlock's own lists only): a page's address skipped
/// or rewritten as it's opened. $urlskip takes the real address out of a tracking
/// redirect ("https://track.example/click?url=https%3A%2F%2Fshop.example%2F" opens
/// shop.example straight away); $uritransform rewrites the address's path and
/// query with a regex.
public sealed class LinkSkipper
{
    readonly List<NetworkRule> _rules;

    LinkSkipper(List<NetworkRule> rules) => _rules = rules;

    public int Count => _rules.Count;

    /// Where a page's address really goes, or null to open it as it is.
    public string? Skip(string url)
    {
        if (_rules.Count == 0 || !Domains.IsWeb(url)) return null;
        var page = Request.Create(url, url, ResourceType.Document);
        foreach (var rule in _rules)
        {
            if (!rule.AppliesTo(page)) continue;
            var to = rule.UrlSkip is { } steps ? SkipTo(url, steps) : Transform(url, rule.UriTransform!);
            if (to is not null && to != url && Domains.IsWeb(to)) return to;
        }
        return null;
    }

    /// $urlskip's steps, left to right: where the address is ("?name", its query's
    /// parameter; "/regex/", the regex's first group), then what's done to it
    /// ("-base64", "-safebase64", "-uricomponent" decode it; "+https" puts https://
    /// in front of an address without a scheme). Null if a step fails.
    public static string? SkipTo(string url, string steps)
    {
        string? value = null;
        foreach (var step in steps.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (value is null)
            {
                if (step.StartsWith('?'))
                {
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
                    value = ParameterOf(uri.Query, step[1..]);
                }
                else if (step.Length > 2 && step[0] == '/' && step.LastIndexOf('/') > 0)
                {
                    int close = step.LastIndexOf('/');
                    try
                    {
                        var m = Regex.Match(url, step[1..close], RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
                        if (m.Success) value = m.Groups.Count > 1 ? m.Groups[1].Value : m.Value;
                    }
                    catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException) { return null; }
                }
                else return null;
                if (string.IsNullOrEmpty(value)) return null;
                continue;
            }
            switch (step)
            {
                case "-base64":
                case "-safebase64":
                    var b64 = value.Replace('-', '+').Replace('_', '/');
                    b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
                    try { value = Encoding.UTF8.GetString(Convert.FromBase64String(b64)); }
                    catch (FormatException) { return null; }
                    break;
                case "-uricomponent":
                    try { value = Uri.UnescapeDataString(value); } catch (UriFormatException) { return null; }
                    break;
                case "+https":
                    if (!value.Contains("://", StringComparison.Ordinal)) value = "https://" + value.TrimStart('/');
                    break;
                default:
                    return null;
            }
        }
        return value;
    }

    static string? ParameterOf(string query, string name)
    {
        foreach (var part in query.TrimStart('?').Split('&'))
        {
            int eq = part.IndexOf('=');
            var key = eq < 0 ? part : part[..eq];
            if (Decode(key) != name) continue;
            return eq < 0 ? "" : Decode(part[(eq + 1)..]);
        }
        return null;
    }

    static string Decode(string s)
    {
        try { return Uri.UnescapeDataString(s.Replace('+', ' ')); } catch (UriFormatException) { return s; }
    }

    /// $uritransform=/regex/replacement/: the path, query and fragment rewritten;
    /// the site stays the site.
    public static string? Transform(string url, string transform)
    {
        if (transform.Length < 3 || transform[0] != '/') return null;
        // /regex/replacement/flags, with "\/" a slash inside either part.
        var parts = new List<string>();
        var current = new StringBuilder();
        for (int i = 1; i < transform.Length; i++)
        {
            char c = transform[i];
            if (c == '\\' && i + 1 < transform.Length && transform[i + 1] == '/') { current.Append("\\/"); i++; continue; }
            if (c == '/') { parts.Add(current.ToString()); current.Clear(); continue; }
            current.Append(c);
        }
        parts.Add(current.ToString());
        if (parts.Count < 2) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        var origin = uri.GetLeftPart(UriPartial.Authority);
        var rest = url[origin.Length..];
        try
        {
            var re = new Regex(parts[0], RegexOptions.CultureInvariant | (parts.Count > 2 && parts[2].Contains('i') ? RegexOptions.IgnoreCase : 0),
                TimeSpan.FromMilliseconds(50));
            var replaced = parts.Count > 2 && parts[2].Contains('g') ? re.Replace(rest, parts[1].Replace("\\/", "/"))
                : re.Replace(rest, parts[1].Replace("\\/", "/"), 1);
            return origin + replaced;
        }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException) { return null; }
    }

    public sealed class Builder
    {
        readonly List<NetworkRule> _rules = [];
        public void Add(NetworkRule rule) { if (!rule.IsException) _rules.Add(rule); }
        public LinkSkipper Build() => new(_rules);
    }
}
