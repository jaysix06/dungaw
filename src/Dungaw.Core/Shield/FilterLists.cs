using System.Security.Cryptography;
using System.Text;

namespace Dungaw.Shield;

public sealed record FilterListInfo(string Id, string Name, string Url, bool OnByDefault);

/// The filter lists the blocker can use, and the copies of them kept on disk.
///
/// Lists are downloaded, never bundled: they are other people's work under their
/// own licences (EasyList is GPLv3 / CC BY-SA, uBlock's lists GPLv3), and a copy a
/// day old is better than one from the day the app was built. A downloaded list
/// is refreshed once a day, in the background; until the first download
/// finishes, a short built-in list of the largest ad and tracker hosts is used.
public sealed class FilterLists
{
    public static readonly IReadOnlyList<FilterListInfo> Known =
    [
        new("easylist", "EasyList", "https://easylist.to/easylist/easylist.txt", true),
        new("easyprivacy", "EasyPrivacy", "https://easylist.to/easylist/easyprivacy.txt", true),
        new("ublock", "uBlock filters", "https://ublockorigin.github.io/uAssets/filters/filters.txt", true),
        new("ublock-privacy", "uBlock filters – Privacy", "https://ublockorigin.github.io/uAssets/filters/privacy.txt", true),
        new("peter-lowe", "Peter Lowe's ad and tracking server list",
            "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=0&mimetype=plaintext", true),
        new("ublock-annoyances", "uBlock filters – Annoyances", "https://ublockorigin.github.io/uAssets/filters/annoyances.txt", false),
        new("easylist-cookie", "EasyList Cookie List", "https://secure.fanboy.co.nz/fanboy-cookiemonster.txt", false),
    ];

    public static readonly TimeSpan RefreshAfter = TimeSpan.FromDays(1);

    readonly string _folder;
    readonly HttpClient _http;

    public FilterLists(string folder, HttpClient? http = null)
    {
        _folder = folder;
        Directory.CreateDirectory(folder);
        _http = http ?? CreateClient();
    }

