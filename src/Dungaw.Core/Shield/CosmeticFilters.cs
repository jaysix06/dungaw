using System.Text;

namespace Dungaw.Shield;

/// Element hiding: turns ## rules into the stylesheet a page gets before it
/// draws its first frame, so hidden things are never seen appearing and vanishing.
///
/// Each selector gets a rule of its own, so one the engine doesn't understand
/// drops only itself, not its neighbours.
public sealed class CosmeticFilters
{
    readonly List<string> _generic;
    readonly List<(string Selector, string[] Exclude)> _genericExcept;
    readonly Dictionary<string, List<(string Selector, string[]? Exclude)>> _specific;
    readonly Dictionary<string, HashSet<string>> _exceptions;
    readonly string _genericCss;

    CosmeticFilters(List<string> generic, List<(string, string[])> genericExcept,
        Dictionary<string, List<(string, string[]?)>> specific,
        Dictionary<string, HashSet<string>> exceptions)
    {
        _generic = generic;
        _genericExcept = genericExcept;
        _specific = specific;
        _exceptions = exceptions;
        _genericCss = Css(generic);
    }

    public int GenericCount => _generic.Count + _genericExcept.Count;
    public int SpecificCount => _specific.Values.Sum(l => l.Count);

    /// What a page gets on top of the shared stylesheet: its site's own rules,
    /// the shared selectors to take back out, and whether to drop the shared
    /// sheet altogether ($generichide, $elemhide).
    public sealed record PagePlan(string SpecificCss, IReadOnlyList<string> RemoveFromShared, bool NoShared);

    string? _sharedCss;

    /// Every generic selector, including those with ~domain exclusions (taken
    /// back out per page). Added to every page once, at document creation.
    public string SharedCss => _sharedCss ??= Css(_generic.Concat(_genericExcept.Select(g => g.Selector)));

    public PagePlan PlanFor(string host, PageExemption exemption = PageExemption.None)
    {
        if ((exemption & PageExemption.ElemHide) != 0) return new("", [], true);
        bool noShared = (exemption & PageExemption.GenericHide) != 0;

        var keys = KeysFor(host);
        HashSet<string>? siteExceptions = null;
        foreach (var key in keys)
            if (_exceptions.TryGetValue(key, out var set))
                (siteExceptions ??= new HashSet<string>(StringComparer.Ordinal)).UnionWith(set);

        var specific = new List<string>();
        if ((exemption & PageExemption.SpecificHide) == 0)
            foreach (var key in keys)
            {
                if (!_specific.TryGetValue(key, out var entries)) continue;
                foreach (var (selector, exclude) in entries)
                {
                    if (siteExceptions?.Contains(selector) == true) continue;
                    if (exclude is not null && exclude.Any(d => Domains.Matches(host, d))) continue;
                    specific.Add(selector);
                }
            }

        var remove = new List<string>();
        if (!noShared)
        {
            if (siteExceptions is not null)
                remove.AddRange(siteExceptions.Where(GenericSelectorSet.Contains));
            foreach (var (selector, exclude) in _genericExcept)
                if (exclude.Any(d => Domains.Matches(host, d)) || siteExceptions?.Contains(selector) == true)
                    remove.Add(selector);
        }
        return new(Css(specific), remove, noShared);
    }

    HashSet<string>? _genericSetCache;
    HashSet<string> GenericSelectorSet => _genericSetCache ??= new HashSet<string>(_generic, StringComparer.Ordinal);

    /// The stylesheet for a page on host, after its page exemptions.
    public string CssFor(string host, PageExemption exemption = PageExemption.None)
    {
        if ((exemption & PageExemption.ElemHide) != 0) return "";

        var keys = KeysFor(host);
        HashSet<string>? siteExceptions = null;
        foreach (var key in keys)
            if (_exceptions.TryGetValue(key, out var set))
                (siteExceptions ??= new HashSet<string>(StringComparer.Ordinal)).UnionWith(set);

        var extra = new List<string>();
        if ((exemption & PageExemption.SpecificHide) == 0)
        {
            foreach (var key in keys)
            {
                if (!_specific.TryGetValue(key, out var entries)) continue;
                foreach (var (selector, exclude) in entries)
                {
                    if (siteExceptions?.Contains(selector) == true) continue;
                    if (exclude is not null && exclude.Any(d => Domains.Matches(host, d))) continue;
                    extra.Add(selector);
                }
            }
        }

        var sb = new StringBuilder();
        if ((exemption & PageExemption.GenericHide) == 0)
        {
            if (siteExceptions is null) sb.Append(_genericCss);
            else sb.Append(Css(_generic.Where(s => !siteExceptions.Contains(s))));

            foreach (var (selector, exclude) in _genericExcept)
            {
                if (siteExceptions?.Contains(selector) == true) continue;
                if (exclude.Any(d => Domains.Matches(host, d))) continue;
                extra.Add(selector);
            }
        }
        sb.Append(Css(extra));
        return sb.ToString();
    }

    /// The host, its parents, and its entity ("example.*"), as rules are filed.
    static List<string> KeysFor(string host)
    {
        var keys = Domains.SelfAndParents(host).ToList();
        if (Domains.EntityOf(host) is { } entity) keys.Add(entity);
        return keys;
    }

    static string Css(IEnumerable<string> selectors)
    {
        var sb = new StringBuilder();
        foreach (var s in selectors)
            sb.Append(s).Append("{display:none!important}\n");
        return sb.ToString();
    }

    public sealed class Builder
    {
        readonly List<CosmeticRule> _rules = [];

        public void Add(CosmeticRule rule) => _rules.Add(rule);

        public CosmeticFilters Build()
        {
            var genericExceptions = new HashSet<string>(StringComparer.Ordinal);
            var exceptions = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var r in _rules.Where(r => r.IsException))
            {
                if (r.IncludeDomains is null) { genericExceptions.Add(r.Selector); continue; }
                foreach (var d in r.IncludeDomains)
                {
                    if (!exceptions.TryGetValue(d, out var set))
                        exceptions[d] = set = new HashSet<string>(StringComparer.Ordinal);
                    set.Add(r.Selector);
                }
            }

            var generic = new List<string>();
            var seenGeneric = new HashSet<string>(StringComparer.Ordinal);
            var genericExcept = new List<(string, string[])>();
            var specific = new Dictionary<string, List<(string, string[]?)>>(StringComparer.Ordinal);
            foreach (var r in _rules.Where(r => !r.IsException))
            {
                if (genericExceptions.Contains(r.Selector)) continue;
                if (r.IncludeDomains is null)
                {
                    if (r.ExcludeDomains is null) { if (seenGeneric.Add(r.Selector)) generic.Add(r.Selector); }
                    else genericExcept.Add((r.Selector, r.ExcludeDomains));
                    continue;
                }
                foreach (var d in r.IncludeDomains)
                {
                    if (!specific.TryGetValue(d, out var list)) specific[d] = list = [];
                    list.Add((r.Selector, r.ExcludeDomains));
                }
            }
            return new CosmeticFilters(generic, genericExcept, specific, exceptions);
        }
    }
}
