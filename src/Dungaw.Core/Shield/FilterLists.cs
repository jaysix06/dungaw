using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Dungaw.Shield;

public sealed record FilterListInfo(string Id, string Name, string Url, bool OnByDefault)
{
    /// A second file kept as part of this list.
    public string? AlsoUrl { get; init; }

    /// How old the copy on disk may get before it's downloaded again.
    public TimeSpan RefreshAfter { get; init; } = TimeSpan.FromDays(1);

    /// uBlock Origin's own lists, from ublockorigin.github.io: their "trusted"
    /// scriptlets may run (ScriptletFilters). Never a list added by address.
    public bool Trusted { get; init; }

    /// A list of sites to keep away from (malware): its rules keep their pages
    /// from opening, not only what other pages load from them.
    public bool BlocksPages { get; init; }
}

/// How a refresh of the lists went: how many were asked for, and the names of
/// those that couldn't be had (or not all of them).
public sealed record ListRefresh(int Asked, IReadOnlyList<string> Failed)
{
    /// What Settings › Update lists now says afterwards.
    public string Summary => Failed.Count switch
    {
        0 => "Updated just now. They also update once a day on their own.",
        var n when n == Asked => "Couldn't download the lists. Dungaw keeps using what it has. Check your connection, then try again.",
        1 => $"Couldn't download {Failed[0]}. The rest are up to date. Try again in a few minutes.",
        2 => $"Couldn't download {Failed[0]} and {Failed[1]}. The rest are up to date. Try again in a few minutes.",
        var n => $"Couldn't download {n} of the {Asked} lists. The rest are up to date. Try again in a few minutes.",
    };
}

/// The filter lists the blocker can use, and the copies of them kept on disk.
///
/// Lists are downloaded, never bundled: they are other people's work under their
/// own licences (EasyList is GPLv3 / CC BY-SA, uBlock's lists GPLv3), and a copy a
/// day old is better than one from the day the app was built. A downloaded list
/// is refreshed once a day (uBlock's main one more often), in the background; until the first download
/// finishes, a short built-in list of the largest ad and tracker hosts is used.
public sealed class FilterLists
{
    public static readonly IReadOnlyList<FilterListInfo> Known =
    [
        new("easylist", "EasyList", "https://easylist.to/easylist/easylist.txt", true),
        new("easyprivacy", "EasyPrivacy", "https://easylist.to/easylist/easyprivacy.txt", true),
        // With uBlock's quick fixes, which answer what sites change from one day to the
        // next (YouTube's ad-blocker wall above all) and ask to be fetched every 8
        // hours. Part of this list, not one of its own, so a hand-picked set has them too.
        new("ublock", "uBlock filters", "https://ublockorigin.github.io/uAssets/filters/filters.txt", true)
        {
            AlsoUrl = "https://ublockorigin.github.io/uAssets/filters/quick-fixes.txt",
            RefreshAfter = TimeSpan.FromHours(8),
            Trusted = true,
        },
        new("ublock-privacy", "uBlock filters – Privacy", "https://ublockorigin.github.io/uAssets/filters/privacy.txt", true) { Trusted = true },
        new("peter-lowe", "Peter Lowe's ad and tracking server list",
            "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=0&mimetype=plaintext", true),
        // Scam, fake-download and malware pages: often where an ad tab leads.
        new("ublock-badware", "uBlock filters – Badware risks", "https://ublockorigin.github.io/uAssets/filters/badware.txt", true) { Trusted = true },
        // Exceptions that mend what the other lists break by mistake.
        new("ublock-unbreak", "uBlock filters – Unbreak", "https://ublockorigin.github.io/uAssets/filters/unbreak.txt", true) { Trusted = true },
        // Addresses spreading malware now (malware-filter's URLhaus list, as uBlock has it), refreshed twice a day.
        new("urlhaus", "Online Malicious URL Blocklist", "https://malware-filter.gitlab.io/urlhaus-filter/urlhaus-filter-agh-online.txt", true)
        {
            RefreshAfter = TimeSpan.FromHours(12),
            BlocksPages = true,
        },
        new("ublock-annoyances", "uBlock filters – Annoyances", "https://ublockorigin.github.io/uAssets/filters/annoyances.txt", false) { Trusted = true },
        new("easylist-cookie", "EasyList Cookie List", "https://secure.fanboy.co.nz/fanboy-cookiemonster.txt", false),
    ];

    readonly string _folder;
    readonly HttpClient _http;

