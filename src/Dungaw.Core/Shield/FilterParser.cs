using System.Text.RegularExpressions;

namespace Dungaw.Shield;

/// One element-hiding filter: example.com##.ad, ##.banner, ~example.com##.x, #@#.y
/// Procedural: for a procedural selector, its steps as JSON (ProceduralSelector); null for a plain one.
public sealed record CosmeticRule(string Selector, string[]? IncludeDomains, string[]? ExcludeDomains, bool IsException,
    string? Procedural = null);

/// Reads filter lists in Adblock Plus / uBlock Origin syntax (EasyList, EasyPrivacy,
/// uBlock filters, Peter Lowe's list, hosts files) into rules.
///
/// What it understands: network filters with anchors, wildcards and separators,
/// regex filters, @@ exceptions, the options $third-party/$1p/$3p, resource types,
/// $popup (a new tab or window a page opens), $domain=/$from=, $important,
/// $badfilter, page exceptions ($document,
/// $elemhide, $generichide, $specifichide), element hiding (##, #@#, ~domain,
/// entity domains like example.*), hosts-file lines and !#if/!#else/!#endif.
///
/// Scriptlets (example.com##+js(...)) are read too, for the ones Dungaw's
/// library has (ScriptletFilters), and $removeparam, for the page's own address
/// (QueryCleaner).
///
/// What it skips, counted as unsupported, so nothing it can't do half-does
/// something: other scriptlets, HTML filters (##^, $$), procedural cosmetic
/// filters (:has-text and friends), :style(), $removeparam on anything but
/// pages, and options that rewrite rather than block ($redirect, $csp,
/// $popunder, ...).
public static class FilterParser
{
    public enum LineKind { Ignored, Network, Cosmetic, Scriptlet, Unsupported }

    public readonly record struct Line(LineKind Kind, NetworkRule? Network = null,
        CosmeticRule? Cosmetic = null, string? BadfilterTarget = null, ScriptletRule? Scriptlet = null);

    /// Parses a whole list, honouring !#if blocks: its lines that mean something, in order.
    /// Lists share nothing while they're read, so each can be read on a thread of its own.
    /// trusted: one of uBlock's own lists, whose "trusted" scriptlets may run (on
    /// YouTube's sites only, ScriptletFilters.TrustedSites).
    /// blocksPages: a list of sites to keep away from (malware), whose rules with no
    /// type option keep the page itself from opening too, not only what pages load
    /// from it.
    public static List<Line> ParseList(string text, bool trusted = false, bool blocksPages = false)
    {
        var lines = new List<Line>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var conditions = new Stack<bool>();
        bool active = true;
        foreach (var rawLine in text.AsSpan().EnumerateLines())
        {
            var line = rawLine.Trim();
            if (line.IsEmpty) continue;

            if (line.StartsWith("!#"))
            {
                var directive = line.ToString();
                if (directive.StartsWith("!#if ", StringComparison.Ordinal))
                {
                    conditions.Push(FilterConditions.Holds(directive[5..]));
                    active = !conditions.Contains(false);
                }
                else if (directive.StartsWith("!#else", StringComparison.Ordinal) && conditions.Count > 0)
                {
                    conditions.Push(!conditions.Pop());
                    active = !conditions.Contains(false);
                }
                else if (directive.StartsWith("!#endif", StringComparison.Ordinal) && conditions.Count > 0)
                {
                    conditions.Pop();
                    active = !conditions.Contains(false);
                }
                continue;
            }
            if (!active) continue;

            if (line[0] is '!' or '[') continue;
            // A line this can't read is skipped, never the list: one that threw
            // would leave every page with nothing blocked.
            Line parsed;
            try { parsed = ParseLine(line.ToString(), names, trusted); }
            catch (Exception e) when (e is not OutOfMemoryException) { parsed = new(LineKind.Unsupported); }
            if (blocksPages && parsed is { Kind: LineKind.Network, Network: { IsException: false, Types: ResourceType.AllSubresources } rule })
                parsed = parsed with { Network = rule.WithTypes(ResourceType.AllSubresources | ResourceType.Document) };
            if (parsed.Kind != LineKind.Ignored || parsed.BadfilterTarget is not null) lines.Add(parsed);
        }
        return lines;
    }

