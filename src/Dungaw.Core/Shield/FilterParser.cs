using System.Text.RegularExpressions;

namespace Dungaw.Shield;

/// One element-hiding filter: example.com##.ad, ##.banner, ~example.com##.x, #@#.y
public sealed record CosmeticRule(string Selector, string[]? IncludeDomains, string[]? ExcludeDomains, bool IsException);

/// Reads filter lists in Adblock Plus / uBlock Origin syntax (EasyList, EasyPrivacy,
/// uBlock filters, Peter Lowe's list, hosts files) into rules.
///
/// What it understands: network filters with anchors, wildcards and separators,
/// regex filters, @@ exceptions, the options $third-party/$1p/$3p, resource types,
/// $domain=/$from=, $important, $badfilter, page exceptions ($document,
/// $elemhide, $generichide, $specifichide), element hiding (##, #@#, ~domain,
/// entity domains like example.*), hosts-file lines and !#if/!#else/!#endif.
///
/// What it skips, counted as unsupported, so nothing it can't do half-does
/// something: scriptlets (##+js), HTML filters (##^, $$), procedural cosmetic
/// filters (:has-text and friends), :style(), and options that rewrite rather
/// than block ($redirect, $removeparam, $csp, $popup, ...).
public static class FilterParser
{
    public enum LineKind { Ignored, Network, Cosmetic, Unsupported }

    public readonly record struct Line(LineKind Kind, NetworkRule? Network = null,
        CosmeticRule? Cosmetic = null, string? BadfilterTarget = null);

