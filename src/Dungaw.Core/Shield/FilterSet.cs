namespace Dungaw.Shield;

public sealed record FilterStats(int NetworkRules, int CosmeticRules, int Unsupported, int Badfiltered);

/// Everything the blocker knows, built once from the enabled lists.
public sealed class FilterSet
{
    public NetworkMatcher Network { get; }
    public CosmeticFilters Cosmetic { get; }
    public FilterStats Stats { get; }

    internal FilterSet(NetworkMatcher network, CosmeticFilters cosmetic, FilterStats stats)
    {
        Network = network;
        Cosmetic = cosmetic;
        Stats = stats;
    }

    public static FilterSet FromLists(IEnumerable<string> listTexts)
    {
        var builder = new FilterSetBuilder();
        foreach (var text in listTexts) FilterParser.ParseList(text, builder);
        return builder.Build();
    }

    public static readonly FilterSet Empty = new FilterSetBuilder().Build();
}

/// Collects parsed lines; $badfilter rules cancel the identical rule from any list.
public sealed class FilterSetBuilder
{
    readonly List<NetworkRule> _network = [];
    readonly CosmeticFilters.Builder _cosmetic = new();
    readonly HashSet<string> _badfilters = new(StringComparer.Ordinal);
    readonly HashSet<string> _seenNetwork = new(StringComparer.Ordinal);
    int _cosmeticCount, _unsupported;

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
        int badfiltered = 0, kept = 0;
        foreach (var rule in _network)
        {
            if (_badfilters.Contains(rule.Text)) { badfiltered++; continue; }
            network.Add(rule);
            kept++;
        }
        return new FilterSet(network.Build(), _cosmetic.Build(),
            new FilterStats(kept, _cosmeticCount, _unsupported, badfiltered));
    }
}
