using System.Text.RegularExpressions;

namespace Dungaw.Shield;

/// $removeparam: takes tracking parameters (utm_source, fbclid, ...) out of a
/// page's address before it is loaded, so the site never sees them and they
/// stay out of history and the address bar.
///
/// A rule with no type cleans a page's own address; one naming types ($xhr,
/// $script...) cleans the requests of those kinds a page makes (the app sends
/// the request on to the clean address). A parameter is named exactly, or
/// matched as "name=value" by a /regex/; an empty $removeparam takes them all.
/// @@ exceptions keep a parameter (or, empty, every one) on the pages they match.
public sealed class QueryCleaner
{
    readonly List<(NetworkRule Rule, Regex? Pattern)> _rules;
    readonly List<NetworkRule> _exceptions;

    QueryCleaner(List<(NetworkRule, Regex?)> rules, List<NetworkRule> exceptions)
    {
        _rules = rules;
        _exceptions = exceptions;
    }

    public int Count => _rules.Count;

    /// The address without the parameters the rules take out, or null when
    /// none of them is there.
    public string? Clean(string url) => Clean(url, url, ResourceType.Document);

    /// The same for a request of a kind a page makes.
    public string? Clean(string url, string pageUrl, ResourceType type)
    {
        if (_rules.Count == 0 || !Domains.IsWeb(url)) return null;
        int q = url.IndexOf('?');
        if (q < 0) return null;
        int hash = url.IndexOf('#', q);
        int end = hash < 0 ? url.Length : hash;
        if (end == q + 1) return null;

        var request = Request.Create(url, pageUrl, type);
        List<(NetworkRule Rule, Regex? Pattern)>? applicable = null;
        foreach (var entry in _rules)
            if (entry.Rule.AppliesTo(request)) (applicable ??= []).Add(entry);
        if (applicable is null) return null;

        foreach (var exception in _exceptions)
        {
            if (!exception.AppliesTo(request)) continue;
            if (exception.RemoveParam!.Length == 0) return null;
            applicable.RemoveAll(e => e.Rule.RemoveParam == exception.RemoveParam);
        }
        if (applicable.Count == 0) return null;

        var parts = url[(q + 1)..end].Split('&');
        var kept = parts.Where(p => p.Length > 0 && !applicable.Any(e => Removes(e.Rule, e.Pattern, p))).ToList();
        if (kept.Count == parts.Count(p => p.Length > 0)) return null;
        return url[..q] + (kept.Count > 0 ? "?" + string.Join('&', kept) : "") + (hash < 0 ? "" : url[hash..]);
    }

    static bool Removes(NetworkRule rule, Regex? pattern, string part)
    {
        var param = rule.RemoveParam!;
        if (param.Length == 0) return true;
        var decoded = Decode(part);
        if (pattern is not null)
        {
            try { return pattern.IsMatch(decoded); }
            catch (RegexMatchTimeoutException) { return false; }
        }
        int eq = decoded.IndexOf('=');
        return (eq < 0 ? decoded : decoded[..eq]) == param;
    }

    static string Decode(string part)
    {
        try { return Uri.UnescapeDataString(part.Replace('+', ' ')); }
        catch (UriFormatException) { return part; }
    }

    public sealed class Builder
    {
        readonly List<(NetworkRule, Regex?)> _rules = [];
        readonly List<NetworkRule> _exceptions = [];

        /// False when the rule's /regex/ doesn't compile.
        public bool Add(NetworkRule rule)
        {
            if (rule.IsException) { _exceptions.Add(rule); return true; }
            Regex? pattern = null;
            var param = rule.RemoveParam!;
            if (param.Length > 2 && param[0] == '/' && param.LastIndexOf('/') > 0)
            {
                int close = param.LastIndexOf('/');
                var flags = param[(close + 1)..];
                var options = RegexOptions.CultureInvariant | (flags.Contains('i') ? RegexOptions.IgnoreCase : 0);
                try { pattern = new Regex(param[1..close], options, TimeSpan.FromMilliseconds(50)); }
                catch (ArgumentException) { return false; }
            }
            _rules.Add((rule, pattern));
            return true;
        }

        public QueryCleaner Build() => new(_rules, _exceptions);
    }
}
