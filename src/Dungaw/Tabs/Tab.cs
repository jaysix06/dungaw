using Microsoft.UI.Xaml.Media;
using Dungaw.Shield;

namespace Dungaw.Tabs;

/// One page in the row of tabs. Until it is first selected it is only an address,
/// a title and an icon: no page view, no process, nothing loaded.
public sealed partial class Tab : Observable
{
    public Tab(string url, string title = "", bool pinned = false, bool isPrivate = false, string? profileName = null)
    {
        _url = url;
        _title = title;
        _pinned = pinned;
        IsPrivate = isPrivate;
        // Each private tab gets a profile of its own: its own cookies, gone when it closes.
        // An everyday tab takes its space's as it joins the row (JoinProfile).
        ProfileName = profileName ?? (isPrivate ? "private" + Guid.NewGuid().ToString("N")[..12] : Store.SessionState.SharedProfile);
        _profileChosen = profileName is not null || isPrivate;
    }

    public bool IsPrivate { get; private set; }
    public string ProfileName { get; private set; }
    bool _profileChosen;

    /// The profile of the space the tab comes into, unless it has one already (a
    /// private tab's, or its opener's); in a private space it becomes private.
    /// Only before its page is made.
    public void JoinProfile(string profileName, bool isPrivate = false)
    {
        if (_profileChosen || HasView) return;
        ProfileName = profileName;
        _profileChosen = true;
        if (isPrivate == IsPrivate) return;
        IsPrivate = isPrivate;
        Notify(nameof(IsPrivate), nameof(DisplayTitle));
    }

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
    public string Host => Domains.WithoutWww(Domains.HostOf(Url));

    public string DisplayTitle =>
        !string.IsNullOrWhiteSpace(Title) ? Title
        : Host.Length > 0 ? Host
        : IsPrivate ? "Private tab" : "New tab";

    public string Letter => LetterOf(Host.Length > 0 ? Host : DisplayTitle);

    /// What stands in for an icon: the first letter, in capitals ("" for nothing).
    public static string LetterOf(string name) => name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "";

    ImageSource? _icon;
    public ImageSource? Icon
    {
        get => _icon;
        set { if (Set(ref _icon, value)) Notify(nameof(HasIcon), nameof(ShowLetter)); }
    }
    public bool HasIcon => _icon is not null && !PreferLetters;
    public bool ShowLetter => !HasIcon;

    /// Settings › Advanced › First letters instead of icons: every tab shows its site's first
    /// letter instead of its icon (RefreshGlyph after changing it).
    public static bool PreferLetters { get; set; }
    public void RefreshGlyph() => Notify(nameof(HasIcon), nameof(ShowLetter));

    bool _pinned;
    public bool IsPinned
    {
        get => _pinned;
        set
        {
            if (!Set(ref _pinned, value)) return;
            // A pair shares one box in the list only while both halves are in it.
            NotifySplit();
            _partner?.NotifySplit();
        }
    }

    bool _selected;
    public bool IsSelected { get => _selected; set { if (Set(ref _selected, value)) Notify(nameof(ShowClose)); } }

    /// The pointer is over its row in the list.
    bool _hovered;
    public bool IsHovered { get => _hovered; set { if (Set(ref _hovered, value)) Notify(nameof(ShowClose)); } }

    /// The close button shows on the tab you're on, and on any tab the pointer is over.
    public bool ShowClose => _selected || _hovered;

    bool _loading;
    public bool IsLoading { get => _loading; set => Set(ref _loading, value); }

    bool _canGoBack, _canGoForward;
    public bool CanGoBack { get => _canGoBack; set => Set(ref _canGoBack, value); }
    public bool CanGoForward { get => _canGoForward; set => Set(ref _canGoForward, value); }

    int _blocked;
    /// Requests the blocker stopped on the page now showing.
    public int BlockedCount { get => _blocked; set => Set(ref _blocked, value); }

    int _zoom = 100;
    /// The page's zoom in percent (Ctrl+Plus and Ctrl+Minus), as its page reports it.
    public int Zoom { get => _zoom; set => Set(ref _zoom, value); }

    // ------------------------------------------------------------ sound

    bool _playing, _muted, _siteMuted;
    /// Its page is making sound (true even while muted).
    public bool IsPlayingAudio
    {
        get => _playing;
        set { if (Set(ref _playing, value)) NotifySound(); }
    }
    /// Muted on its own (Mute tab, the speaker on the tab, Ctrl+M).
    public bool IsMuted
    {
        get => _muted;
        set { if (Set(ref _muted, value)) NotifySound(); }
    }
    /// Its site is muted (Mute site): every tab of the site is quiet.
    public bool IsSiteMuted
    {
        get => _siteMuted;
        set { if (Set(ref _siteMuted, value)) NotifySound(); }
    }
    public bool IsSilenced => _muted || _siteMuted;
    /// The speaker on the tab: while it plays, or while it's muted on its own.
    public bool ShowSpeaker => _playing || _muted;
    public string SpeakerGlyph => IsSilenced ? "" : ""; // mute : volume
    public string SpeakerTip => (_siteMuted && !_muted ? "Unmute " + Store.Sites.Key(Domains.HostOf(Url))
        : IsSilenced ? "Unmute tab" : "Mute tab") + (_sound.IsPlain ? "" : " · " + _sound.Tip);
    void NotifySound() => Notify(nameof(IsSilenced), nameof(ShowSpeaker), nameof(SpeakerGlyph), nameof(SpeakerTip));

