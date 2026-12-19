using System.Text;

namespace Dungaw.Shield;

/// One scriptlet filter: example.com##+js(set-constant, adsEnabled, false), or
/// with #@#, an exception that keeps it (or, with an empty +js(), every
/// scriptlet) off those sites.
public sealed record ScriptletRule(string Name, string[] Args, string[]? IncludeDomains,
    string[]? ExcludeDomains, bool IsException)
{
    /// Name and arguments, as exceptions and duplicates are compared.
    public string Key { get; } = Name + "\u001f" + string.Join('\u001f', Args);
}

/// A scriptlet to run in a page: its name in the library and its arguments.
public sealed record ScriptletCall(string Name, IReadOnlyList<string> Args);

/// Scriptlets: small scripts the lists ask for by name, run in a page before
/// its own scripts, to take the teeth out of what blocking a request can't
/// reach (anti-adblock walls, pop-unders, ads announced in a page's own data).
///
/// The names and arguments are uBlock Origin's, so the lists' rules work as
/// written; the scripts themselves (scriptlets.js, beside this file) are
/// Dungaw's own. Only the scriptlets that library has are used; the rest are
/// counted as unsupported.
///
/// uBlock's "trusted" scriptlets (NeedsTrust) can rewrite what a page sends and
/// receives, and replace-node-text runs code the list gives it. uBlock takes
/// them only from its own lists; Dungaw does the same (FilterListInfo.Trusted)
/// and also keeps them to YouTube's sites (TrustedSites), where uBlock's fixes
/// for YouTube's ad-blocker wall need them. Anywhere else they don't run.
public sealed class ScriptletFilters
{
    /// The only sites trusted scriptlets run on. Fixed here, not data: a list
    /// can't widen it.
    public static readonly IReadOnlyList<string> TrustedSites = ["youtube.com", "youtube-nocookie.com", "youtubekids.com"];

    /// Whether host is one of TrustedSites or under one.
    public static bool IsTrustedSite(string host) => TrustedSites.Any(site => Domains.Matches(host, site));

    /// Whether a rule's sites include one of TrustedSites (and so may keep a trusted scriptlet).
    public static bool NamesTrustedSites(string[]? includeDomains) =>
        includeDomains is not null && includeDomains.Any(IsTrustedSite);

    /// The scriptlets (by the library's name) uBlock keeps to its own lists.
    static readonly HashSet<string> Trusted = new(StringComparer.Ordinal)
    {
        "trusted-replace-fetch-response", "trusted-replace-xhr-response", "trusted-edit-inbound-object",
        "trusted-prevent-dom-bypass", "trusted-prevent-fetch", "replace-node-text",
        // Dungaw's own caution: these can set values, not only take them out.
        "json-edit-fetch-response", "json-edit-xhr-response",
    };

    public static bool NeedsTrust(string canonical) => Trusted.Contains(canonical);

