namespace Dungaw.Store;

public sealed class Visit
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public int Count { get; set; }
    public DateTime LastVisit { get; set; }
}

public sealed record Suggestion(string Url, string Title);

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

    static bool IsWorthRemembering(string url) =>
        Domains.IsWeb(url) || url.StartsWith("file:", StringComparison.OrdinalIgnoreCase);

    void Prune()
    {
        var keep = _byUrl.Values.OrderByDescending(v => v.LastVisit).Take(MaxEntries * 9 / 10).ToList();
        _byUrl.Clear();
        foreach (var v in keep) _byUrl[v.Url] = v;
    }

    /// The address without "https://" and "www.", which is how people type it.
    public static string Bare(string url)
    {
        var s = url;
        int scheme = s.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) s = s[(scheme + 3)..];
        return Domains.WithoutWww(s);
    }

    /// Up to limit pages for what's typed so far, best first. An address that
    /// starts with the text beats a title that contains it; within each, pages
    /// visited often and lately come first.
    public IReadOnlyList<Suggestion> Suggest(string typed, DateTime now, int limit = 6)
    {
        var text = typed.Trim();
        if (text.Length == 0) return [];
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var bareTyped = Bare(text);

        var scored = new List<(Visit Visit, double Score)>();
        foreach (var v in _byUrl.Values)
        {
            var bare = Bare(v.Url);
            double match;
            if (bare.StartsWith(bareTyped, StringComparison.OrdinalIgnoreCase))
                match = bare.IndexOf('/') is var slash && (slash < 0 || bareTyped.Length <= slash) ? 3 : 2;
            else if (words.All(w => v.Title.Contains(w, StringComparison.OrdinalIgnoreCase)
                                 || bare.Contains(w, StringComparison.OrdinalIgnoreCase)))
                match = 1;
            else continue;
            scored.Add((v, match * 1000 + Frecency(v, now)));
        }
        return scored
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Visit.Url.Length)
            .Take(limit)
            .Select(s => new Suggestion(s.Visit.Url, s.Visit.Title))
            .ToList();
    }

    /// Visits, discounted by age: a page from today counts fully, from a month
    /// ago about a quarter. Capped so it never outweighs how well the text matches.
    static double Frecency(Visit v, DateTime now)
    {
        var days = Math.Max(0, (now - v.LastVisit).TotalDays);
        var score = v.Count * Math.Pow(0.5, days / 14);
        return Math.Min(score, 999);
    }
}
