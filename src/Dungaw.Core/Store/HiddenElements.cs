using System.Text;

namespace Dungaw.Store;

public sealed class HiddenEntry
{
    public string Selector { get; set; } = "";
    public DateTime Added { get; set; }
}

/// Things you hid with Ctrl+Shift+H, per site, so they're gone before the page
/// draws next time. Kept in hidden.json; nothing about them leaves the computer.
public sealed class HiddenElements
{
    readonly Dictionary<string, List<HiddenEntry>> _bySite;

    public event Action? Changed;

    public HiddenElements() : this(new Dictionary<string, List<HiddenEntry>>()) { }

    public HiddenElements(Dictionary<string, List<HiddenEntry>> bySite)
    {
        _bySite = new Dictionary<string, List<HiddenEntry>>(StringComparer.Ordinal);
        foreach (var (site, entries) in bySite)
            _bySite[Key(site)] = entries.Where(e => IsSafe(e.Selector)).ToList();
    }

    /// What's saved, for the file.
    public Dictionary<string, List<HiddenEntry>> Snapshot() =>
        _bySite.Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value);

    /// "www.example.com" and "example.com" are one site here; other subdomains aren't.
    public static string Key(string host)
    {
        var h = host.Trim().ToLowerInvariant();
        return h.StartsWith("www.", StringComparison.Ordinal) ? h[4..] : h;
    }

    /// A selector that can't break out of its rule.
    public static bool IsSafe(string selector) =>
        !string.IsNullOrWhiteSpace(selector) && selector.Length <= 2000
        && selector.IndexOfAny(['{', '}', ';', '<']) < 0
        && !selector.Contains("/*", StringComparison.Ordinal);

    public IReadOnlyList<HiddenEntry> For(string host) =>
        _bySite.TryGetValue(Key(host), out var list) ? list : [];

    public bool Add(string host, string selector, DateTime now)
    {
        if (string.IsNullOrEmpty(host) || !IsSafe(selector)) return false;
        selector = selector.Trim();
        var key = Key(host);
        if (!_bySite.TryGetValue(key, out var list)) _bySite[key] = list = [];
        if (list.Any(e => e.Selector == selector)) return false;
        list.Add(new HiddenEntry { Selector = selector, Added = now });
        Changed?.Invoke();
        return true;
    }

    public bool Remove(string host, string selector)
    {
        if (!_bySite.TryGetValue(Key(host), out var list)) return false;
        if (list.RemoveAll(e => e.Selector == selector) == 0) return false;
        Changed?.Invoke();
        return true;
    }

    /// One rule per selector, so a selector that stops matching harms nothing else.
    public string CssFor(string host)
    {
        var sb = new StringBuilder();
        foreach (var e in For(host)) sb.Append(e.Selector).Append("{display:none!important}\n");
        return sb.ToString();
    }
}