    /// names: the site names read so far, so one named by hundreds of rules is kept once.
    /// A scriptlet uBlock keeps to trusted lists (ScriptletFilters.NeedsTrust) is
    /// unsupported unless the list is trusted and the rule names YouTube's sites.
    public static Line ParseLine(string line, HashSet<string>? names = null, bool trusted = false)
    {
        var parsed = ParseLineOf(line, names);
        if (parsed is { Kind: LineKind.Scriptlet, Scriptlet: { IsException: false } rule }
            && ScriptletFilters.NeedsTrust(rule.Name)
            && !(trusted && ScriptletFilters.NamesTrustedSites(rule.IncludeDomains)))
            return new(LineKind.Unsupported);
        // Sending you to another address than the one you opened: uBlock's own lists only.
        if (!trusted && parsed is { Kind: LineKind.Network, Network: { } network }
            && (network.UrlSkip is not null || network.UriTransform is not null))
            return new(LineKind.Unsupported);
        return parsed;
    }

    static Line ParseLineOf(string line, HashSet<string>? names)
    {
        line = line.Trim();
        if (line.Length == 0 || line[0] == '!' || line[0] == '[') return new(LineKind.Ignored);
        if (line[0] == '#' && !line.StartsWith("##", StringComparison.Ordinal)
                          && !line.StartsWith("#@#", StringComparison.Ordinal))
        {
            // "# comment" in hosts files; "#?#", "#$#" and the like are unsupported filters.
            return line.Length > 1 && line[1] is '?' or '$' or '%' or '@'
                ? new(LineKind.Unsupported)
                : new(LineKind.Ignored);
        }

        if (HostsLine(line) is { } hostsRule) return hostsRule;

        if (line.Contains("$$", StringComparison.Ordinal) || line.Contains("$@$", StringComparison.Ordinal))
            return new(LineKind.Unsupported);

        var cosmetic = FindCosmeticMarker(line);
        if (cosmetic.Index >= 0)
        {
            if (!cosmetic.Supported) return new(LineKind.Unsupported);
            return ParseCosmetic(line, cosmetic.Index, cosmetic.Length, cosmetic.Exception, names, cosmetic.Procedural);
        }
        return ParseNetwork(line, names);
    }

    // ---------------------------------------------------------------- hosts files

    static readonly Regex HostsPattern = new(
        @"^(?:0\.0\.0\.0|127\.0\.0\.1|::1?|::)\s+([^\s#]+)", RegexOptions.Compiled);

    static readonly HashSet<string> LocalHostNames = new(StringComparer.Ordinal)
    {
        "localhost", "localhost.localdomain", "local", "broadcasthost", "0.0.0.0",
        "ip6-localhost", "ip6-loopback", "ip6-localnet", "ip6-mcastprefix", "ip6-allnodes",
        "ip6-allrouters", "ip6-allhosts",
    };

    static Line? HostsLine(string line)
    {
        // Nearly no line is one, and the app, compiled ahead of time, runs a regex
        // interpreted: not for every line of every list.
        if (line[0] is not ('0' or '1' or ':')) return null;
        var m = HostsPattern.Match(line);
        if (!m.Success) return null;
        var host = m.Groups[1].Value.ToLowerInvariant();
        if (LocalHostNames.Contains(host)) return new(LineKind.Ignored);
        var text = "||" + host + "^";
        return new(LineKind.Network, new NetworkRule
        {
            Text = text,
            Pattern = UrlPattern.Parse(text),
            HostKey = host,
        });
    }

    // ---------------------------------------------------------------- cosmetic

    static readonly string[] ProceduralMarkers =
    [
        ":has-text(", ":-abp-", ":contains(", ":matches-css", ":matches-attr(", ":matches-path(",
        ":matches-prop(", ":matches-media(", ":min-text-length(", ":nth-ancestor(", ":upward(",
        ":xpath(", ":remove(", ":remove-attr(", ":remove-class(", ":style(", ":watch-attr(",
        ":others(", ":if(", ":if-not(", ":shadow(", ":spath(",
    ];