    TabSound _sound = TabSound.Plain;
    /// Its volume and tone (Control volume), for as long as the tab is open.
    public TabSound Sound
    {
        get => _sound;
        set { if (Set(ref _sound, value)) NotifySound(); }
    }

    Tab? _partner;
    /// The other half of a split view, or null.
    public Tab? Partner
    {
        get => _partner;
        set { if (Set(ref _partner, value)) NotifySplit(); }
    }
    public bool IsSplit => _partner is not null;
    bool _splitLeft;
    /// The left (true) or right half of its split.
    public bool IsSplitLeft
    {
        get => _splitLeft;
        set { if (Set(ref _splitLeft, value)) NotifySplit(); }
    }
    /// In the sidebar a pair sits together in one box: the left half on top, the right below.
    /// With one half pinned, the other has a box of its own in the list.
    bool Boxed => _partner is { } p && !_pinned && !p._pinned;
    public bool IsSplitTop => Boxed && _splitLeft;
    public bool IsSplitBottom => Boxed && !_splitLeft;
    /// Which side of the page it's on: the left or right half of a square.
    public string SplitSideGlyph => _splitLeft ? "" : ""; // dock left : dock right
    public string SplitSideTip => _splitLeft ? "Left side of the split view" : "Right side of the split view";
    public Microsoft.UI.Xaml.CornerRadius SplitCorners => !IsSplit ? new(6) : !Boxed ? new(8) : _splitLeft ? new(8, 8, 0, 0) : new(0, 0, 8, 8);
    public Microsoft.UI.Xaml.Thickness SplitEdges => !IsSplit ? new(0) : !Boxed ? new(1) : _splitLeft ? new(1, 1, 1, 0) : new(1, 0, 1, 1);
    void NotifySplit() => Notify(nameof(IsSplit), nameof(IsSplitTop), nameof(IsSplitBottom), nameof(SplitSideGlyph),
        nameof(SplitSideTip), nameof(SplitCorners), nameof(SplitEdges));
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

    /// The last picture of its page as it was on screen (a JPEG), and the address it
    /// shows: laid over the page while the tab wakes. Kept only while Dungaw runs.
    public byte[]? Picture { get; internal set; }
    public string? PictureUrl { get; internal set; }

    /// What was typed in a blank tab's field and not yet gone to, kept while you look
    /// elsewhere (another app, another tab) so it's still there when you come back.
    /// Kept only while Dungaw runs.
    public string Draft { get; set; } = "";

    /// In the background, for a private tab (whose choices last only as long as the tab).
    public Store.SiteBackground PrivateBackground { get; set; }
    /// A private tab's permission choices, gone with the tab.
    internal Dictionary<string, Store.SiteDecision> PrivatePermissions { get; } = [];

    /// Whether it has a page view yet (it was selected at least once).
    public bool HasView { get; internal set; }

    // What the page view and the blocker keep about the page, not shown.
    internal string PageUrl { get; set; } = "";
    /// A tab or window a page opened: the opener's page, and when. Its first
    /// steps are checked against the lists' $popup rules (an ad often opens a
    /// blank tab first and sends it on after).
    internal string? PopupFrom { get; set; }
    internal DateTime PopupOpened { get; set; }
    /// When the page last opened a pop-up: watched a moment for being sent on to an ad ($popunder).
    internal DateTime? PopunderSince { get; set; }
    /// A page the blocker stopped, shown in its place: "Open it anyway" goes there once.
    internal string? AllowedPage { get; set; }
    internal string? PendingTopUri { get; set; }
    internal PageExemption Exemption { get; set; }
    internal string? PageScriptId { get; set; }
    /// Which page script that is, counting up: a newer one is never replaced by an older.
    internal int PageScriptNumber { get; set; }
    /// The newest navigation, to tell when one it replaced is the one that ended.
    internal ulong NavigationId { get; set; }
    /// The sites of the page's frames seen so far, whose scriptlets its page script carries.
    internal HashSet<string> FrameHosts { get; } = new(StringComparer.Ordinal);
    /// The hosts of all its frames, those within frames too: their workers are this page's.
    internal HashSet<string> WorkerHosts { get; } = new(StringComparer.Ordinal);
    /// Its page's process has stopped, and nothing has loaded since.
    internal bool PageStopped { get; set; }
    /// When its page's process stopped, in the last minute.
    internal List<DateTime> Crashes { get; } = [];
    internal string? SharedScriptId { get; set; }
    internal string? BridgeScriptId { get; set; }
    internal string? SoundScriptId { get; set; }
    /// Whether a page has ever started showing in it (false while only a download came).
    internal bool HasContent { get; set; }


    public override string ToString() => DisplayTitle;
}
