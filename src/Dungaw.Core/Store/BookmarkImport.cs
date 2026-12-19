using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dungaw.Store;

/// One bookmark read from another browser.
public sealed record ImportedBookmark(string Url, string Title, string Folder, DateTime Added);

/// A browser profile on this computer whose bookmarks can be read: "Chrome",
/// "Edge — Work". Path is its Chromium Bookmarks file.
public sealed record BookmarkSource(string Name, string Path);

/// Bookmarks from another browser: Chromium's own Bookmarks file (Chrome, Edge,
/// Brave, Vivaldi, Helium, Opera, each profile) or the HTML file every browser exports
/// (Firefox's included). Files are only read, never changed.
///
/// Dungaw's folders are one level deep, so a bookmark keeps the name of the
/// folder nearest it; one at the top, in the bookmarks bar or in "Other
/// bookmarks", has none. Only web pages (http and https) are taken.
public static partial class BookmarkImport
{
    /// Any bigger and it isn't a bookmarks file.
    public const long MostBytes = 64L * 1024 * 1024;

    // ------------------------------------------------------------ Chromium

    /// Chromium's Bookmarks file: {"roots": {"bookmark_bar": {...}, "other": {...}, "synced": {...}}}.
    public static List<ImportedBookmark> FromChromium(string json)
    {
        var found = new List<ImportedBookmark>();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 256 });
        if (!doc.RootElement.TryGetProperty("roots", out var roots) || roots.ValueKind != JsonValueKind.Object) return found;
        foreach (var root in roots.EnumerateObject())
            if (root.Value.ValueKind == JsonValueKind.Object) Walk(root.Value, "", found);
        return found;
    }

    /// A node and what's under it. folder: the name of the folder nearest it ("" at the top).
    static void Walk(JsonElement node, string folder, List<ImportedBookmark> found)
    {
        var type = node.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        if (type == "url")
        {
            if (Text(node, "url") is { } url && IsWeb(url))
                found.Add(new(url, Text(node, "name") ?? "", folder, ChromiumTime(Text(node, "date_added"))));
            return;
        }
        if (!node.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array) return;
        foreach (var child in children.EnumerateArray())
        {
            if (child.ValueKind != JsonValueKind.Object) continue;
            bool isFolder = child.TryGetProperty("children", out _);
            Walk(child, isFolder ? (Text(child, "name") ?? "").Trim() : folder, found);
        }
    }

    static string? Text(JsonElement node, string name) =>
        node.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// Chromium's times: microseconds since 1 January 1601, as text.
    static DateTime ChromiumTime(string? text)
    {
        if (!long.TryParse(text, out var micro) || micro <= 0) return DateTime.UtcNow;
        try { return new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(checked(micro * 10)); }
        catch (Exception e) when (e is OverflowException or ArgumentOutOfRangeException) { return DateTime.UtcNow; }
    }

    // ------------------------------------------------------------ HTML

    [GeneratedRegex(@"<(/?)(dl|h3|a)\b([^>]*)>", RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    [GeneratedRegex(@"\b([a-z_]+)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase)]
    private static partial Regex Attribute();

    /// The bookmarks file browsers export ("NETSCAPE-Bookmark-file-1"): folders as
    /// &lt;H3&gt; followed by a &lt;DL&gt; of what's in them, bookmarks as &lt;A HREF&gt;.
    public static List<ImportedBookmark> FromHtml(string html)
    {
        var found = new List<ImportedBookmark>();
        // The folders open around where we are; the bookmarks bar and the like count as none.
        var open = new Stack<string>();
        string? pendingFolder = null;
        var tags = Tag().Matches(html);
        for (int i = 0; i < tags.Count; i++)
        {
            var m = tags[i];
            bool closing = m.Groups[1].Length > 0;
            var name = m.Groups[2].Value.ToLowerInvariant();
            if (closing)
            {
                if (name == "dl" && open.Count > 0) open.Pop();
                continue;
            }
            switch (name)
            {
                case "h3":
                {
                    var attributes = Attributes(m.Groups[3].Value);
                    bool root = attributes.ContainsKey("personal_toolbar_folder") || attributes.ContainsKey("unfiled_bookmarks_folder");
                    pendingFolder = root ? "" : Decode(TextUntil(html, m, "</h3>"));
                    break;
                }
                case "dl":
                    open.Push(pendingFolder ?? (open.Count > 0 ? open.Peek() : ""));
                    pendingFolder = null;
                    break;
                case "a":
                {
                    var attributes = Attributes(m.Groups[3].Value);
                    if (!attributes.TryGetValue("href", out var href)) break;
                    var url = Decode(href).Trim();
                    if (!IsWeb(url)) break;
                    var added = attributes.TryGetValue("add_date", out var date) && long.TryParse(date, out var seconds)
                        && seconds > 0 && seconds < 253402300799
                        ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime
                        : DateTime.UtcNow;
                    found.Add(new(url, Decode(TextUntil(html, m, "</a>")), open.Count > 0 ? open.Peek() : "", added));
                    break;
                }
            }
        }
        return found;
    }

    static Dictionary<string, string> Attributes(string text)
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match a in Attribute().Matches(text))
            all[a.Groups[1].Value] = a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Success ? a.Groups[3].Value : a.Groups[4].Value;
        return all;
    }

    /// The text after a tag up to its end tag (or the next tag), without any tags in it.
    static string TextUntil(string html, Match tag, string end)
    {
        int start = tag.Index + tag.Length;
        int stop = html.IndexOf(end, start, StringComparison.OrdinalIgnoreCase);
        if (stop < 0) stop = html.IndexOf('<', start);
        if (stop < 0) stop = html.Length;
        return Regex.Replace(html[start..stop], "<[^>]*>", "");
    }

    static string Decode(string text) => WebUtility.HtmlDecode(text).Trim();

    // ------------------------------------------------------------ files and browsers

    /// A file chosen by hand: the HTML export, or a Chromium Bookmarks file.
    public static List<ImportedBookmark> FromFile(string path)
    {
        if (new FileInfo(path).Length > MostBytes) throw new InvalidDataException("That file is too big to be bookmarks.");
        // Shared with the browser, which may have it open.
        string text;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream))
            text = reader.ReadToEnd();
        var start = text.AsSpan().TrimStart();
        if (start.StartsWith("{")) return FromChromium(text);
        if (text.Contains("<dt", StringComparison.OrdinalIgnoreCase) || text.Contains("<a ", StringComparison.OrdinalIgnoreCase))
            return FromHtml(text);
        throw new InvalidDataException("That isn't a bookmarks file.");
    }

    /// The Chromium browsers Dungaw knows, by where they keep their profiles.
    static readonly (string Name, bool Roaming, string Folder, bool ProfilesInside)[] Browsers =
    [
        ("Chrome", false, @"Google\Chrome\User Data", true),
        ("Edge", false, @"Microsoft\Edge\User Data", true),
        ("Brave", false, @"BraveSoftware\Brave-Browser\User Data", true),
        ("Vivaldi", false, @"Vivaldi\User Data", true),
        ("Helium", false, @"imput\Helium\User Data", true),
        ("Opera", true, @"Opera Software\Opera Stable", false),
        ("Opera GX", true, @"Opera Software\Opera GX Stable", false),
    ];

    /// Every browser profile here that has bookmarks, named as people know them.
    public static List<BookmarkSource> FindSources(string localAppData, string roamingAppData)
    {
        var sources = new List<BookmarkSource>();
        foreach (var (name, roaming, folder, profilesInside) in Browsers)
        {
            var dir = Path.Combine(roaming ? roamingAppData : localAppData, folder);
            try
            {
                if (!Directory.Exists(dir)) continue;
                if (!profilesInside)
                {
                    if (File.Exists(Path.Combine(dir, "Bookmarks"))) sources.Add(new(name, Path.Combine(dir, "Bookmarks")));
                    continue;
                }
                var names = ProfileNames(Path.Combine(dir, "Local State"));
                var profiles = Directory.GetDirectories(dir)
                    // Chromium's own two, which nobody keeps bookmarks in.
                    .Where(p => Path.GetFileName(p) is not ("Guest Profile" or "System Profile"))
                    .Where(p => File.Exists(Path.Combine(p, "Bookmarks")))
                    .OrderBy(p => Path.GetFileName(p) == "Default" ? 0 : 1)
                    .ThenBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                    .ToList();
                foreach (var profile in profiles)
                {
                    var id = Path.GetFileName(profile);
                    var label = profiles.Count == 1 ? name : $"{name} — {names.GetValueOrDefault(id, id)}";
                    sources.Add(new(label, Path.Combine(profile, "Bookmarks")));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return sources;
    }

    /// A Chromium browser's profile folders and the names people gave them, from its Local State.
    static Dictionary<string, string> ProfileNames(string localState)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(localState) || new FileInfo(localState).Length > MostBytes) return names;
            using var doc = JsonDocument.Parse(File.ReadAllText(localState));
            if (doc.RootElement.TryGetProperty("profile", out var profile)
                && profile.TryGetProperty("info_cache", out var cache) && cache.ValueKind == JsonValueKind.Object)
                foreach (var p in cache.EnumerateObject())
                    if (Text(p.Value, "name") is { Length: > 0 } n) names[p.Name] = n;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return names;
    }

    /// What came of an import, in a sentence or two. from: the browser or file, for a
    /// notice on its own; left out where its name is already beside it.
    public static string Outcome(int found, int added, string? from = null)
    {
        var source = from is null ? "" : $" from {from}";
        if (found == 0) return from is null ? "No bookmarks found there." : $"No bookmarks found in {from}.";
        if (added == 0) return $"Nothing new{source}: you have all {Words.Count(found, "bookmark")} already.";
        return $"Added {Words.Count(added, "bookmark")}{source}."
               + (found > added ? $" Skipped {found - added:N0} you already had." : "");
    }

    /// What reading a file that isn't there, is in use, or isn't bookmarks throws.
    public static bool IsUnreadable(Exception e) =>
        e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException;

    static bool IsWeb(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.Host.Length > 0;
}