    readonly record struct Marker(int Index, int Length, bool Exception, bool Supported, bool Procedural = false);

    /// Where "##" / "#@#" / "#?#" / "#@?#" (or an unsupported cousin like "#$#")
    /// splits domains from selector.
    static Marker FindCosmeticMarker(string line)
    {
        int i = line.IndexOf('#');
        while (i >= 0 && i < line.Length - 1)
        {
            var rest = line.AsSpan(i);
            if (rest.StartsWith("##")) return new(i, 2, false, true);
            if (rest.StartsWith("#@#")) return new(i, 3, true, true);
            if (rest.StartsWith("#?#")) return new(i, 3, false, true, Procedural: true);
            if (rest.StartsWith("#@?#")) return new(i, 4, true, true, Procedural: true);
            if (rest.StartsWith("#$#") || rest.StartsWith("#%#") || rest.StartsWith("#@$#") || rest.StartsWith("#@%#")
                || rest.StartsWith("#$?#") || rest.StartsWith("#@$?#"))
                return new(i, 0, false, false);
            i = line.IndexOf('#', i + 1);
        }
        return new(-1, 0, false, false);
    }

    static Line ParseCosmetic(string line, int markerIndex, int markerLength, bool exception, HashSet<string>? names, bool procedural = false)
    {
        var selector = line[(markerIndex + markerLength)..].Trim();
        if (selector.Length == 0) return new(LineKind.Ignored);
        if (selector.StartsWith("+js(", StringComparison.Ordinal))
            return ParseScriptlet(line, markerIndex, selector, exception, names);
        if (selector[0] == '^') return new(LineKind.Unsupported);
        if (selector.Contains('{') || selector.Contains('}')) return new(LineKind.Unsupported);

        // Procedural: read into steps for the page's engine, or refused.
        string? steps = null;
        if (procedural || ProceduralSelector.LooksProcedural(selector))
        {
            steps = ProceduralSelector.Compile(selector);
            if (steps is null) return new(LineKind.Unsupported);
        }
        else if (selector.Contains(':')) // as every marker starts
            foreach (var marker in ProceduralMarkers)
                if (selector.Contains(marker, StringComparison.Ordinal)) return new(LineKind.Unsupported);

        string[]? include = null, exclude = null;
        if (markerIndex > 0)
        {
            if (!ParseDomainList(line.AsSpan(0, markerIndex), ',', names, out include, out exclude))
                return new(LineKind.Unsupported);
        }
        // A procedural selector runs on the sites it names only, as in uBlock.
        if (steps is not null && include is null && !exception) return new(LineKind.Unsupported);
        return new(LineKind.Cosmetic, Cosmetic: new CosmeticRule(selector, include, exclude, exception, steps));
    }

    /// example.com##+js(name, args...). Each needs a site: uBlock doesn't run a
    /// scriptlet everywhere, and neither does Dungaw. An exception for a
    /// scriptlet the library hasn't got has nothing to turn off.
    static Line ParseScriptlet(string line, int markerIndex, string selector, bool exception, HashSet<string>? names)
    {
        if (!ScriptletFilters.TryParse(selector, out var name, out var args))
            return new(LineKind.Unsupported);
        string canonical = "";
        if (name.Length > 0)
        {
            if (ScriptletFilters.Canonical(name) is not { } known)
                return new(exception ? LineKind.Ignored : LineKind.Unsupported);
            canonical = known;
        }
        else if (!exception) return new(LineKind.Unsupported);

        string[]? include = null, exclude = null;
        if (markerIndex > 0 && !ParseDomainList(line.AsSpan(0, markerIndex), ',', names, out include, out exclude))
            return new(LineKind.Unsupported);
        if (include is null && !exception) return new(LineKind.Unsupported);
        return new(LineKind.Scriptlet, Scriptlet: new ScriptletRule(canonical, args, include, exclude, exception));
    }

    // ---------------------------------------------------------------- network

