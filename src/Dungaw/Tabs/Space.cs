using Microsoft.UI.Xaml.Media;
using Dungaw.Look;

namespace Dungaw.Tabs;

/// A named set of tabs and pins. The one in front lives in the TabList; the
/// others keep their tabs (and any page views already made) here until chosen.
public sealed class Space : Observable
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];

    /// The engine profile its everyday tabs open in: its own cookies, sign-ins and site storage.
    public string Profile { get; init; } = Store.SessionState.SharedProfile;

    /// Every tab in it is private, in its in-memory profile.
    public bool Private { get; init; }

    Store.SpaceLock? _lock;
    /// Asked for before its tabs are shown; null for none.
    public Store.SpaceLock? Lock
    {
        get => _lock;
        set { if (Set(ref _lock, value)) Notify(nameof(IsLocked), nameof(LockBadge), nameof(Tip)); }
    }

    bool _unlocked;
    /// Opened with its PIN or password since Dungaw started (or since it was made).
    public bool Unlocked
    {
        get => _unlocked;
        set { if (Set(ref _unlocked, value)) Notify(nameof(IsLocked), nameof(LockBadge), nameof(Tip)); }
    }

    /// Has a lock and hasn't been opened: its tabs aren't shown.
    public bool IsLocked => _lock is not null && !_unlocked;

    /// A small lock on its button while it's locked.
    public Microsoft.UI.Xaml.Visibility LockBadge =>
        IsLocked ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    /// Its button's tooltip: its name, and whether it's locked or private.
    public string Tip => _name + (IsLocked ? " (locked)" : Private ? " (private)" : "");

    string _name = "Home";
    public string Name { get => _name; set { if (Set(ref _name, value)) Notify(nameof(Tip)); } }

    string _icon = Store.SpaceLook.Icons[0];
    public string Icon { get => _icon; set => Set(ref _icon, value); }

    string _accent = Store.SpaceLook.Accents[0];
    public string Accent
    {
        get => _accent;
        set { if (Set(ref _accent, value)) Notify(nameof(IconBrush), nameof(BackBrush)); }
    }

    bool _active;
    public bool IsActive
    {
        get => _active;
        set { if (Set(ref _active, value)) Notify(nameof(IconBrush), nameof(BackBrush)); }
    }

    /// The tabs while another space is in front.
    public List<Tab> Pinned { get; set; } = [];
    public List<Tab> Normal { get; set; } = [];
    public Tab? Selected { get; set; }

    public IEnumerable<Tab> All => Pinned.Concat(Normal);

    /// The space in front shows its icon in its own colour; the others are plain.
    public Brush IconBrush => IsActive
        ? new SolidColorBrush(Palette.Parse(Accent))
        : Palette.Brush("IconBrush");

    /// The space in front sits on the same soft fill as the tab in front.
    public Brush BackBrush => IsActive ? Palette.Brush("ListViewItemBackgroundSelected") : Palette.Transparent;

    /// The mode or the colours changed: the brushes are looked up again.
    public void RefreshLook() => Notify(nameof(IconBrush), nameof(BackBrush));
}
