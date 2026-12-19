using System.Text.RegularExpressions;

namespace Dungaw.Shield;

/// The address part of a network filter, in Adblock Plus / uBlock syntax:
///   ||host   at the start of the host or of one of its subdomains
///   |        at the very start (or, at the end, the very end) of the URL
///   *        anything
///   ^        a separator: anything but a letter, digit or _ - . %, or the end
///   /re/     a regular expression
/// Matching is on the lower-case URL, without building a regex for the common case.
public sealed class UrlPattern
{
    public enum Anchor { None, Start, Domain }

    public Anchor Left { get; }
    public bool Right { get; }
    readonly string[] _segments;
    readonly string? _regexSource;
    Regex? _regex;
    bool _regexFailed;

    public string Body { get; }
    public bool IsRegex => _regexSource is not null;

    UrlPattern(Anchor left, bool right, string body, string? regexSource)
    {
        Left = left;
        Right = right;
        Body = body;
        _regexSource = regexSource;
        _regexText = regexSource is null ? null : RequiredText(regexSource);
        _segments = regexSource is null
            ? body.Split('*', StringSplitOptions.RemoveEmptyEntries)
            : [];
    }

    /// Text every URL the regex matches must contain, looked for before the regex
    /// is run: most /regex/ rules have no token to file them under, so every
    /// request meets them, and looking for a word is far quicker than running one.
    readonly string? _regexText;

    /// The longest run of plain characters (at least 3) that the regex needs
    /// wherever it matches: outside any group or [class], with no | at the top
    /// level, a character followed by ?, * or {..} left out. Null when it has none,
    /// or when it can't be sure (the regex is then always run).
    internal static string? RequiredText(string regex)
    {
        string? best = null;
        var run = new System.Text.StringBuilder();
        void End()
        {
            if (run.Length >= 3 && (best is null || run.Length > best.Length)) best = run.ToString();
            run.Clear();
        }
        int depth = 0;
        for (int i = 0; i < regex.Length; i++)
        {
            char c = regex[i];
            if (c == '[')
            {
                End();
                // Skip the class: to its ], past escapes (and a ] straight after [ or [^).
                int j = i + 1;
                if (j < regex.Length && regex[j] == '^') j++;
                if (j < regex.Length && regex[j] == ']') j++;
                while (j < regex.Length && regex[j] != ']') j += regex[j] == '\\' ? 2 : 1;
                if (j >= regex.Length) return null;
                i = j;
                continue;
            }
            if (c == '(') { End(); depth++; continue; }
            if (c == ')') { End(); if (--depth < 0) return null; continue; }
            if (c == '\\')
            {
                if (i + 1 >= regex.Length) return null;
                char e = regex[++i];
                // An escaped punctuation mark is itself; \d, \w, \b, \x.. and the like aren't plain text.
                if (depth == 0 && !char.IsAsciiLetterOrDigit(e)) { AddPlain(e, ref i); continue; }
                End();
                continue;
            }
            if (c == '|')
            {
                if (depth == 0) return null; // either side may match: nothing is required
                continue;
            }
            if (depth > 0) continue;
            if (c is '.' or '^' or '$' or '*' or '+' or '?' or '{' or '}') { End(); continue; }
            AddPlain(c, ref i);
        }
        End();
        return depth == 0 ? best : null;

        // c is a plain character in the run, unless what follows makes it optional
        // or repeatable, which ends the run (with c, if it is still required once).
        void AddPlain(char c, ref int i)
        {
            char next = i + 1 < regex.Length ? regex[i + 1] : '\0';
            if (next is '?' or '*' || next == '{') { End(); return; }
            run.Append(c);
            if (next == '+') End();
        }
    }

    /// pattern must already be lower case and have its $options removed.
    public static UrlPattern Parse(string pattern)
    {
        if (pattern.Length > 2 && pattern[0] == '/' && pattern[^1] == '/')
            return new UrlPattern(Anchor.None, false, pattern, pattern[1..^1]);

        var left = Anchor.None;
        int start = 0;
        if (pattern.StartsWith("||", StringComparison.Ordinal)) { left = Anchor.Domain; start = 2; }
        else if (pattern.StartsWith('|')) { left = Anchor.Start; start = 1; }

        bool right = false;
        int end = pattern.Length;
        if (end > start && pattern[end - 1] == '|') { right = true; end--; }

        var body = pattern[start..end];
        // A wildcard at either end undoes the anchor on that side.
        if (body.StartsWith('*'))
        {
            body = body.TrimStart('*');
            if (left == Anchor.Start) left = Anchor.None;
        }
        if (body.EndsWith('*'))
        {
            body = body.TrimEnd('*');
            right = false;
        }
        return new UrlPattern(left, right, body, null);
    }

    public bool Matches(Request request) => Matches(request.Url, request.HostStart, request.HostEnd);

