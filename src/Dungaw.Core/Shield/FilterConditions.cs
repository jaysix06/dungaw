namespace Dungaw.Shield;

/// uBlock's "!#if" conditions, read as uBlock Origin on Edge would, so lists give
/// their Chromium flavour: a condition of these names, "!", "&&", "||" and
/// brackets. Anything else is no. Used when a list is downloaded (FilterLists)
/// and again when it is read (FilterParser).
public static class FilterConditions
{
    static readonly HashSet<string> TrueTokens = new(StringComparer.Ordinal)
    {
        "env_chromium", "env_edge", "ext_ublock", "cap_user_stylesheet",
    };

    /// Whether the condition after "!#if " is true; a malformed one is false.
    public static bool Holds(string expression)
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
