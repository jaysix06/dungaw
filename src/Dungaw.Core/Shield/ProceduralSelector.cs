using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Dungaw.Shield;

/// Procedural hiding: selectors no stylesheet can express, because they pick an
/// element by its text (:has-text), by what's inside it (:has with one of these
/// in it), by its computed style (:matches-css), its attributes (:matches-attr),
/// an XPath (:xpath), or step up from what they found (:upward), and may remove
/// it or its attributes rather than hide it (:remove, :remove-attr, :remove-class).
///
/// Read here into steps, as JSON, for the page script's engine
/// (CosmeticFilters.ProceduralScript) to run in the page as it changes:
///   [{"css": "div.post"}, {"op": "has-text", "arg": "Sponsored"}, {"op": "upward", "n": 2}]
/// A selector with an operator this doesn't know is refused (null), and counted
/// as unsupported: :style, :matches-prop, :others, :shadow and the like.
public static partial class ProceduralSelector
{
    /// The operators that make a selector procedural, by the names the lists use.
    static readonly HashSet<string> Operators = new(StringComparer.Ordinal)
    {
        "has-text", "contains", "-abp-contains", "has", "-abp-has", "if", "not", "if-not",
        "upward", "nth-ancestor", "xpath", "matches-css", "matches-css-before", "matches-css-after",
        "matches-attr", "matches-path", "min-text-length", "watch-attr", "remove", "remove-attr", "remove-class",
    };

    /// Procedural operators no engine here understands: the selector is refused.
    static readonly HashSet<string> Refused = new(StringComparer.Ordinal)
    {
        "style", "matches-prop", "others", "shadow", "spath", "matches-media", "-abp-properties", "properties", "watch-attrs",
    };

    /// Operators every engine has natively (:has, :not), procedural only when what's
    /// inside them is.
    static readonly HashSet<string> NativeToo = new(StringComparer.Ordinal) { "has", "not" };

    /// Whether a selector uses any procedural operator (known or not).
    public static bool LooksProcedural(string selector)
    {
        if (!selector.Contains(':')) return false;
        foreach (Match m in OperatorName().Matches(selector))
        {
            var name = m.Groups[1].Value.ToLowerInvariant();
            if (Refused.Contains(name)) return true;
            if (Operators.Contains(name) && !NativeToo.Contains(name)) return true;
        }
        return false;
    }

    [GeneratedRegex(@":(-?[a-zA-Z][-a-zA-Z0-9]*)\(")]
    private static partial Regex OperatorName();

    /// The steps for a selector, as JSON; null when it can't be run here.
    public static string? Compile(string selector)
    {
        try { return Steps(selector.Trim(), nested: false)?.ToJsonString(); }
        catch (Exception e) when (e is ArgumentException or FormatException) { return null; }
    }

    static JsonArray? Steps(string s, bool nested)
    {
        var steps = new JsonArray();
        int cssStart = 0, i = 0;
        bool acted = false;

        bool Flush(int end)
        {
            var segment = s[cssStart..end];
            if (steps.Count == 0)
            {
                steps.Add(new JsonObject { ["css"] = segment.Trim() });
                return true;
            }
            if (segment.Trim().Length == 0) return true;
            if (acted) return false; // nothing after :remove() and the like
            var (compound, rest) = SplitCompound(segment);
            steps.Add(new JsonObject { ["spath"] = compound, ["rest"] = rest });
            return true;
        }

        while (i < s.Length)
        {
            char c = s[i];
            if (c is '"' or '\'') { i = SkipQuoted(s, i); if (i < 0) return null; continue; }
            if (c == '[') { i = Close(s, i, '[', ']'); if (i < 0) return null; i++; continue; }
            if (c == '(') { i = Close(s, i, '(', ')'); if (i < 0) return null; i++; continue; }
            if (c != ':') { i++; continue; }
            if (i + 1 < s.Length && s[i + 1] == ':') { i += 2; continue; } // ::before
            int j = i + 1;
            while (j < s.Length && (char.IsAsciiLetterOrDigit(s[j]) || s[j] == '-')) j++;
            var name = s[(i + 1)..j].ToLowerInvariant();
            if (j >= s.Length || s[j] != '(') { i = j; continue; }
            int close = Close(s, j, '(', ')');
            if (close < 0) return null;
            var arg = s[(j + 1)..close];
            if (Refused.Contains(name)) return null;
            bool procedural = Operators.Contains(name) && (!NativeToo.Contains(name) || LooksProcedural(arg));
            if (!procedural) { i = close + 1; continue; }
            if (acted || !Flush(i)) return null;
            var step = Step(name, arg);
            if (step is null) return null;
            acted = step.ContainsKey("action");
            if (acted && nested) return null;
            steps.Add(step);
            i = close + 1;
            cssStart = i;
        }
        if (!Flush(s.Length)) return null;
        // Something to start from: a selector, or an XPath of its own.
        var first = steps[0]!.AsObject();
        if (first["css"]!.GetValue<string>().Length == 0 && !nested
            && !(steps.Count > 1 && steps[1] is JsonObject { } second && second["op"]?.GetValue<string>() == "xpath"))
            return null;
        return steps;
    }

