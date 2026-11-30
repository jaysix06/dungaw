using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;
using Dungaw.Shield;

namespace Dungaw.Tabs;

/// One page in the row of tabs. Until it is first selected it is only an address,
/// a title and an icon: no page view, no process, nothing loaded.
public sealed class Tab : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public Tab(string url, string title = "", bool pinned = false, bool isPrivate = false, string? profileName = null)
    {
        _url = url;
        _title = title;
        _pinned = pinned;
        IsPrivate = isPrivate;
        // Each private tab gets a profile of its own: its own cookies, gone when it closes.
        ProfileName = profileName ?? (isPrivate ? "private" + Guid.NewGuid().ToString("N")[..12] : "default");
    }

    public bool IsPrivate { get; }
    public string ProfileName { get; }

    string _url;
    public string Url
    {
        get => _url;
        set { if (Set(ref _url, value)) Notify(nameof(Host), nameof(DisplayTitle), nameof(Letter)); }
    }

    string _title;
    public string Title
    {
        get => _title;
        set { if (Set(ref _title, value)) Notify(nameof(DisplayTitle)); }
    }

    /// The host without "www.", for showing.
    public string Host
    {
        get
        {
            var host = Domains.HostOf(Url);
            return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
        }
    }

    public string DisplayTitle =>
        !string.IsNullOrWhiteSpace(Title) ? Title
        : Host.Length > 0 ? Host
        : IsPrivate ? "Private tab" : "New tab";

    public string Letter
    {
        get
        {
            var source = Host.Length > 0 ? Host : DisplayTitle;
            return source.Length > 0 ? char.ToUpperInvariant(source[0]).ToString() : "";
        }
    }

    ImageSource? _icon;
    public ImageSource? Icon
    {
        get => _icon;
        set { if (Set(ref _icon, value)) Notify(nameof(HasIcon), nameof(ShowLetter)); }
    }
    public bool HasIcon => _icon is not null && !PreferLetters;
    public bool ShowLetter => !HasIcon;

    /// Settings › Appearance › Tabs show a letter: every tab shows its site's first
    /// letter instead of its icon (RefreshGlyph after changing it).
    public static bool PreferLetters { get; set; }
    public void RefreshGlyph() => Notify(nameof(HasIcon), nameof(ShowLetter));

    bool _pinned;
    public bool IsPinned { get => _pinned; set => Set(ref _pinned, value); }

    bool _selected;
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }

    bool _loading;
    public bool IsLoading { get => _loading; set => Set(ref _loading, value); }

    bool _canGoBack, _canGoForward;
    public bool CanGoBack { get => _canGoBack; set => Set(ref _canGoBack, value); }
    public bool CanGoForward { get => _canGoForward; set => Set(ref _canGoForward, value); }

    int _blocked;
    /// Requests the blocker stopped on the page now showing.
    public int BlockedCount { get => _blocked; set => Set(ref _blocked, value); }

    Tab? _partner;
    /// The other half of a split view, or null.
    public Tab? Partner
    {
        get => _partner;
        set { if (Set(ref _partner, value)) Notify(nameof(IsSplit)); }
    }
    public bool IsSplit => _partner is not null;
    /// The left (true) or right half of its split.
    public bool IsSplitLeft { get; set; }
    /// The left pane's share of the width, kept the same on both tabs of a pair.
    public double SplitRatio { get; set; } = 0.5;

    /// When it was last in front (or still is): tabs not looked at for a while sleep.
    public DateTime LastActive { get; set; } = DateTime.UtcNow;

    bool _asleep;
    /// Its page was let go to save memory; it reloads when chosen.
    public bool IsAsleep
    {
        get => _asleep;
        set { if (Set(ref _asleep, value)) Notify(nameof(DimOpacity)); }
    }
    public double DimOpacity => _asleep ? 0.5 : 1;

    /// Keep awake, for a private tab (whose choices last only as long as the tab).
    public bool KeepAwake { get; set; }
    /// A private tab's permission choices, gone with the tab.
    internal Dictionary<string, Store.SiteDecision> PrivatePermissions { get; } = [];

    /// Whether it has a page view yet (it was selected at least once).
    public bool HasView { get; internal set; }

    // What the page view and the blocker keep about the page, not shown.
    internal string PageUrl { get; set; } = "";
    internal string? PendingTopUri { get; set; }
    internal PageExemption Exemption { get; set; }
    internal string? PageScriptId { get; set; }
    internal string? SharedScriptId { get; set; }
    internal string? BridgeScriptId { get; set; }
    /// Whether a page has ever started showing in it (false while only a download came).
    internal bool HasContent { get; set; }

    bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    void Notify(params string[] names)
    {
        foreach (var n in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    public override string ToString() => DisplayTitle;
}