    public FilterLists(string folder, HttpClient? http = null)
    {
        _folder = folder;
        Directory.CreateDirectory(folder);
        _http = http ?? AppInfo.CreateHttpClient(TimeSpan.FromSeconds(30));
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
        LastUpdated(list) is not { } updated || utcNow - updated > list.RefreshAfter || !Resolved(list);

    /// The first line of a list saved with its includes and conditions read
    /// (PreprocessAsync) and its second file added: one saved before that is
    /// downloaded again at once.
    public const string ResolvedMark = "! Dungaw: includes, conditions and quick fixes read";

    bool Resolved(FilterListInfo list)
    {
        try { return File.ReadLines(PathOf(list)).FirstOrDefault() == ResolvedMark; }
        catch (IOException) { return false; }
    }

    /// How long a whole copy is kept over a newer one with a part missing: by then
    /// the rest of the list is worth more than the old part.
    static readonly TimeSpan KeepWholeFor = TimeSpan.FromDays(3);

    bool HasWholeCopy(FilterListInfo list) =>
        LastUpdated(list) is { } updated && DateTime.UtcNow - updated < KeepWholeFor && Resolved(list);

    /// Downloads a list and replaces the copy on disk. Returns false and keeps the
    /// old copy when the download fails or doesn't look like a filter list, or when
    /// one of its files couldn't be had (its quick fixes, which YouTube's ad-blocker
    /// wall is answered with, or one it includes) and the old copy is whole. Without
    /// a whole one, what came is saved unmarked, so it's still due (NeedsRefresh).
    public async Task<bool> DownloadAsync(FilterListInfo list, CancellationToken cancel = default)
    {
        try
        {
            var text = await _http.GetStringAsync(list.Url, cancel).ConfigureAwait(false);
            if (!LooksLikeFilterList(text)) return false;
            bool whole = true;
            // uBlock's lists are mostly "!#include" lines now: their filters are in the files they name.
            async Task<string?> Part(Uri uri)
            {
                try
                {
                    var part = await _http.GetStringAsync(uri, cancel).ConfigureAwait(false);
                    if (LooksLikeFilterList(part)) return part;
                    if (IsWebPage(part)) whole = false;
                    return null;
                }
                // Taken down, and still named by the list: waiting won't bring it.
                catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) { return null; }
                catch (Exception e) when (e is HttpRequestException or IOException
                    || e is TaskCanceledException && !cancel.IsCancellationRequested)
                {
                    whole = false;
                    return null;
                }
            }
            text = await PreprocessAsync(text, new Uri(list.Url), Part).ConfigureAwait(false);
            if (list.AlsoUrl is { } also)
            {
                if (await Part(new Uri(also)).ConfigureAwait(false) is { } more)
                    text += "\n" + await PreprocessAsync(more, new Uri(also), Part).ConfigureAwait(false);
                else whole = false;
            }
            if (whole) text = ResolvedMark + "\n" + text;
            else if (HasWholeCopy(list)) return false;
            var path = PathOf(list);
            await Store.JsonStore.WriteAtomicAsync(path, text, cancel).ConfigureAwait(false);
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
        var output = new StringBuilder(text.Length);
        // One entry per open !#if: whether its lines are kept, and whether the block around it is.
        var open = new Stack<(bool Keep, bool Outer)>();
        bool keeping = true;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("!#if ", StringComparison.Ordinal))
            {
                bool outer = keeping;
                open.Push((keeping = outer && FilterConditions.Holds(line[5..]), outer));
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


    // ------------------------------------------------------------ YouTube rules

    /// Where fresher YouTube rules come from: this repository's own file, as on main.
    public const string YouTubeRulesUrl = "https://raw.githubusercontent.com/jaysix06/dungaw/main/filters/youtube.json";
    public static readonly TimeSpan YouTubeRulesRefreshAfter = TimeSpan.FromHours(8);

    string YouTubeRulesPath => Path.Combine(_folder, "youtube.json");

    /// The last copy downloaded that passed its checks, or the one built in.
    public YouTubeRules CurrentYouTubeRules()
    {
        try
        {
            if (File.Exists(YouTubeRulesPath) && YouTubeRules.Parse(File.ReadAllText(YouTubeRulesPath)) is { } saved)
                return saved;
        }
        catch (IOException) { }
        return YouTubeRules.Bundled;
    }

    public bool YouTubeRulesNeedRefresh(DateTime utcNow) =>
        !File.Exists(YouTubeRulesPath) || utcNow - File.GetLastWriteTimeUtc(YouTubeRulesPath) > YouTubeRulesRefreshAfter;

    /// Downloads the YouTube rules. Saved only if they pass every check, so the
    /// copy on disk is always the last good one; true when a new copy was saved,
    /// false when it's the same as before. A copy refused (or a failed download) is
    /// null: it leaves the old one, and its date, so it's tried again at the next refresh.
    public async Task<bool?> DownloadYouTubeRulesAsync(CancellationToken cancel = default)
    {
        try
        {
            using var response = await _http.GetAsync(YouTubeRulesUrl, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > YouTubeRules.MostBytes) return null;
            var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            if (YouTubeRules.Parse(text) is null) return null;
            bool same = File.Exists(YouTubeRulesPath) && File.ReadAllText(YouTubeRulesPath) == text;
            await Store.JsonStore.WriteAtomicAsync(YouTubeRulesPath, text, cancel).ConfigureAwait(false);
            return !same;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            return null;
        }
    }

    /// Guards against saving an error page in place of a list.
    static bool LooksLikeFilterList(string text)
    {
        return text.Length >= 64 && !IsWebPage(text);
    }

    static bool IsWebPage(string text)
    {
        var start = text.AsSpan(0, Math.Min(text.Length, 512)).TrimStart();
        return start.StartsWith("<!doctype", StringComparison.OrdinalIgnoreCase)
            || start.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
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
