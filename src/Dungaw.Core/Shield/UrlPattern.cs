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
        _segments = regexSource is null
            ? body.Split('*', StringSplitOptions.RemoveEmptyEntries)
            : [];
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
        try
        {
            _regex ??= new Regex(_regexSource!,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(5));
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