    public bool Matches(string url, int hostStart, int hostEnd)
    {
        if (_regexSource is not null) return MatchesRegex(url);
        if (_segments.Length == 0) return true;

        switch (Left)
        {
            case Anchor.Start:
                return MatchFrom(url, 0);
            case Anchor.Domain:
                if (hostEnd <= hostStart) return false;
                if (MatchFrom(url, hostStart)) return true;
                for (int i = hostStart + 1; i < hostEnd; i++)
                    if (url[i - 1] == '.' && MatchFrom(url, i)) return true;
                return false;
            default:
                return MatchRest(url, 0, 0);
        }
    }

    /// The first segment must start exactly at start.
    bool MatchFrom(string url, int start)
    {
        int end = SegmentAt(url, start, _segments[0]);
        if (end < 0) return false;
        if (_segments.Length == 1) return !Right || end == url.Length;
        return MatchRest(url, end, 1);
    }

    /// Segments from index on may start anywhere at or after from. Taking the
    /// leftmost match of each is always right for '*'-separated globs.
    bool MatchRest(string url, int from, int index)
    {
        for (; index < _segments.Length - 1; index++)
        {
            int end = Find(url, from, _segments[index]);
            if (end < 0) return false;
            from = end;
        }
        var last = _segments[^1];
        if (!Right) return Find(url, from, last) >= 0;
        for (int p = Math.Max(from, url.Length - last.Length); p <= url.Length; p++)
            if (SegmentAt(url, p, last) == url.Length) return true;
        return false;
    }

    /// The end of the match of the first occurrence of segment at or after from; -1 if none.
    static int Find(string url, int from, string segment)
    {
        int caret = segment.IndexOf('^');
        if (caret < 0)
        {
            int at = url.IndexOf(segment, from, StringComparison.Ordinal);
            return at < 0 ? -1 : at + segment.Length;
        }
        if (caret == 0)
        {
            for (int p = from; p <= url.Length; p++)
            {
                int end = SegmentAt(url, p, segment);
                if (end >= 0) return end;
            }
            return -1;
        }
        var literal = segment[..caret];
        int pos = from;
        while (pos <= url.Length)
        {
            int at = url.IndexOf(literal, pos, StringComparison.Ordinal);
            if (at < 0) return -1;
            int end = SegmentAt(url, at, segment);
            if (end >= 0) return end;
            pos = at + 1;
        }
        return -1;
    }

    /// The end of segment matched at position p; -1 if it doesn't match there.
    static int SegmentAt(string url, int p, string segment)
    {
        int i = p;
        foreach (char c in segment)
        {
            if (i >= url.Length)
            {
                if (c == '^') continue; // a separator also matches the end of the URL
                return -1;
            }
            if (c == '^')
            {
                if (!IsSeparator(url[i])) return -1;
                i++;
            }
            else
            {
                if (url[i] != c) return -1;
                i++;
            }
        }
        return i;
    }

    public static bool IsSeparator(char c) =>
        !(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-' or '.' or '%')
        && c < 0x80;

    bool MatchesRegex(string url)
    {
        if (_regexFailed) return false;
        if (_regexText is not null && !url.Contains(_regexText, StringComparison.Ordinal)) return false;
        try
        {
            // The limit stops a pattern that runs away; a match takes microseconds.
            // Not much lower: the clock runs on while the thread waits its turn,
            // and a busy moment would then let the request through.
            _regex ??= new Regex(_regexSource!,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(50));
            return _regex.IsMatch(url);
        }
        catch (ArgumentException) { _regexFailed = true; return false; }
        catch (RegexMatchTimeoutException) { return false; }
    }

    static readonly HashSet<string> CommonTokens = new(StringComparer.Ordinal)
    {
        "http", "https", "www", "com", "net", "org", "js", "html", "php",
    };

    /// The token this pattern is filed under: a run of letters, digits and %
    /// that every URL it matches must contain whole. Null when there is none
    /// (the rule is then checked against every request, so this matters).
    public string? BestToken()
    {
        if (_regexSource is not null) return null;
        string? best = null;
        bool bestCommon = true;
        var body = Body;
        int i = 0;
        while (i < body.Length)
        {
            if (!IsTokenChar(body[i])) { i++; continue; }
            int start = i;
            while (i < body.Length && IsTokenChar(body[i])) i++;
            int end = i;
            bool leftBound = start > 0 ? body[start - 1] != '*' : Left != Anchor.None;
            bool rightBound = end < body.Length ? body[end] != '*' : Right;
            if (!leftBound || !rightBound || end - start < 2) continue;
            var token = body[start..end];
            bool common = CommonTokens.Contains(token);
            if (best is null
                || (bestCommon && !common)
                || (bestCommon == common && token.Length > best.Length))
            {
                best = token;
                bestCommon = common;
            }
        }
        return best;
    }

    public static bool IsTokenChar(char c) =>
        c is >= 'a' and <= 'z' or >= '0' and <= '9' or '%';
}
