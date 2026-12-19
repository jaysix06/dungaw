namespace Dungaw.Store;

public sealed class Bookmark
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    /// "" for none; folders are just names, one level deep, as most people use them.
    public string Folder { get; set; } = "";
    public DateTime Added { get; set; }
}

/// Pages you keep (Ctrl+D), in bookmarks.json, on this computer only.
public sealed class Bookmarks
{
    readonly List<Bookmark> _items;

    public event Action? Changed;

    public Bookmarks() : this([]) { }

    public Bookmarks(IEnumerable<Bookmark> items) =>
        _items = items.Where(b => !string.IsNullOrWhiteSpace(b.Url)).ToList();

    public IReadOnlyList<Bookmark> All => _items;

    public IReadOnlyList<string> Folders =>
        _items.Select(b => b.Folder).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
              .Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// One page, however its address is written: no trailing slash, no #fragment,
    /// scheme and host in lower case.
    public static string Normalize(string url)
    {
        var u = url.Trim();
        int hash = u.IndexOf('#');
        if (hash >= 0) u = u[..hash];
        if (Uri.TryCreate(u, UriKind.Absolute, out var uri))
            u = uri.Scheme.ToLowerInvariant() + "://" + uri.Authority.ToLowerInvariant() + uri.PathAndQuery;
        if (u.EndsWith('/') && u.Count(c => c == '/') > 2) u = u.TrimEnd('/');
        return u;
    }

    public Bookmark? Find(string url)
    {
        var key = Normalize(url);
        return _items.FirstOrDefault(b => Normalize(b.Url) == key);
    }

    public Bookmark Add(string url, string title, DateTime now, string folder = "")
    {
        if (Find(url) is { } existing) return existing;
        var b = new Bookmark { Url = url, Title = title.Trim(), Folder = folder.Trim(), Added = now };
        _items.Add(b);
        Changed?.Invoke();
        return b;
    }

    /// Many at once (an import): pages already kept, or twice in the list, are
    /// skipped, and it's one change, so one save and one redraw. How many were added.
    public int AddMany(IEnumerable<ImportedBookmark> items)
    {
        var kept = new HashSet<string>(_items.Select(b => Normalize(b.Url)), StringComparer.Ordinal);
        int added = 0;
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Url) || !kept.Add(Normalize(item.Url))) continue;
            _items.Add(new Bookmark { Url = item.Url.Trim(), Title = item.Title.Trim(), Folder = item.Folder.Trim(), Added = item.Added });
            added++;
        }
        if (added > 0) Changed?.Invoke();
        return added;
    }

    /// Ctrl+D: bookmarks the page, or removes it if it was already. True if now bookmarked.
    public bool Toggle(string url, string title, DateTime now)
    {
        if (Find(url) is { } existing) { Remove(existing.Id); return false; }
        Add(url, title, now);
        return true;
    }

    public bool Remove(string id)
    {
        if (_items.RemoveAll(b => b.Id == id) == 0) return false;
        Changed?.Invoke();
        return true;
    }

    public void Rename(string id, string title)
    {
        if (_items.FirstOrDefault(b => b.Id == id) is not { } b || string.IsNullOrWhiteSpace(title)) return;
        b.Title = title.Trim();
        Changed?.Invoke();
    }

    public void Move(string id, string folder)
    {
        if (_items.FirstOrDefault(b => b.Id == id) is not { } b) return;
        b.Folder = folder.Trim();
        Changed?.Invoke();
    }

    /// Bookmarks whose title, address or folder contains every word, folder then newest first.
    public IReadOnlyList<Bookmark> Search(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _items
            .Where(b => words.All(w => b.Title.Contains(w, StringComparison.OrdinalIgnoreCase)
                                    || b.Url.Contains(w, StringComparison.OrdinalIgnoreCase)
                                    || b.Folder.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(b => b.Folder, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(b => b.Added)
            .ToList();
    }

    /// For the address field: bookmarks whose address starts with what's typed, or
    /// whose title has every word.
    public IReadOnlyList<Suggestion> Suggest(string typed, int limit = 3)
    {
        var text = typed.Trim();
        if (text.Length == 0) return [];
        var bare = History.Bare(text);
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _items
            .Select(b => (b, score: History.Bare(b.Url).StartsWith(bare, StringComparison.OrdinalIgnoreCase) ? 2
                : words.All(w => b.Title.Contains(w, StringComparison.OrdinalIgnoreCase)) ? 1 : 0))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score).ThenBy(x => x.b.Url.Length)
            .Take(limit)
            .Select(x => new Suggestion(x.b.Url, x.b.Title))
            .ToList();
    }
}