    /// Each supported scriptlet by every name the lists use for it.
    static readonly Dictionary<string, string> Names = BuildNames(
        ("abort-current-script", ["acs", "abort-current-inline-script", "acis"]),
        ("abort-on-property-read", ["aopr"]),
        ("abort-on-property-write", ["aopw"]),
        ("abort-on-stack-trace", ["aost"]),
        ("set-constant", ["set"]),
        ("addEventListener-defuser", ["aeld", "prevent-addEventListener"]),
        ("no-setTimeout-if", ["nostif", "prevent-setTimeout", "setTimeout-defuser"]),
        ("no-setInterval-if", ["nosiif", "prevent-setInterval", "setInterval-defuser"]),
        ("nano-setInterval-booster", ["nano-sib", "adjust-setInterval"]),
        ("nano-setTimeout-booster", ["nano-stb", "adjust-setTimeout"]),
        ("remove-node-text", ["rmnt"]),
        ("no-window-open-if", ["nowoif", "prevent-window-open", "window.open-defuser"]),
        ("no-fetch-if", ["prevent-fetch"]),
        ("no-xhr-if", ["prevent-xhr"]),
        ("noeval-if", ["prevent-eval-if"]),
        ("noeval", ["silent-noeval"]),
        ("json-prune", []),
        ("json-prune-fetch-response", []),
        ("json-prune-xhr-response", []),
        ("json-edit-fetch-response", []),
        ("json-edit-xhr-response", []),
        ("trusted-replace-fetch-response", ["trusted-rpfr"]),
        ("trusted-replace-xhr-response", []),
        ("trusted-edit-inbound-object", []),
        ("trusted-prevent-dom-bypass", []),
        ("trusted-prevent-fetch", []),
        ("replace-node-text", ["rpnt", "trusted-replace-node-text", "trusted-rpnt"]),
        ("set-local-storage-item", []),
        ("set-session-storage-item", []),
        ("set-cookie", []),
        ("remove-cookie", ["cookie-remover"]),
        ("remove-attr", ["ra"]),
        ("remove-class", ["rc"]),
        ("href-sanitizer", []),
        ("nowebrtc", []),
        ("nofab", ["fuckadblock.js-3.2.0"]),
        ("nobab", ["bab-defuser"]),
        ("json-edit", []),
        ("jsonl-edit-xhr-response", []),
        ("json-edit-fetch-request", []),
        ("edit-object-on-setter", []),
        ("xml-prune", []),
        ("mpegdash-prune", []),
        ("m3u-prune", []),
        ("popads-dummy", []),
        ("popads.net", []),
        ("refresh-defuser", []),
        ("prevent-innerHTML", []),
        ("norafif", ["no-requestAnimationFrame-if"]),
        ("set-cookie-reload", []),
        ("set-attr", []),
        ("spoof-css", []),
        ("disable-newtab-links", []),
        ("alert-buster", []),
        ("prevent-clipboard-write", []),
        ("prevent-canvas", []),
        ("fingerprint2", []),
        ("prevent-navigation", []),
        ("window-close-if", []),
        ("prevent-dialog", []));