    static Line ParseNetwork(string line, HashSet<string>? names)
    {
        bool exception = line.StartsWith("@@", StringComparison.Ordinal);
        var rest = exception ? line[2..] : line;

        var pattern = rest;
        string? options = null;
        int dollar = OptionsStart(rest);
        if (dollar >= 0)
        {
            pattern = rest[..dollar];
            options = rest[(dollar + 1)..];
        }

        bool isRegex = pattern.Length > 2 && pattern[0] == '/' && pattern[^1] == '/';
        if (!isRegex) pattern = pattern.ToLowerInvariant();

        var types = ResourceType.None;
        var excludedTypes = ResourceType.None;
        var party = Party.Any;
        var strictParty = Party.Any;
        bool important = false, badfilter = false, documentType = false, redirectOnly = false;
        string? removeParam = null, redirect = null, csp = null, urlSkip = null, uriTransform = null;
        string[]? include = null, exclude = null, toInclude = null, toExclude = null, denyAllow = null;
        List<string>? methods = null, notMethods = null;
        var exemption = PageExemption.None;
        List<string>? keptOptions = null;

        if (options is not null)
        {
            keptOptions = [];
            foreach (var raw in SplitOptions(options))
            {
                var option = raw.Trim();
                if (option.Length == 0) continue;
                bool negated = option[0] == '~';
                var name = negated ? option[1..] : option;
                string? value = null;
                int eq = name.IndexOf('=');
                if (eq >= 0) { value = name[(eq + 1)..]; name = name[..eq]; }
                name = name.ToLowerInvariant();

                if (name == "badfilter") { badfilter = true; continue; }
                keptOptions.Add(option);

                switch (name)
                {
                    case "third-party" or "3p":
                        party = negated ? Party.First : Party.Third; break;
                    case "first-party" or "1p":
                        party = negated ? Party.Third : Party.First; break;
                    case "important":
                        important = true; break;
                    case "match-case" or "reason":
                        break;
                    case "removeparam" or "queryprune":
                        // "~name" keeps only name: not supported.
                        if (negated || value?.StartsWith('~') == true) return new(LineKind.Unsupported);
                        removeParam = value ?? "";
                        break;
                    case "document" or "doc" when !exception:
                        // The page itself: not opened at all (Dungaw shows why instead),
                        // or with $removeparam, its own address cleaned.
                        documentType = true; break;
                    case "domain" or "from":
                        if (value is null || !ParseDomainList(value, '|', names, out include, out exclude))
                            return new(LineKind.Unsupported);
                        break;
                    case "all":
                        types |= ResourceType.AllSubresources | ResourceType.Popup | ResourceType.Document; break;
                    case "document" or "doc" when exception:
                        exemption |= PageExemption.Document; break;
                    case "elemhide" or "ehide" when exception:
                        exemption |= PageExemption.ElemHide; break;
                    case "generichide" or "ghide" when exception:
                        exemption |= PageExemption.GenericHide; break;
                    case "specifichide" or "shide" when exception:
                        exemption |= PageExemption.SpecificHide; break;
                    case "to":
                        if (value is null || negated || !ParseDomainList(value, '|', names, out toInclude, out toExclude))
                            return new(LineKind.Unsupported);
                        break;
                    case "denyallow":
                        if (value is null || negated || !ParseDomainList(value, '|', names, out denyAllow, out var notDenied) || notDenied is not null)
                            return new(LineKind.Unsupported);
                        break;
                    case "method":
                        if (value is null || negated) return new(LineKind.Unsupported);
                        foreach (var m in value.Split('|'))
                        {
                            bool not = m.StartsWith('~');
                            var method = (not ? m[1..] : m).Trim().ToUpperInvariant();
                            if (method is not ("CONNECT" or "DELETE" or "GET" or "HEAD" or "OPTIONS" or "PATCH" or "POST" or "PUT"))
                                return new(LineKind.Unsupported);
                            (not ? notMethods ??= [] : methods ??= []).Add(method);
                        }
                        break;
                    case "strict1p" or "strict3p":
                        if (negated) return new(LineKind.Unsupported);
                        strictParty = name == "strict1p" ? Party.First : Party.Third; break;
                    case "redirect" or "redirect-rule":
                        // An exception for a redirect, or redirect=none, only changes which
                        // stand-in is given: the request stays blocked as it was.
                        if (exception || value is null || StandIns.Normalize(value) == "none") return new(LineKind.Ignored);
                        if (!StandIns.IsKnown(value)) return new(LineKind.Unsupported);
                        redirect = StandIns.Normalize(value);
                        redirectOnly = name == "redirect-rule";
                        break;
                    case "csp":
                        if (negated || (!exception && string.IsNullOrWhiteSpace(value))) return new(LineKind.Unsupported);
                        csp = value ?? ""; break;
                    case "urlskip" or "uritransform":
                        if (negated || exception || string.IsNullOrWhiteSpace(value)) return new(LineKind.Unsupported);
                        if (name == "urlskip") urlSkip = value; else uriTransform = value;
                        break;
                    default:
                        var type = TypeNamed(name);
                        if (type == ResourceType.None) return new(LineKind.Unsupported);
                        if (negated) excludedTypes |= type; else types |= type;
                        break;
                }
            }
        }

        if (removeParam is not null)
        {
            // With no type, the page's own address; with types, the requests of those
            // kinds a page makes (QueryCleaner), and the page's too with $doc.
            if (excludedTypes != ResourceType.None || exemption != PageExemption.None) return new(LineKind.Unsupported);
            types = types == ResourceType.None ? ResourceType.Document
                : (types & ResourceType.AllSubresources) | (documentType ? ResourceType.Document : 0);
            if (types == ResourceType.None) return new(LineKind.Unsupported);
        }
        else if (urlSkip is not null || uriTransform is not null)
        {
            // Only a page's own address is skipped or rewritten, as it's opened.
            if (!documentType && types != ResourceType.None) return new(LineKind.Unsupported);
            types = ResourceType.Document;
        }
        else if (csp is not null)
        {
            // A policy for pages (and the frames in them).
            types = ResourceType.Document | ResourceType.Subdocument;
        }
        else if (documentType) types |= ResourceType.Document;

        if (types == ResourceType.None) types = ResourceType.AllSubresources;
        types &= ~excludedTypes;
        if (types == ResourceType.None && exemption == PageExemption.None) return new(LineKind.Unsupported);

        var urlPattern = UrlPattern.Parse(pattern);
        var text = (exception ? "@@" : "") + pattern
            + (keptOptions is { Count: > 0 } ? "$" + string.Join(',', keptOptions) : "");

        var rule = new NetworkRule
        {
            Text = text,
            Pattern = urlPattern,
            IsException = exception,
            Important = important,
            Types = types,
            Party = party,
            IncludeDomains = include,
            ExcludeDomains = exclude,
            Exemption = exemption,
            HostKey = PureHost(urlPattern),
            RemoveParam = removeParam,
            ToInclude = toInclude,
            ToExclude = toExclude,
            DenyAllow = denyAllow,
            Methods = methods?.ToArray(),
            NotMethods = notMethods?.ToArray(),
            StrictParty = strictParty,
            Redirect = redirect,
            RedirectOnly = redirectOnly,
            Csp = csp,
            UrlSkip = urlSkip,
            UriTransform = uriTransform,
        };
        return badfilter
            ? new(LineKind.Ignored, BadfilterTarget: text)
            : new(LineKind.Network, rule);
    }

