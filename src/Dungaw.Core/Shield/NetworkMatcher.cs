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

    /// Runs for every request every page makes (on the UI thread, in the app), so
    /// it makes no strings: tokens and parent domains are looked up as views into
    /// the request's URL, and the token list is kept for the thread's next request.
    public MatchResult Match(Request request)
    {
        var tokens = Tokenize(request.Url, t_tokens ??= []);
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

    [ThreadStatic] static List<Range>? t_tokens;

    /// $redirect and $redirect-rule rules, by the stand-in they name for a blocked request.
    RuleIndex _redirectRules = new();

    /// The stand-in a blocked request gets instead ($redirect on the rule that
    /// blocked it, or a $redirect-rule that matches it); null to just block it.
    public string? RedirectFor(Request request, MatchResult result)
    {
        if (!result.Blocked) return null;
        if (result.Rule?.Redirect is { } own) return own;
        if (_redirectRules.Count == 0) return null;
        var tokens = Tokenize(request.Url, t_tokens ??= []);
        return _redirectRules.FirstMatch(request, tokens, importantOnly: false)?.Redirect;
    }

    /// The rules the plain ||host^ blocks have been made back into, once each, as they matched.
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, NetworkRule> _hostRules = new(StringComparer.Ordinal);

    /// The plain ||host^ block for the request's host or a parent of it, made
    /// back into a rule only when it matches.
    NetworkRule? BlockedHost(Request request)
    {
        if (_blockedHosts.Count == 0 || (request.Type & ResourceType.AllSubresources) == 0) return null;
        var lookup = _blockedHosts.GetAlternateLookup<ReadOnlySpan<char>>();
        var host = request.Host.AsSpan();
        if (host.Length == 0) return null;
        do
        {
            if (lookup.TryGetValue(host, out var blocked))
                return _hostRules.GetOrAdd(blocked, static h =>
                {
                    var text = "||" + h + "^";
                    return new NetworkRule { Text = text, Pattern = UrlPattern.Parse(text), HostKey = h };
                });
        }
        while (!request.HostIsIp && NextParent(ref host));
        return null;
    }

    /// host's parent domain ("b.c" for "a.b.c"), as Domains.SelfAndParents steps; false at the top.
    internal static bool NextParent(ref ReadOnlySpan<char> host)
    {
        int dot = host.IndexOf('.');
        if (dot < 0 || dot == host.Length - 1) return false;
        host = host[(dot + 1)..];
        return true;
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

    /// The distinct runs of letters, digits and % in a lower-case URL, in the order
    /// they first appear, as ranges of it, into tokens (emptied first).
    internal static List<Range> Tokenize(string url, List<Range> tokens)
    {
        tokens.Clear();
        int limit = Math.Min(url.Length, 2048);
        int i = 0;
        while (i < limit)
        {
            if (!UrlPattern.IsTokenChar(url[i])) { i++; continue; }
            int start = i;
            while (i < limit && UrlPattern.IsTokenChar(url[i])) i++;
            if (i - start >= 2 && !Seen(url, tokens, url.AsSpan(start, i - start))) tokens.Add(start..i);
        }
        return tokens;
    }

    static bool Seen(string url, List<Range> tokens, ReadOnlySpan<char> token)
    {
        foreach (var t in tokens)
            if (url.AsSpan()[t].SequenceEqual(token)) return true;
        return false;
    }

    public sealed class Builder
    {
        readonly HashSet<string> _blockedHosts = new(StringComparer.Ordinal);
        readonly RuleIndex _blocks = new();
        readonly RuleIndex _exceptions = new();
        readonly RuleIndex _redirects = new();
        readonly List<NetworkRule> _pageExceptions = [];

        public void Add(NetworkRule rule)
        {
            // $redirect is a block and a $redirect-rule in one: it names the stand-in
            // whichever rule ends up blocking the request.
            if (rule.Redirect is not null && !rule.IsException) _redirects.Add(rule);
            if (rule.IsPlainHostBlock) _blockedHosts.Add(rule.HostKey!);
            else if (rule.RedirectOnly) { }
            else if (rule.Exemption != PageExemption.None) _pageExceptions.Add(rule);
            else if (rule.IsException) _exceptions.Add(rule);
            else _blocks.Add(rule);
        }

        public NetworkMatcher Build()
        {
            _blockedHosts.TrimExcess();
            _blocks.TrimExcess();
            _exceptions.TrimExcess();
            _redirects.TrimExcess();
            return new(_blockedHosts, _blocks, _exceptions, _pageExceptions) { _redirectRules = _redirects };
        }
    }
}

internal sealed class RuleIndex
{
    readonly Dictionary<string, List<NetworkRule>> _byHost = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<NetworkRule>> _byToken = new(StringComparer.Ordinal);
    readonly List<NetworkRule> _fallback = [];

    /// The rules with no token, filed again so a request meets only those that
    /// could apply to it: those limited to certain sites (domain=, no exclusions,
    /// no example.* entities) by each of those sites, for the page's host and
    /// its parents; the rest by each kind of request they apply to. The lists
    /// have several hundred such rules, and nearly all are limited one way or the other.
    readonly Dictionary<string, List<NetworkRule>> _fallbackBySite = new(StringComparer.Ordinal);
    readonly List<NetworkRule>[] _fallbackByType = new List<NetworkRule>[TypeBits];
    const int TypeBits = 14;

    public int Count { get; private set; }
    public int FallbackCount => _fallback.Count;

    public void Add(NetworkRule rule)
    {
        Count++;
        if (rule.HostKey is { } host) { Append(_byHost, host, rule); return; }
        if (rule.Pattern.BestToken() is { } token) { Append(_byToken, token, rule); return; }
        // "*$to=ads.example": no token, but only requests to those hosts can match,
        // so it's filed by them, as a ||host^ rule is.
        if (rule.ToInclude is { Length: > 0 } to && !to.Any(s => s.EndsWith(".*", StringComparison.Ordinal)))
        {
            foreach (var site in to.Distinct(StringComparer.Ordinal)) Append(_byHost, site, rule);
            return;
        }
        _fallback.Add(rule);
        // By each site it names, an "example.*" entity by that name (looked up by
        // the page's own entity, EntityOf).
        if (rule is { IncludeDomains: { Length: > 0 } sites, ExcludeDomains: null })
        {
            foreach (var site in sites.Distinct(StringComparer.Ordinal))
            {
                Append(_fallbackBySite, site, rule);
                if (site.EndsWith(".*", StringComparison.Ordinal)) _hasEntitySites = true;
            }
            return;
        }
        for (int bit = 0; bit < TypeBits; bit++)
            if (((int)rule.Types & (1 << bit)) != 0) (_fallbackByType[bit] ??= []).Add(rule);
    }

    /// Room left over given back, once every rule is in: the index lives as long as Dungaw runs.
    public void TrimExcess()
    {
        foreach (var map in (Dictionary<string, List<NetworkRule>>[])[_byHost, _byToken, _fallbackBySite])
        {
            foreach (var rules in map.Values) rules.TrimExcess();
            map.TrimExcess();
        }
    }

    bool _hasEntitySites;

    /// The page host's "example.*" entity, kept for the last page asked about: a
    /// page's requests all come with the same one.
    [ThreadStatic] static (string Host, string? Entity) t_entity;

    static string? EntityOf(string pageHost)
    {
        var last = t_entity;
        if (ReferenceEquals(last.Host, pageHost) || last.Host == pageHost) return last.Entity;
        var entity = Domains.EntityOf(pageHost);
        t_entity = (pageHost, entity);
        return entity;
    }

    /// The untokenized rules that could apply to request.
    NetworkRule? FirstFallback(Request request, bool importantOnly)
    {
        if (_fallback.Count == 0) return null;
        if (_fallbackBySite.Count > 0 && request.PageHost.Length > 0)
        {
            var bySite = _fallbackBySite.GetAlternateLookup<ReadOnlySpan<char>>();
            bool ip = Domains.IsIpAddress(request.PageHost);
            var page = request.PageHost.AsSpan();
            do
            {
                if (bySite.TryGetValue(page, out var rules) && First(rules, request, importantOnly) is { } r)
                    return r;
            }
            while (!ip && NetworkMatcher.NextParent(ref page));
            if (_hasEntitySites && !ip && EntityOf(request.PageHost) is { } entity
                && _fallbackBySite.TryGetValue(entity, out var byEntity) && First(byEntity, request, importantOnly) is { } e)
                return e;
        }
        int type = (int)request.Type;
        // One kind, as every request from a page is; anything else meets them all.
        if (type == 0 || (type & (type - 1)) != 0) return First(_fallback, request, importantOnly);
        var byType = _fallbackByType[System.Numerics.BitOperations.TrailingZeroCount(type)];
        return byType is null ? null : First(byType, request, importantOnly);
    }

    static void Append(Dictionary<string, List<NetworkRule>> map, string key, NetworkRule rule)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        list.Add(rule);
    }

    public NetworkRule? FirstMatch(Request request, List<Range> tokens, bool importantOnly)
    {
        if (_byHost.Count > 0 && request.Host.Length > 0)
        {
            var byHost = _byHost.GetAlternateLookup<ReadOnlySpan<char>>();
            var host = request.Host.AsSpan();
            do
            {
                if (byHost.TryGetValue(host, out var rules) && First(rules, request, importantOnly) is { } r)
                    return r;
            }
            while (!request.HostIsIp && NetworkMatcher.NextParent(ref host));
        }
        if (_byToken.Count > 0)
        {
            var byToken = _byToken.GetAlternateLookup<ReadOnlySpan<char>>();
            var url = request.Url.AsSpan();
            foreach (var token in tokens)
                if (byToken.TryGetValue(url[token], out var rules) && First(rules, request, importantOnly) is { } r)
                    return r;
        }
        return FirstFallback(request, importantOnly);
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
