namespace Dungaw.Shield;

public enum Verdict { Allow, Block }

public readonly record struct MatchResult(Verdict Verdict, NetworkRule? Rule, NetworkRule? Exception)
{
    public bool Blocked => Verdict == Verdict.Block;
    public static readonly MatchResult NoMatch = new(Verdict.Allow, null, null);
}

/// Decides whether a request is blocked, quickly enough to run on every one.
///
/// Rules are filed so a request only meets the few that could match it:
/// - plain ||host^ blocks, with no options (most of every list), as host names
///   only: a set, looked up for the request's host and each parent;
/// - other ||host^ rules by host, looked up the same way;
/// - other rules by a token every matching URL must contain (see UrlPattern.BestToken),
///   looked up for each token of the request's URL;
/// - the rest, which have no usable token, are checked every time (keep it small).
///
/// A request is blocked when a block rule matches and no exception does, or when
/// an $important block rule matches whatever the exceptions say.
public sealed class NetworkMatcher
{
    readonly HashSet<string> _blockedHosts;
    readonly RuleIndex _blocks;
    readonly RuleIndex _exceptions;
    readonly List<NetworkRule> _pageExceptions;

    internal NetworkMatcher(HashSet<string> blockedHosts, RuleIndex blocks, RuleIndex exceptions, List<NetworkRule> pageExceptions)
    {
        _blockedHosts = blockedHosts;
        _blocks = blocks;
        _exceptions = exceptions;
        _pageExceptions = pageExceptions;
    }

    /// How many plain ||host^ blocks are kept as host names alone.
    public int BlockedHostCount => _blockedHosts.Count;

    /// Rules with no token to file them under, checked against every request (tests keep it at 0).
    public int UntokenizedRuleCount => _blocks.FallbackCount + _exceptions.FallbackCount;

    public MatchResult Match(Request request)
    {
        var tokens = Tokenize(request.Url);
        var block = BlockedHost(request) ?? _blocks.FirstMatch(request, tokens, importantOnly: false);
        if (block is null) return MatchResult.NoMatch;
        if (block.Important) return new(Verdict.Block, block, null);

        var exception = _exceptions.FirstMatch(request, tokens, importantOnly: false);
        if (exception is null) return new(Verdict.Block, block, null);

        var important = _blocks.FirstMatch(request, tokens, importantOnly: true);
        return important is not null
            ? new(Verdict.Block, important, null)
            : new(Verdict.Allow, block, exception);
    }

    /// The plain ||host^ block for the request's host or a parent of it, made
    /// back into a rule only when it matches.
    NetworkRule? BlockedHost(Request request)
    {
        if (_blockedHosts.Count == 0 || (request.Type & ResourceType.AllSubresources) == 0) return null;
        foreach (var host in Domains.SelfAndParents(request.Host))
            if (_blockedHosts.Contains(host))
            {
                var text = "||" + host + "^";
                return new NetworkRule { Text = text, Pattern = UrlPattern.Parse(text), HostKey = host };
            }
        return null;
    }

    /// What page-level exceptions (@@...$document, $generichide, ...) apply to a page.
    public PageExemption ExemptionsFor(string pageUrl)
    {
        if (_pageExceptions.Count == 0) return PageExemption.None;
        var page = Request.Create(pageUrl, pageUrl, ResourceType.Document);
        var result = PageExemption.None;
        foreach (var rule in _pageExceptions)
        {
            if ((result & rule.Exemption) == rule.Exemption) continue;
            if (!rule.DomainsAllow(page.Host)) continue;
            bool matches = rule.HostKey is not null
                ? Domains.Matches(page.Host, rule.HostKey)
                : rule.Pattern.Matches(page);
            if (matches) result |= rule.Exemption;
        }
        return result;
    }

    /// The distinct runs of letters, digits and % in a lower-case URL.
    internal static HashSet<string> Tokenize(string url)
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        int limit = Math.Min(url.Length, 2048);
        int i = 0;
        while (i < limit)
        {
            if (!UrlPattern.IsTokenChar(url[i])) { i++; continue; }
            int start = i;
            while (i < limit && UrlPattern.IsTokenChar(url[i])) i++;
            if (i - start >= 2) tokens.Add(url[start..i]);
        }
        return tokens;
    }

    public sealed class Builder
    {
        readonly HashSet<string> _blockedHosts = new(StringComparer.Ordinal);
        readonly RuleIndex _blocks = new();
        readonly RuleIndex _exceptions = new();
        readonly List<NetworkRule> _pageExceptions = [];

        public void Add(NetworkRule rule)
        {
            if (rule.IsPlainHostBlock) _blockedHosts.Add(rule.HostKey!);
            else if (rule.Exemption != PageExemption.None) _pageExceptions.Add(rule);
            else if (rule.IsException) _exceptions.Add(rule);
            else _blocks.Add(rule);
        }

        public NetworkMatcher Build() => new(_blockedHosts, _blocks, _exceptions, _pageExceptions);
    }
}

internal sealed class RuleIndex
{
    readonly Dictionary<string, List<NetworkRule>> _byHost = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<NetworkRule>> _byToken = new(StringComparer.Ordinal);
    readonly List<NetworkRule> _fallback = [];

    public int Count { get; private set; }
    public int FallbackCount => _fallback.Count;

    public void Add(NetworkRule rule)
    {
        Count++;
        if (rule.HostKey is { } host) { Append(_byHost, host, rule); return; }
        if (rule.Pattern.BestToken() is { } token) { Append(_byToken, token, rule); return; }
        _fallback.Add(rule);
    }

    static void Append(Dictionary<string, List<NetworkRule>> map, string key, NetworkRule rule)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        list.Add(rule);
    }

    public NetworkRule? FirstMatch(Request request, HashSet<string> tokens, bool importantOnly)
    {
        foreach (var host in Domains.SelfAndParents(request.Host))
            if (_byHost.TryGetValue(host, out var rules) && First(rules, request, importantOnly) is { } r)
                return r;
        foreach (var token in tokens)
            if (_byToken.TryGetValue(token, out var rules) && First(rules, request, importantOnly) is { } r)
                return r;
        return First(_fallback, request, importantOnly);
    }

    static NetworkRule? First(List<NetworkRule> rules, Request request, bool importantOnly)
    {
        foreach (var rule in rules)
        {
            if (importantOnly && !rule.Important) continue;
            if (rule.AppliesTo(request)) return rule;
        }
        return null;
    }
}