    static JsonObject? Step(string name, string arg)
    {
        var text = Unquote(arg.Trim());
        switch (name)
        {
            case "has-text" or "contains" or "-abp-contains":
                return text.Length == 0 ? null : new JsonObject { ["op"] = "has-text", ["arg"] = text };
            case "has" or "-abp-has" or "if":
                return Steps(arg.Trim(), nested: true) is { } inside ? new JsonObject { ["op"] = "has", ["sel"] = inside } : null;
            case "not" or "if-not":
                return Steps(arg.Trim(), nested: true) is { } but ? new JsonObject { ["op"] = "not", ["sel"] = but } : null;
            case "upward" or "nth-ancestor":
                if (int.TryParse(text, out var n)) return n is >= 1 and <= 256 ? new JsonObject { ["op"] = "upward", ["n"] = n } : null;
                return name == "upward" && text.Length > 0 && !LooksProcedural(text) ? new JsonObject { ["op"] = "upward", ["sel"] = text } : null;
            case "xpath":
                return text.Length == 0 ? null : new JsonObject { ["op"] = "xpath", ["arg"] = text };
            case "matches-css" or "matches-css-before" or "matches-css-after":
            {
                int colon = text.IndexOf(':');
                if (colon <= 0) return null;
                var pseudo = name == "matches-css-before" ? "::before" : name == "matches-css-after" ? "::after" : null;
                var property = text[..colon].Trim();
                var value = text[(colon + 1)..].Trim();
                // matches-css(before, content: ...) is the newer way to name the pseudo-element.
                if (pseudo is null && property is "before" or "after" && value.Contains(':'))
                {
                    pseudo = "::" + property;
                    colon = value.IndexOf(':');
                    property = value[..colon].Trim();
                    value = value[(colon + 1)..].Trim();
                }
                return new JsonObject { ["op"] = "matches-css", ["pseudo"] = pseudo, ["prop"] = property, ["value"] = Unquote(value) };
            }
            case "matches-attr":
            {
                var m = AttrTest().Match(arg);
                if (!m.Success) return null;
                return new JsonObject
                {
                    ["op"] = "matches-attr",
                    ["name"] = Unquote(m.Groups[1].Value),
                    ["value"] = m.Groups[2].Success ? Unquote(m.Groups[2].Value) : null,
                };
            }
            case "matches-path":
                return text.Length == 0 ? null : new JsonObject { ["op"] = "matches-path", ["arg"] = text };
            case "min-text-length":
                return int.TryParse(text, out var length) && length >= 0 ? new JsonObject { ["op"] = "min-text-length", ["n"] = length } : null;
            case "watch-attr":
            {
                // Cast, not Add(string): the generic Add needs reflection, which the
                // app (built ahead of time) doesn't have.
                var names = new JsonArray([.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(a => (JsonNode?)a)]);
                return new JsonObject { ["op"] = "watch-attr", ["attrs"] = names };
            }
            case "remove":
                return text.Length == 0 ? new JsonObject { ["action"] = "remove" } : null;
            case "remove-attr" or "remove-class":
                return text.Length == 0 ? null : new JsonObject { ["action"] = name, ["arg"] = text };
        }
        return null;
    }

    [GeneratedRegex("""^\s*("(?:[^"\\]|\\.)*"|/(?:[^/\\]|\\.)+/[a-z]*|[^=\s"]+)\s*(?:=\s*("(?:[^"\\]|\\.)*"|/(?:[^/\\]|\\.)+/[a-z]*|\S+))?\s*$""")]
    private static partial Regex AttrTest();

    /// A segment after an operator: the part that still describes the same element
    /// (".ad", "[data-x]") and what comes after a combinator (" > span").
    static (string Compound, string After) SplitCompound(string segment)
    {
        int i = 0;
        while (i < segment.Length)
        {
            char c = segment[i];
            if (c is ' ' or '>' or '+' or '~' or '\t') break;
            if (c is '"' or '\'') { i = SkipQuoted(segment, i); if (i < 0) return (segment, ""); continue; }
            if (c == '[') { i = Close(segment, i, '[', ']'); if (i < 0) return (segment, ""); i++; continue; }
            if (c == '(') { i = Close(segment, i, '(', ')'); if (i < 0) return (segment, ""); i++; continue; }
            i++;
        }
        return (segment[..i], segment[i..].TrimEnd());
    }

    /// The index after a quoted string starting at start; -1 if it never closes.
    static int SkipQuoted(string s, int start)
    {
        char quote = s[start];
        for (int i = start + 1; i < s.Length; i++)
        {
            if (s[i] == '\\') { i++; continue; }
            if (s[i] == quote) return i + 1;
        }
        return -1;
    }

    /// Where the bracket opened at start closes, past quotes and brackets inside it; -1 if never.
    static int Close(string s, int start, char open, char close)
    {
        int depth = 0;
        for (int i = start; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\') { i++; continue; }
            if (c is '"' or '\'') { int after = SkipQuoted(s, i); if (after < 0) return -1; i = after - 1; continue; }
            // A regex argument (/.../) may hold brackets of its own.
            if (c == '/' && open == '(' && i == start + 1)
            {
                int end = s.IndexOf('/', i + 1);
                while (end > 0 && s[end - 1] == '\\') end = s.IndexOf('/', end + 1);
                if (end > 0) { i = end; continue; }
            }
            if (c == open) depth++;
            else if (c == close && --depth == 0) return i;
        }
        return -1;
    }

    static string Unquote(string s) =>
        s.Length >= 2 && (s[0] == '"' && s[^1] == '"' || s[0] == '\'' && s[^1] == '\'') ? s[1..^1].Replace("\\\"", "\"").Replace("\\'", "'") : s;
}
