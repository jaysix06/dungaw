using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Dungaw.Address;
using Dungaw.Look;
using Dungaw.Store;
using Dungaw.Tabs;

namespace Dungaw;

public enum SuggestionKind { Search, Address, OpenTab, Bookmark, History, Engine }

/// One row under the address field: a search, an address, a tab already open, a
/// bookmark, a page from history, or a search the engine suggests.
public sealed class AddressSuggestion
{
    public SuggestionKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    /// Where it goes: a page's address.
    public string Url { get; init; } = "";
    /// What it searches for (Search, Engine).
    public string Query { get; init; } = "";
    public Tab? Tab { get; init; }
    /// The site's (or the engine's) icon, else the glyph.
    public ImageSource? Icon { get; init; }
    public string Glyph { get; init; } = "";

    public Visibility IconVisibility => Icon is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility GlyphVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DetailVisibility => Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public override string ToString() => Kind is SuggestionKind.Search or SuggestionKind.Engine ? Query : Url;
}

/// What the address field suggests as you type: the search itself first (or the
/// address, when it is one), tabs already open, bookmarks, history, then what the
/// search engine suggests (Settings › Search suggestions; never in private tabs,
/// never for addresses). Each with its site's icon.
public sealed partial class MainWindow
{
    const int MostSuggestions = 8;
    const string GlyphSearch = "\uE721", GlyphPage = "\uE774", GlyphTab = "\uE8A7", GlyphStar = "\uE734", GlyphHistory = "\uE81C";

    static readonly HttpClient SuggestHttp = AppInfo.CreateHttpClient(TimeSpan.FromSeconds(3));

    /// What the engine last suggested, and for what.
    string _engineText = "";
    IReadOnlyList<string> _engineFound = [];
    CancellationTokenSource? _engineAsk;
    Debounce? _engineSoon;

    readonly Dictionary<string, ImageSource?> _siteIcons = [];
    readonly Dictionary<string, ImageSource?> _engineIcons = [];

    SearchEngine Engine => Omnibox.EngineById(_state.Settings.SearchEngine);

    /// Suggestions for what's in the field, unless it still shows the page's own address.
    void Suggest(AutoSuggestBox sender)
    {
        // The field still shows the page's own address: nothing typed, nothing to suggest.
        var current = _tabs.Selected;
        var text = sender.Text.Trim();
        if (text.Length == 0 || current is not null && current.Url.Length > 0 && sender.Text == Omnibox.Display(current.Url))
        {
            sender.IsSuggestionListOpen = false;
            return;
        }
        var engine = Engine;
        var rows = new List<AddressSuggestion>(MostSuggestions);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var search = new AddressSuggestion
        {
            Kind = SuggestionKind.Search, Title = text, Detail = $"Search {engine.Name}", Query = text,
            Icon = EngineIcon(engine), Glyph = GlyphSearch,
        };
        if (Omnibox.AsAddress(text) is { } address)
        {
            rows.Add(new AddressSuggestion
            {
                Kind = SuggestionKind.Address, Title = Shown(address), Detail = "Go to this address", Url = address,
                Icon = SiteIcon(address), Glyph = GlyphPage,
            });
            seen.Add(Bookmarks.Normalize(address));
        }
        rows.Add(search);

        // Tabs already open in this space: go to them rather than open them again.
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int tabs = 0;
        foreach (var tab in _tabs.All.Where(t => t != current && t.Url.Length > 0 && Matches(t.DisplayTitle, t.Url, words)))
        {
            // Two tabs on one page are one row; the page in front isn't offered.
            if (tabs == 2 || current is not null && Bookmarks.Normalize(tab.Url) == Bookmarks.Normalize(current.Url)
                || !seen.Add(Bookmarks.Normalize(tab.Url))) continue;
            tabs++;
            rows.Add(new AddressSuggestion
            {
                Kind = SuggestionKind.OpenTab, Title = tab.DisplayTitle, Detail = "Switch to tab · " + Shown(tab.Url),
                Url = tab.Url, Tab = tab, Icon = tab.Icon ?? SiteIcon(tab.Url), Glyph = GlyphTab,
            });
        }

        // Your own bookmarks, then history without repeats; room is kept for the engine's.
        var online = EngineRows(text, engine);
        int room = MostSuggestions - rows.Count - Math.Min(online.Count, 3);
        foreach (var s in _state.Bookmarks.Suggest(text))
            if (room > 0 && seen.Add(Bookmarks.Normalize(s.Url))) { rows.Add(Page(s, SuggestionKind.Bookmark, GlyphStar)); room--; }
        foreach (var s in _state.History.Suggest(text, DateTime.UtcNow))
            if (room > 0 && seen.Add(Bookmarks.Normalize(s.Url))) { rows.Add(Page(s, SuggestionKind.History, GlyphHistory)); room--; }
        rows.AddRange(online.Take(MostSuggestions - rows.Count));

        if (!sender.IsSuggestionListOpen) CrashWatch.Step("suggestions opening");
        sender.ItemsSource = rows;
        sender.IsSuggestionListOpen = AddressHasKeyboard;
        if (MayAskEngine(text, engine) && text != _engineText) (_engineSoon ??= new Debounce(DispatcherQueue, 150, AskEngine)).Poke();
    }

