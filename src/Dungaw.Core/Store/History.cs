namespace Dungaw.Store;

public sealed class Visit
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public int Count { get; set; }
    public DateTime LastVisit { get; set; }
}

public sealed record Suggestion(string Url, string Title);

/// How far back "Clear history" goes.
public enum HistoryPeriod { Today, Week, Month, All }

/// Pages you have been to, kept on this computer only, for the address field's
/// suggestions and the history panel. Private tabs never reach it.
public sealed class History
{
    public const int MaxEntries = 20_000;

    readonly Dictionary<string, Visit> _byUrl = new(StringComparer.Ordinal);

    public event Action? Changed;

    public IReadOnlyCollection<Visit> Visits => _byUrl.Values;

    public static History FromVisits(IEnumerable<Visit> visits)
    {
        var history = new History();
        foreach (var v in visits)
            if (!string.IsNullOrEmpty(v.Url)) history._byUrl[v.Url] = v;
        return history;
    }

    public void Record(string url, string? title, DateTime now)
    {
        if (!IsWorthRemembering(url)) return;
        if (!_byUrl.TryGetValue(url, out var visit))
        {
            _byUrl[url] = visit = new Visit { Url = url };
            if (_byUrl.Count > MaxEntries) Prune();
        }
        visit.Count++;
        visit.LastVisit = now;
        if (!string.IsNullOrWhiteSpace(title)) visit.Title = title;
        Changed?.Invoke();
    }

    public void UpdateTitle(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(title) || !_byUrl.TryGetValue(url, out var visit)) return;
        if (visit.Title == title) return;
        visit.Title = title;
        Changed?.Invoke();
    }

    public void Remove(string url)
    {
        if (_byUrl.Remove(url)) Changed?.Invoke();
    }

    /// Forgets every page of host's site (all of example.com for news.example.com):
    /// how many went.
    public int RemoveSite(string host)
    {
        var site = Domains.Site(host.Trim().ToLowerInvariant());
        if (site.Length == 0) return 0;
        var gone = _byUrl.Keys.Where(url => Domains.Site(Domains.HostOf(url).ToLowerInvariant()) == site).ToList();
        foreach (var url in gone) _byUrl.Remove(url);
        if (gone.Count > 0) Changed?.Invoke();
        return gone.Count;
    }

    public void Clear()
    {
        _byUrl.Clear();
        Changed?.Invoke();
    }

    /// Forgets every page last visited at or after fromUtc: how many went.
    public int RemoveSince(DateTime fromUtc)
    {
        var gone = _byUrl.Values.Where(v => v.LastVisit >= fromUtc).Select(v => v.Url).ToList();
        foreach (var url in gone) _byUrl.Remove(url);
        if (gone.Count > 0) Changed?.Invoke();
        return gone.Count;
    }

    /// How many pages were last visited at or after fromUtc.
    public int CountSince(DateTime fromUtc) => _byUrl.Values.Count(v => v.LastVisit >= fromUtc);

    /// Where a period of history starts, in UTC, for "Clear history": today since
    /// midnight, this week since its first day (the culture's), this month since
    /// the 1st, all of it since ever.
    public static DateTime Since(HistoryPeriod period, DateTime nowLocal, DayOfWeek firstDayOfWeek)
    {
        var today = nowLocal.Date;
        var start = period switch
        {
            HistoryPeriod.Today => today,
            HistoryPeriod.Week => today.AddDays(-(((int)today.DayOfWeek - (int)firstDayOfWeek + 7) % 7)),
            HistoryPeriod.Month => new DateTime(today.Year, today.Month, 1),
            _ => DateTime.MinValue,
        };
        if (start == DateTime.MinValue) return DateTime.MinValue;
        return DateTime.SpecifyKind(start, DateTimeKind.Local).ToUniversalTime();
    }

    static bool IsWorthRemembering(string url) =>
        Domains.IsWeb(url) || url.StartsWith("file:", StringComparison.OrdinalIgnoreCase);

    void Prune()
    {
        var keep = _byUrl.Values.OrderByDescending(v => v.LastVisit).Take(MaxEntries * 9 / 10).ToList();
        _byUrl.Clear();
        foreach (var v in keep) _byUrl[v.Url] = v;
    }

    /// The address without "https://" and "www.", which is how people type it.
    public static string Bare(string url) => BareSpan(url).ToString();

    /// Bare, as a view into url rather than a new string: Suggest looks at every
    /// visit on each key typed, and shouldn't make thousands of strings to do it.
    static ReadOnlySpan<char> BareSpan(string url)
    {
        var s = url.AsSpan();
        int scheme = s.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) s = s[(scheme + 3)..];
        return s.Length > 4 && s.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? s[4..] : s;
    }

    /// Up to limit pages for what's typed so far, best first. An address that
    /// starts with the text beats a title that contains it; within each, pages
    /// visited often and lately come first (then the shorter address).
    /// Runs on every key typed in the address field, over all of history: it
    /// makes no strings per visit, and keeps only the best few as it goes
    /// rather than sorting every match.
    public IReadOnlyList<Suggestion> Suggest(string typed, DateTime now, int limit = 6)
    {
        var text = typed.Trim();
        if (text.Length == 0 || limit <= 0) return [];
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var bareTyped = Bare(text);

        var best = new List<(Visit Visit, double Score)>(limit + 1);
        foreach (var v in _byUrl.Values)
        {
            var bare = BareSpan(v.Url);
            double match;
            if (bare.StartsWith(bareTyped, StringComparison.OrdinalIgnoreCase))
                match = bare.IndexOf('/') is var slash && (slash < 0 || bareTyped.Length <= slash) ? 3 : 2;
            else if (HasAllWords(words, v.Title, bare))
                match = 1;
            else continue;
            Keep(best, (v, match * 1000 + Frecency(v, now)), limit);
        }
        return best.Select(s => new Suggestion(s.Visit.Url, s.Visit.Title)).ToList();
    }

    static bool HasAllWords(string[] words, string title, ReadOnlySpan<char> bare)
    {
        foreach (var w in words)
            if (!title.Contains(w, StringComparison.OrdinalIgnoreCase) && !bare.Contains(w, StringComparison.OrdinalIgnoreCase))
                return false;
        return true;
    }

    /// Puts candidate among the best so far, in order, if it belongs there. It goes
    /// after any that rank the same, so the first seen stays ahead, as a stable sort would keep it.
    static void Keep(List<(Visit Visit, double Score)> best, (Visit Visit, double Score) candidate, int limit)
    {
        int at = best.Count;
        while (at > 0 && Ahead(candidate, best[at - 1])) at--;
        if (at >= limit) return;
        best.Insert(at, candidate);
        if (best.Count > limit) best.RemoveAt(limit);
    }

    static bool Ahead((Visit Visit, double Score) a, (Visit Visit, double Score) b) =>
        a.Score > b.Score || (a.Score == b.Score && a.Visit.Url.Length < b.Visit.Url.Length);

    /// Visits, discounted by age: a page from today counts fully, from a month
    /// ago about a quarter. Capped so it never outweighs how well the text matches.
    static double Frecency(Visit v, DateTime now)
    {
        var days = Math.Max(0, (now - v.LastVisit).TotalDays);
        var score = v.Count * Math.Pow(0.5, days / 14);
        return Math.Min(score, 999);
    }
}