    /// A filter's options, split at the commas between them: "\," is a comma
    /// inside a value (a $csp policy, a $uritransform regex).
    static List<string> SplitOptions(string options)
    {
        var parts = new List<string>();
        var current = new System.Text.StringBuilder();
        for (int i = 0; i < options.Length; i++)
        {
            char c = options[i];
            if (c == '\\' && i + 1 < options.Length && options[i + 1] == ',') { current.Append(','); i++; continue; }
            if (c == ',') { parts.Add(current.ToString()); current.Clear(); continue; }
            current.Append(c);
        }
        parts.Add(current.ToString());
        return parts;
    }

    /// Where a filter's options start (its "$"); -1 when it has none. A filter that
    /// starts with "/" may be a regex, with a "$" of its own, and any filter may
    /// have options that hold one (urlskip=/x(.+)$/, header=etag:/x$/): with more
    /// than one "$", it's the first with an option's name after it. Taken as one
    /// long regex instead, such a filter was tried against every request, matched
    /// the wrong ones or timed out.
    static int OptionsStart(string filter)
    {
        int last = filter.LastIndexOf('$');
        if (last < 0) return -1;
        if (filter[0] != '/' && filter.IndexOf('$') == last) return last;
        for (int at = filter.IndexOf('$'); at >= 0; at = filter.IndexOf('$', at + 1))
        {
            int start = at + 1;
            if (start < filter.Length && filter[start] == '~') start++;
            int end = start;
            while (end < filter.Length && (char.IsAsciiLetterOrDigit(filter[end]) || filter[end] == '-')) end++;
            if ((end == filter.Length || filter[end] is ',' or '=')
                && OptionNames.Contains(filter[start..end].ToLowerInvariant())) return at;
        }
        if (filter[0] != '/') return last;
        return filter.LastIndexOf('/') > last ? -1 : last;
    }

