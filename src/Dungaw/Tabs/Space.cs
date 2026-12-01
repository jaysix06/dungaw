using Microsoft.UI.Xaml.Media;
using Dungaw.Look;

namespace Dungaw.Tabs;

/// A named set of tabs and pins. The one in front lives in the TabList; the
/// others keep their tabs (and any page views already made) here until chosen.
public sealed class Space : Observable
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];

    string _name = "Home";
    public string Name { get => _name; set => Set(ref _name, value); }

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