    AddressSuggestion Page(Suggestion s, SuggestionKind kind, string glyph) => new()
    {
        Kind = kind, Title = s.Title.Length > 0 ? s.Title : Shown(s.Url), Detail = Shown(s.Url), Url = s.Url,
        Icon = SiteIcon(s.Url), Glyph = glyph,
    };

    static bool Matches(string title, string url, string[] words)
    {
        var bare = History.Bare(url);
        if (words.Length == 1 && bare.StartsWith(words[0], StringComparison.OrdinalIgnoreCase)) return true;
        return words.All(w => title.Contains(w, StringComparison.OrdinalIgnoreCase) || bare.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// An address as it reads best in a row: no scheme, no "www.".
    static string Shown(string url)
    {
        var text = Omnibox.Display(url);
        foreach (var prefix in new[] { "https://", "http://" })
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { text = text[prefix.Length..]; break; }
        return text.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? text[4..] : text;
    }

    /// The engine's suggestions for text, or for what was typed a moment ago while
    /// the answer for the latest is on its way (only those that still fit).
    List<AddressSuggestion> EngineRows(string text, SearchEngine engine)
    {
        if (!MayAskEngine(text, engine) || _engineText.Length == 0
            || !text.StartsWith(_engineText, StringComparison.OrdinalIgnoreCase)) return [];
        return _engineFound
            .Where(s => s.StartsWith(text, StringComparison.OrdinalIgnoreCase) && !s.Equals(text, StringComparison.OrdinalIgnoreCase))
            .Select(s => new AddressSuggestion
            {
                Kind = SuggestionKind.Engine, Title = s, Detail = "", Query = s, Glyph = GlyphSearch,
            })
            .ToList();
    }

    bool MayAskEngine(string text, SearchEngine engine) =>
        _state.Settings.SearchSuggestions && engine.SuggestTemplate is not null
        && _tabs.Selected is not { IsPrivate: true } && Omnibox.MaySuggestOnline(text);

    async void AskEngine()
    {
        var engine = Engine;
        var text = AddressBox.Text.Trim();
        if (!AddressHasKeyboard || !MayAskEngine(text, engine) || engine.SuggestUrlFor(text) is not { } url) return;
        _engineAsk?.Cancel();
        var ask = _engineAsk = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
        try
        {
            var json = await SuggestHttp.GetStringAsync(url, ask.Token);
            if (ask != _engineAsk || AddressBox.Text.Trim() != text || !AddressHasKeyboard) return;
            _engineText = text;
            _engineFound = EngineSuggestions.Parse(json, text);
            App.Debug($"suggestions from {engine.Name}: {_engineFound.Count}");
            Suggest(AddressBox);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            // Offline, slow or refused: your own suggestions are enough.
        }
    }

    /// Nothing left waiting for the engine (the field was left).
    void ForgetEngineSuggestions()
    {
        _engineSoon?.Cancel();
        _engineAsk?.Cancel();
        _engineAsk = null;
        _engineText = "";
        _engineFound = [];
    }

    ImageSource? SiteIcon(string url)
    {
        var host = Domains.HostOf(url);
        if (host.Length == 0) return null;
        if (_siteIcons.TryGetValue(host, out var icon)) return icon;
        if (_siteIcons.Count > 300) _siteIcons.Clear();
        return _siteIcons[host] = IconCache.Load(host);
    }

    ImageSource? EngineIcon(SearchEngine engine)
    {
        if (_engineIcons.TryGetValue(engine.Id, out var icon)) return icon;
        bool has = File.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "Engines", engine.Id + ".png"));
        return _engineIcons[engine.Id] = has ? new BitmapImage(new Uri($"ms-appx:///Assets/Engines/{engine.Id}.png")) { DecodePixelWidth = 32 } : null;
    }

    /// Where a chosen row goes: a tab already open comes to the front (true), else
    /// the address to open, or null.
    string? ChosenUrl(AddressSuggestion s, out bool switched)
    {
        switched = false;
        switch (s.Kind)
        {
            case SuggestionKind.OpenTab when s.Tab is { } tab && _tabs.All.Contains(tab):
                switched = true;
                if (_tabs.Selected is { } here) here.Draft = "";
                _addressEdited = false;
                ClearSuggestions();
                _tabs.Select(tab);
                return null;
            case SuggestionKind.Search or SuggestionKind.Engine:
                return Engine.UrlFor(s.Query);
            default:
                return s.Url.Length > 0 ? s.Url : null;
        }
    }
}