    /// Every option the lists use, whether or not it's supported here.
    static readonly HashSet<string> OptionNames = new(StringComparer.Ordinal)
    {
        "third-party", "3p", "first-party", "1p", "strict3p", "strict1p", "important", "badfilter",
        "match-case", "reason", "document", "doc", "elemhide", "ehide", "generichide", "ghide",
        "specifichide", "shide", "all", "domain", "from", "to", "denyallow", "method",
        "header", "ipaddress", "requestheader", "responseheader", "redirect", "redirect-rule", "rewrite", "replace",
        "csp", "permissions", "removeparam", "queryprune", "urlskip", "uritransform", "popup", "popunder",
        "inline-script", "inline-font", "cname", "empty", "mp4", "webrtc", "script", "image",
        "stylesheet", "css", "xmlhttprequest", "xhr", "subdocument", "frame", "font", "media",
        "websocket", "ping", "beacon", "object", "object-subrequest", "other",
    };

    /// "example.com" for ||example.com^ (or ||example.com^|), else null.
    static string? PureHost(UrlPattern pattern)
    {
        if (pattern.IsRegex || pattern.Left != UrlPattern.Anchor.Domain) return null;
        var body = pattern.Body;
        if (body.Length < 2 || body[^1] != '^') return null;
        var host = body[..^1];
        foreach (var c in host)
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_')) return null;
        return host.Length == 0 || host[0] == '.' ? null : host;
    }

    static ResourceType TypeNamed(string name) => name switch
    {
        "script" => ResourceType.Script,
        "image" => ResourceType.Image,
        "stylesheet" or "css" => ResourceType.Stylesheet,
        "xmlhttprequest" or "xhr" => ResourceType.XmlHttpRequest,
        "subdocument" or "frame" => ResourceType.Subdocument,
        "font" => ResourceType.Font,
        "media" => ResourceType.Media,
        "websocket" => ResourceType.WebSocket,
        "ping" or "beacon" => ResourceType.Ping,
        "object" or "object-subrequest" => ResourceType.Object,
        "other" => ResourceType.Other,
        "popup" => ResourceType.Popup,
        "popunder" => ResourceType.Popunder,
        _ => ResourceType.None,
    };

    /// "a.com|~b.com" (network) or "a.com,~b.com" (cosmetic). Regex domains are not supported.
    static bool ParseDomainList(ReadOnlySpan<char> list, char separator, HashSet<string>? names,
        out string[]? include, out string[]? exclude)
    {
        List<string>? inc = null, exc = null;
        foreach (var part in list.Split(separator))
        {
            var d = list[part].Trim();
            if (d.IsEmpty) continue;
            bool negated = d[0] == '~';
            if (negated) d = d[1..];
            if (d.IsEmpty || d[0] == '/') { include = exclude = null; return false; }
            (negated ? exc ??= [] : inc ??= []).Add(Name(d, names));
        }
        include = inc?.ToArray();
        exclude = exc?.ToArray();
        return true;
    }

    /// A site's name in lower case: the one already in names, if it's there.
    static string Name(ReadOnlySpan<char> name, HashSet<string>? names)
    {
        if (names is not null && names.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out var known)) return known;
        var lower = name.ToString().ToLowerInvariant();
        names?.Add(lower);
        return lower;
    }
}