    static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        // A plain name, nothing that identifies the person using it.
        client.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.Name + "/1.0");
        return client;
    }

    /// A list added in Settings by its address.
    public static FilterListInfo Custom(string url)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..12].ToLowerInvariant();
        return new FilterListInfo("custom-" + hash, url, url, true);
    }

    string PathOf(FilterListInfo list) => Path.Combine(_folder, list.Id + ".txt");

    /// The copy on disk, or null when it was never downloaded.
    public string? Cached(FilterListInfo list)
    {
        var path = PathOf(list);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public DateTime? LastUpdated(FilterListInfo list)
    {
        var path = PathOf(list);
        return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
    }

    public bool NeedsRefresh(FilterListInfo list, DateTime utcNow) =>
        LastUpdated(list) is not { } updated || utcNow - updated > RefreshAfter || !Resolved(list);

    /// The first line of a list saved with its includes and conditions read
    /// (PreprocessAsync): one saved before that is downloaded again at once.
    public const string ResolvedMark = "! Dungaw: includes and conditions read";

    bool Resolved(FilterListInfo list)
    {
        try { return File.ReadLines(PathOf(list)).FirstOrDefault() == ResolvedMark; }
        catch (IOException) { return false; }
    }

    /// Downloads a list and replaces the copy on disk. Returns false and keeps the
    /// old copy when the download fails or doesn't look like a filter list.
    public async Task<bool> DownloadAsync(FilterListInfo list, CancellationToken cancel = default)
    {
        try
        {
            var text = await _http.GetStringAsync(list.Url, cancel).ConfigureAwait(false);
            if (!LooksLikeFilterList(text)) return false;
            // uBlock's lists are mostly "!#include" lines now: their filters are in the files they name.
            text = await PreprocessAsync(text, new Uri(list.Url), async uri =>
            {
                try
                {
                    var part = await _http.GetStringAsync(uri, cancel).ConfigureAwait(false);
                    return LooksLikeFilterList(part) ? part : null;
                }
                catch (HttpRequestException) { return null; }
            }).ConfigureAwait(false);
            text = ResolvedMark + "\n" + text;
            var path = PathOf(list);
            var temp = path + ".tmp";
            await File.WriteAllTextAsync(temp, text, cancel).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            return false;
        }
    }

    /// The list as uBlock Origin on a Chromium browser reads it: each "!#include
    /// file" replaced by that file (from the same place as the list, three deep
    /// at most), and "!#if condition" ... "!#else" ... "!#endif" blocks kept or
    /// dropped by their condition (Environment).
    public static async Task<string> PreprocessAsync(string text, Uri source, Func<Uri, Task<string?>> fetch, int depth = 0)
    {
        var output = new System.Text.StringBuilder(text.Length);
        // One entry per open !#if: whether its lines are kept, and whether the block around it is.
        var open = new Stack<(bool Keep, bool Outer)>();
        bool keeping = true;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("!#if ", StringComparison.Ordinal))
            {
                bool outer = keeping;
                open.Push((keeping = outer && Holds(line[5..]), outer));
                continue;
            }
            if (line.StartsWith("!#else", StringComparison.Ordinal) && open.Count > 0)
            {
                var (keep, outer) = open.Pop();
                open.Push((keeping = outer && !keep, outer));
                continue;
            }
            if (line.StartsWith("!#endif", StringComparison.Ordinal))
            {
                if (open.Count > 0) keeping = open.Pop().Outer;
                continue;
            }
            if (!keeping) continue;
            if (line.StartsWith("!#include ", StringComparison.Ordinal))
            {
                var name = line[10..].Trim();
                // Only beside the list itself: a file of the same site and folder, not anywhere.
                if (depth < 3 && Uri.TryCreate(source, name, out var part)
                    && part.Scheme == source.Scheme && part.Host == source.Host
                    && await fetch(part).ConfigureAwait(false) is { } included)
                    output.Append(await PreprocessAsync(included, part, fetch, depth + 1).ConfigureAwait(false)).Append('\n');
                continue;
            }
            output.Append(line).Append('\n');
        }
        return output.ToString();
    }

    /// What uBlock Origin on a Chromium browser says yes to in "!#if": a condition
    /// of these names, "!", "&&" and "||". Anything else is no.
    static readonly HashSet<string> Environment = ["env_chromium", "env_edge", "ext_ublock", "cap_user_stylesheet"];

    static bool Holds(string condition) =>
        condition.Replace("(", "").Replace(")", "").Split("||").Any(any =>
            any.Split("&&").All(term =>
            {
                var t = term.Trim();
                bool not = t.StartsWith('!');
                return Environment.Contains(t.TrimStart('!').Trim()) != not;
            }));

    /// Guards against saving an error page in place of a list.
    static bool LooksLikeFilterList(string text)
    {
        if (text.Length < 64) return false;
        var start = text.AsSpan(0, Math.Min(text.Length, 512)).TrimStart();
        return !(start.StartsWith("<!doctype", StringComparison.OrdinalIgnoreCase)
              || start.StartsWith("<html", StringComparison.OrdinalIgnoreCase));
    }
}

/// Used until the real lists have been downloaded once: the hosts behind most
/// ads and tracking on the web.
public static class BuiltinFilters
{
    public const string Text = """
        ! Built-in fallback, replaced as soon as the downloaded lists are ready.
        ||doubleclick.net^
        ||googlesyndication.com^
        ||googleadservices.com^
        ||googletagservices.com^
        ||google-analytics.com^
        ||adservice.google.com^
        ||pagead2.googlesyndication.com^
        ||amazon-adsystem.com^
        ||adnxs.com^
        ||adsrvr.org^
        ||criteo.com^
        ||criteo.net^
        ||taboola.com^
        ||outbrain.com^
        ||scorecardresearch.com^
        ||quantserve.com^
        ||moatads.com^
        ||pubmatic.com^
        ||rubiconproject.com^
        ||openx.net^
        ||casalemedia.com^
        ||3lift.com^
        ||sharethrough.com^
        ||teads.tv^
        ||yieldmo.com^
        ||bidswitch.net^
        ||adform.net^
        ||smartadserver.com^
        ||media.net^
        ||hotjar.com^
        ||mouseflow.com^
        ||fullstory.com^
        ||chartbeat.com^
        ||chartbeat.net^
        ||connect.facebook.net^$third-party
        ||ads-twitter.com^
        ||ads.linkedin.com^
        ||bat.bing.com^
        ||zedo.com^
        ||popads.net^
        ||propellerads.com^
        """;
}