    static Dictionary<string, string> BuildNames(params (string Name, string[] Aliases)[] entries)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, aliases) in entries)
        {
            names[name] = name;
            foreach (var alias in aliases) names[alias] = name;
        }
        return names;
    }

    /// The library's own name for a scriptlet the lists call name (with or
    /// without ".js"); null when the library hasn't got it.
    public static string? Canonical(string name)
    {
        if (name.EndsWith(".js", StringComparison.Ordinal)) name = name[..^3];
        return Names.TryGetValue(name, out var canonical) ? canonical : null;
    }

    /// Every scriptlet the library has, by its own name.
    public static IEnumerable<string> Supported => Names.Values.Distinct();

    /// The scriptlet library, as an expression: a function taking the calls to run.
    public static string Library => _library ??= ReadLibrary();
    static string? _library;

    static string ReadLibrary()
    {
        using var stream = typeof(ScriptletFilters).Assembly.GetManifestResourceStream("Dungaw.Shield.scriptlets.js")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// Reads "+js(name, arg, 'quoted, arg', with\, comma)" into its name and
    /// arguments. An empty "+js()" gives an empty name (an exception for all).
    public static bool TryParse(string selector, out string name, out string[] args)
    {
        name = "";
        args = [];
        if (!selector.StartsWith("+js(", StringComparison.Ordinal) || !selector.EndsWith(')')) return false;
        var inner = selector[4..^1];
        if (inner.Trim().Length == 0) return true;

        var parts = new List<string>();
        int i = 0;
        while (i <= inner.Length)
        {
            while (i < inner.Length && inner[i] == ' ') i++;
            var sb = new StringBuilder();
            bool quotedDone = false;
            if (i < inner.Length && inner[i] is '\'' or '"' or '`')
            {
                char quote = inner[i];
                int j = i + 1;
                var q = new StringBuilder();
                while (j < inner.Length && inner[j] != quote)
                {
                    if (inner[j] == '\\' && j + 1 < inner.Length && inner[j + 1] == quote) j++;
                    q.Append(inner[j]);
                    j++;
                }
                // A quoted argument ends at its closing quote, then a comma or the end.
                int k = j + 1;
                while (k < inner.Length && inner[k] == ' ') k++;
                if (j < inner.Length && (k >= inner.Length || inner[k] == ','))
                {
                    parts.Add(q.ToString());
                    i = k + 1;
                    quotedDone = true;
                }
            }
            if (quotedDone) continue;
            while (i < inner.Length && inner[i] != ',')
            {
                if (inner[i] == '\\' && i + 1 < inner.Length && inner[i + 1] == ',') i++;
                sb.Append(inner[i]);
                i++;
            }
            parts.Add(sb.ToString().Trim());
            i++;
        }
        if (parts.Count == 0 || parts[0].Length == 0) return false;
        name = parts[0];
        args = parts.Skip(1).ToArray();
        return true;
    }

    // ------------------------------------------------------------ the set

    readonly Dictionary<string, List<ScriptletRule>> _specific;
    readonly Dictionary<string, HashSet<string>> _exceptions;
    readonly HashSet<string> _genericExceptions;

    ScriptletFilters(Dictionary<string, List<ScriptletRule>> specific,
        Dictionary<string, HashSet<string>> exceptions, HashSet<string> genericExceptions)
    {
        _specific = specific;
        _exceptions = exceptions;
        _genericExceptions = genericExceptions;
    }

    public bool IsEmpty => _specific.Count == 0;

    /// What a page on host runs, in the order the lists gave it. Nothing on a
    /// page where element hiding is off ($elemhide) or the site's own rules are
    /// ($specifichide): every scriptlet is a site's own rule.
    public IReadOnlyList<ScriptletCall> For(string host, PageExemption exemption = PageExemption.None)
    {
        if (host.Length == 0 || _specific.Count == 0) return [];
        if ((exemption & (PageExemption.Document | PageExemption.ElemHide | PageExemption.SpecificHide)) != 0) return [];

        var keys = Domains.SelfAndParents(host).ToList();
        if (Domains.EntityOf(host) is { } entity) keys.Add(entity);

        var off = new HashSet<string>(_genericExceptions, StringComparer.Ordinal);
        foreach (var key in keys)
            if (_exceptions.TryGetValue(key, out var set)) off.UnionWith(set);
        if (off.Contains(AllKey)) return [];

        var calls = new List<ScriptletCall>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (!_specific.TryGetValue(key, out var rules)) continue;
            foreach (var rule in rules)
            {
                if (off.Contains(rule.Key) || !seen.Add(rule.Key)) continue;
                if (rule.ExcludeDomains is { } exclude && exclude.Any(d => Domains.Matches(host, d))) continue;
                // A rule for YouTube and other sites too: on the others, not a trusted one.
                if (NeedsTrust(rule.Name) && !IsTrustedSite(host)) continue;
                calls.Add(new ScriptletCall(rule.Name, rule.Args));
            }
        }
        return calls;
    }

    /// The key of an empty "+js()": every scriptlet.
    static readonly string AllKey = new ScriptletRule("", [], null, null, true).Key;

    public sealed class Builder
    {
        readonly List<ScriptletRule> _rules = [];

        public void Add(ScriptletRule rule) => _rules.Add(rule);

        public ScriptletFilters Build()
        {
            var specific = new Dictionary<string, List<ScriptletRule>>(StringComparer.Ordinal);
            var exceptions = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var generic = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in _rules)
            {
                if (rule.IsException)
                {
                    if (rule.IncludeDomains is null) { generic.Add(rule.Key); continue; }
                    foreach (var d in rule.IncludeDomains)
                    {
                        if (!exceptions.TryGetValue(d, out var set))
                            exceptions[d] = set = new HashSet<string>(StringComparer.Ordinal);
                        set.Add(rule.Key);
                    }
                    continue;
                }
                // Filed by its sites: no need for it to keep them too.
                var filed = rule with { IncludeDomains = null };
                foreach (var d in rule.IncludeDomains!)
                {
                    if (!specific.TryGetValue(d, out var list)) specific[d] = list = [];
                    list.Add(filed);
                }
            }
            foreach (var list in specific.Values) list.TrimExcess();
            specific.TrimExcess();
            return new ScriptletFilters(specific, exceptions, generic);
        }
    }
}