    /// Parses a whole list, honouring !#if blocks, into builder.
    public static void ParseList(string text, FilterSetBuilder builder)
    {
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
                    conditions.Push(Preprocessor.Evaluate(directive[5..]));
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

            builder.Add(ParseLine(line.ToString()));
        }
    }

    public static Line ParseLine(string line)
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
            return ParseCosmetic(line, cosmetic.Index, cosmetic.Length, cosmetic.Exception);
        }
        return ParseNetwork(line);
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

    readonly record struct Marker(int Index, int Length, bool Exception, bool Supported);

    /// Where "##" / "#@#" (or an unsupported cousin like "#?#") splits domains from selector.
    static Marker FindCosmeticMarker(string line)
    {
        int i = line.IndexOf('#');
        while (i >= 0 && i < line.Length - 1)
        {
            var rest = line.AsSpan(i);
            if (rest.StartsWith("##")) return new(i, 2, false, true);
            if (rest.StartsWith("#@#")) return new(i, 3, true, true);
            if (rest.StartsWith("#?#") || rest.StartsWith("#$#") || rest.StartsWith("#%#")
                || rest.StartsWith("#@?#") || rest.StartsWith("#@$#") || rest.StartsWith("#@%#")
                || rest.StartsWith("#$?#") || rest.StartsWith("#@$?#"))
                return new(i, 0, false, false);
            i = line.IndexOf('#', i + 1);
        }
        return new(-1, 0, false, false);
    }

    static Line ParseCosmetic(string line, int markerIndex, int markerLength, bool exception)
    {
        var selector = line[(markerIndex + markerLength)..].Trim();
        if (selector.Length == 0) return new(LineKind.Ignored);
        if (selector.StartsWith("+js(", StringComparison.Ordinal) || selector[0] == '^')
            return new(LineKind.Unsupported);
        if (selector.Contains('{') || selector.Contains('}')) return new(LineKind.Unsupported);
        foreach (var marker in ProceduralMarkers)
            if (selector.Contains(marker, StringComparison.Ordinal)) return new(LineKind.Unsupported);

        string[]? include = null, exclude = null;
        if (markerIndex > 0)
        {
            if (!ParseDomainList(line[..markerIndex], ',', out include, out exclude))
                return new(LineKind.Unsupported);
        }
        return new(LineKind.Cosmetic, Cosmetic: new CosmeticRule(selector, include, exclude, exception));
    }

    // ---------------------------------------------------------------- network

    static Line ParseNetwork(string line)
    {
        bool exception = line.StartsWith("@@", StringComparison.Ordinal);
        var rest = exception ? line[2..] : line;

        var pattern = rest;
        string? options = null;
        int dollar = rest.LastIndexOf('$');
        if (dollar >= 0)
        {
            bool insideRegex = rest.StartsWith('/') && rest.LastIndexOf('/') > dollar;
            if (!insideRegex)
            {
                pattern = rest[..dollar];
                options = rest[(dollar + 1)..];
            }
        }

        bool isRegex = pattern.Length > 2 && pattern[0] == '/' && pattern[^1] == '/';
        if (!isRegex) pattern = pattern.ToLowerInvariant();

        var types = ResourceType.None;
        var excludedTypes = ResourceType.None;
        var party = Party.Any;
        bool important = false, badfilter = false;
        string[]? include = null, exclude = null;
        var exemption = PageExemption.None;
        var keptOptions = new List<string>();

        if (options is not null)
        {
            foreach (var raw in options.Split(','))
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
                    case "domain" or "from":
                        if (value is null || !ParseDomainList(value, '|', out include, out exclude))
                            return new(LineKind.Unsupported);
                        break;
                    case "all":
                        types |= ResourceType.AllSubresources; break;
                    case "document" or "doc" when exception:
                        exemption |= PageExemption.Document; break;
                    case "elemhide" or "ehide" when exception:
                        exemption |= PageExemption.ElemHide; break;
                    case "generichide" or "ghide" when exception:
                        exemption |= PageExemption.GenericHide; break;
                    case "specifichide" or "shide" when exception:
                        exemption |= PageExemption.SpecificHide; break;
                    default:
                        var type = TypeNamed(name);
                        if (type == ResourceType.None) return new(LineKind.Unsupported);
                        if (negated) excludedTypes |= type; else types |= type;
                        break;
                }
            }
        }

        if (types == ResourceType.None) types = ResourceType.AllSubresources;
        types &= ~excludedTypes;
        if (types == ResourceType.None && exemption == PageExemption.None) return new(LineKind.Unsupported);

        var urlPattern = UrlPattern.Parse(pattern);
        var text = (exception ? "@@" : "") + pattern
            + (keptOptions.Count > 0 ? "$" + string.Join(',', keptOptions) : "");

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
        };
        return badfilter
            ? new(LineKind.Ignored, BadfilterTarget: text)
            : new(LineKind.Network, rule);
    }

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
        _ => ResourceType.None,
    };

    /// "a.com|~b.com" (network) or "a.com,~b.com" (cosmetic). Regex domains are not supported.
    static bool ParseDomainList(string list, char separator, out string[]? include, out string[]? exclude)
    {
        List<string>? inc = null, exc = null;
        foreach (var raw in list.Split(separator))
        {
            var d = raw.Trim().ToLowerInvariant();
            if (d.Length == 0) continue;
            bool negated = d[0] == '~';
            if (negated) d = d[1..];
            if (d.Length == 0 || d[0] == '/') { include = exclude = null; return false; }
            if (negated) (exc ??= new List<string>()).Add(d);
            else (inc ??= new List<string>()).Add(d);
        }
        include = inc?.ToArray();
        exclude = exc?.ToArray();
        return true;
    }

    // ---------------------------------------------------------------- !#if

    /// Evaluates uBlock's !#if conditions as uBlock on a Chromium browser would,
    /// so lists give us their Chromium flavour.
    static class Preprocessor
    {
        static readonly HashSet<string> TrueTokens = new(StringComparer.Ordinal)
        {
            "env_chromium", "ext_ublock", "cap_user_stylesheet",
        };

        public static bool Evaluate(string expression)
        {
            int pos = 0;
            var tokens = Tokenize(expression);
            try { return Or(tokens, ref pos); }
            catch (InvalidOperationException) { return false; }
        }

        static List<string> Tokenize(string s)
        {
            var tokens = new List<string>();
            int i = 0;
            while (i < s.Length)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c is '(' or ')' or '!') { tokens.Add(c.ToString()); i++; continue; }
                if (i + 1 < s.Length && (s.AsSpan(i, 2) is "&&" || s.AsSpan(i, 2) is "||"))
                {
                    tokens.Add(s.Substring(i, 2)); i += 2; continue;
                }
                int start = i;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                if (i == start) throw new InvalidOperationException();
                tokens.Add(s[start..i]);
            }
            return tokens;
        }

        static bool Or(List<string> t, ref int p)
        {
            bool value = And(t, ref p);
            while (p < t.Count && t[p] == "||") { p++; value |= And(t, ref p); }
            return value;
        }

        static bool And(List<string> t, ref int p)
        {
            bool value = Unary(t, ref p);
            while (p < t.Count && t[p] == "&&") { p++; value &= Unary(t, ref p); }
            return value;
        }

        static bool Unary(List<string> t, ref int p)
        {
            if (p >= t.Count) throw new InvalidOperationException();
            var token = t[p++];
            if (token == "!") return !Unary(t, ref p);
            if (token == "(")
            {
                bool value = Or(t, ref p);
                if (p >= t.Count || t[p] != ")") throw new InvalidOperationException();
                p++;
                return value;
            }
            return TrueTokens.Contains(token);
        }
    }
}
