using System.Text;
using System.Text.Json;

namespace Dungaw.Shield;

/// What the blocker looks for on YouTube (ShieldService's YouTube script): its
/// hosts, the keys of the ad schedule in the player's data, the keys that say a
/// piece of data is a player answer, the player, the classes it wears during an
/// ad, its Skip buttons and the page parts that are ads. YouTube renames these
/// now and then; kept as data (filters/youtube.json), a rename is answered by
/// changing that file, not by a new version of Dungaw.
///
/// Data only, never code. The file is checked as a whole and refused if any of it
/// fails: hosts must be YouTube's own, keys and classes plain names, selectors
/// free of braces, comments and backslashes (so none can leave its own rule), and
/// every list and the file itself are capped in size. How the ads are taken out
/// stays in the app.
public sealed record YouTubeRules(
    string[] Hosts,
    string[] AdKeys,
    string[] PlayerMarkers,
    string Player,
    string[] AdShowing,
    string[] SkipButtons,
    string[] Hide)
{
    public const int Format = 1;
    public const int MostBytes = 64 * 1024;
    const int MostNames = 32, MostHide = 200, LongestSelector = 300, LongestName = 64;

    /// The copy built into the app, from filters/youtube.json as it was then.
    public static YouTubeRules Bundled { get; } = Parse(ReadBundled())
        ?? throw new InvalidDataException("The built-in filters/youtube.json fails its own checks.");

    static string ReadBundled()
    {
        using var stream = typeof(YouTubeRules).Assembly.GetManifestResourceStream("Dungaw.Shield.youtube.json")
            ?? throw new InvalidOperationException("filters/youtube.json isn't built in.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// The rules in text, or null if any part of it fails the checks.
    public static YouTubeRules? Parse(string? json)
    {
        if (string.IsNullOrEmpty(json) || Encoding.UTF8.GetByteCount(json) > MostBytes) return null;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.Number
                || !format.TryGetInt32(out var f) || f != Format) return null;

            var hosts = List(root, "hosts", MostNames, IsYouTubeHost, required: true);
            var adKeys = List(root, "adKeys", MostNames, IsName, required: true);
            var markers = List(root, "playerMarkers", MostNames, IsName, required: true);
            var adShowing = List(root, "adShowing", MostNames, IsName, required: true);
            var skip = List(root, "skipButtons", MostNames, IsSelector, required: false);
            var hide = List(root, "hide", MostHide, IsSelector, required: false);
            if (hosts is null || adKeys is null || markers is null || adShowing is null || skip is null || hide is null) return null;
            if (!root.TryGetProperty("player", out var p) || p.ValueKind != JsonValueKind.String
                || p.GetString() is not { } player || !IsSelector(player)) return null;
            return new YouTubeRules(hosts, adKeys, markers, player, adShowing, skip, hide);
        }
        catch (JsonException) { return null; }
    }

    /// A list of strings that each pass check; null if it's missing (when
    /// required), too long, or holds anything else.
    static string[]? List(JsonElement root, string name, int most, Func<string, bool> check, bool required)
    {
        if (!root.TryGetProperty(name, out var array)) return required ? null : [];
        if (array.ValueKind != JsonValueKind.Array) return null;
        int count = array.GetArrayLength();
        if (count > most || (required && count == 0)) return null;
        var items = new string[count];
        int i = 0;
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } text || !check(text)) return null;
            items[i++] = text;
        }
        return items;
    }

    /// youtube.com, youtube-nocookie.com, or a name under one of them, in plain lower case.
    public static bool IsYouTubeHost(string host)
    {
        if (host.Length is 0 or > 253 || host[0] is '.' or '-' || host.Contains("..", StringComparison.Ordinal)) return false;
        foreach (var c in host)
            if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-')) return false;
        return host is "youtube.com" or "youtube-nocookie.com"
            || host.EndsWith(".youtube.com", StringComparison.Ordinal)
            || host.EndsWith(".youtube-nocookie.com", StringComparison.Ordinal);
    }

    /// A key or class name: letters, digits, '_' and '-', not starting with a digit or '-'.
    public static bool IsName(string name)
    {
        if (name.Length is 0 or > LongestName || char.IsAsciiDigit(name[0]) || name[0] == '-') return false;
        foreach (var c in name)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) return false;
        return true;
    }

    /// A CSS selector that can't reach past itself: no braces (a rule of its own),
    /// no comment (swallowing the rules after it), no backslash or '@', no control
    /// characters, and not too long. Whether it's a selector the engine understands
    /// is the page's to find out: each is used on its own, so a bad one only fails alone.
    public static bool IsSelector(string selector)
    {
        if (selector.Length is 0 or > LongestSelector || selector.Trim().Length == 0) return false;
        if (selector.Contains("/*", StringComparison.Ordinal) || selector.Contains("*/", StringComparison.Ordinal)) return false;
        foreach (var c in selector)
            if (c is '{' or '}' or '\\' or '@' or ';' or '`' or '<' || char.IsControl(c)) return false;
        return true;
    }

    public bool IsYouTube(string host) => Array.IndexOf(Hosts, host) >= 0;

    /// The page parts to hide, one rule each, so a selector the engine doesn't
    /// know drops only its own rule.
    public string HideCss()
    {
        var css = new StringBuilder();
        foreach (var selector in Hide) css.Append(selector).Append(" { display: none !important; }\n");
        return css.ToString();
    }
}
