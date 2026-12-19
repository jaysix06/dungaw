namespace Dungaw.Shield;

/// One list's text, and what it is: one of uBlock's own (Trusted), or a list of
/// sites to keep away from, whose plain rules keep their pages from opening (BlocksPages).
public readonly record struct ListText(string Text, bool Trusted = false, bool BlocksPages = false);

public sealed record FilterStats(int NetworkRules, int CosmeticRules, int Unsupported, int Badfiltered,
    int ScriptletRules = 0, int CleaningRules = 0);

/// Everything the blocker knows, built once from the enabled lists.
public sealed class FilterSet
{
    public NetworkMatcher Network { get; }
    public CosmeticFilters Cosmetic { get; }
    public ScriptletFilters Scriptlets { get; }
    public QueryCleaner Query { get; }
    public CspPolicies Csp { get; }
    public LinkSkipper Links { get; }
    public FilterStats Stats { get; }

    internal FilterSet(NetworkMatcher network, CosmeticFilters cosmetic, ScriptletFilters scriptlets,
        QueryCleaner query, CspPolicies csp, LinkSkipper links, FilterStats stats)
    {
        Network = network;
        Cosmetic = cosmetic;
        Scriptlets = scriptlets;
        Query = query;
        Csp = csp;
        Links = links;
        Stats = stats;
    }

    /// The lists are read side by side (most of the work), then filed in the order given.
    public static FilterSet FromLists(IEnumerable<string> listTexts) =>
        FromLists(listTexts.Select(text => new ListText(text)));

    /// The same, with which lists are uBlock's own (FilterListInfo.Trusted).
    public static FilterSet FromLists(IEnumerable<(string Text, bool Trusted)> listTexts) =>
        FromLists(listTexts.Select(t => new ListText(t.Text, t.Trusted)));

    /// The same, with what each list is (FilterListInfo.Trusted and BlocksPages).
    public static FilterSet FromLists(IEnumerable<ListText> listTexts)
    {
        var texts = listTexts.ToArray();
        var lists = new List<FilterParser.Line>[texts.Length];
        Parallel.For(0, texts.Length, i => lists[i] = FilterParser.ParseList(texts[i].Text, texts[i].Trusted, texts[i].BlocksPages));
        var builder = new FilterSetBuilder();
        foreach (var list in lists)
            foreach (var line in list) builder.Add(line);
        return builder.Build();
    }

    public static readonly FilterSet Empty = new FilterSetBuilder().Build();
}

/// Collects parsed lines; $badfilter rules cancel the identical rule from any list.
public sealed class FilterSetBuilder
{
    readonly List<NetworkRule> _network = [];
    readonly CosmeticFilters.Builder _cosmetic = new();
    readonly ScriptletFilters.Builder _scriptlets = new();
    readonly HashSet<string> _badfilters = new(StringComparer.Ordinal);
    readonly HashSet<string> _seenNetwork = new(StringComparer.Ordinal);
    int _cosmeticCount, _scriptletCount, _unsupported;

    public void Add(FilterParser.Line line)
    {
        switch (line.Kind)
        {
            case FilterParser.LineKind.Network:
                // The same rule often appears in more than one list.
                if (_seenNetwork.Add(line.Network!.Text)) _network.Add(line.Network);
                break;
            case FilterParser.LineKind.Cosmetic:
                _cosmetic.Add(line.Cosmetic!);
                _cosmeticCount++;
                break;
            case FilterParser.LineKind.Scriptlet:
                _scriptlets.Add(line.Scriptlet!);
                if (!line.Scriptlet!.IsException) _scriptletCount++;
                break;
            case FilterParser.LineKind.Unsupported:
                _unsupported++;
                break;
            default:
                if (line.BadfilterTarget is { } target) _badfilters.Add(target);
                break;
        }
    }

    public FilterSet Build()
    {
        var network = new NetworkMatcher.Builder();
        var query = new QueryCleaner.Builder();
        var csp = new CspPolicies.Builder();
        var links = new LinkSkipper.Builder();
        int badfiltered = 0, kept = 0, cleaning = 0, unsupported = _unsupported;
        foreach (var rule in _network)
        {
            if (_badfilters.Contains(rule.Text)) { badfiltered++; continue; }
            if (rule.RemoveParam is not null)
            {
                if (!query.Add(rule)) unsupported++;
                else if (!rule.IsException) cleaning++;
                continue;
            }
            // Done to a page, not blocking: kept with what does it.
            if (rule.Csp is not null) { csp.Add(rule); if (!rule.IsException) cleaning++; continue; }
            if (rule.UrlSkip is not null || rule.UriTransform is not null) { links.Add(rule); cleaning++; continue; }
            network.Add(rule);
            kept++;
        }
        return new FilterSet(network.Build(), _cosmetic.Build(), _scriptlets.Build(), query.Build(), csp.Build(), links.Build(),
            new FilterStats(kept, _cosmeticCount, unsupported, badfiltered, _scriptletCount, cleaning));
    }
}
