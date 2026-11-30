using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Dungaw.Tabs;

/// A named set of tabs and pins. The one in front lives in the TabList; the
/// others keep their tabs (and any page views already made) here until chosen.
public sealed class Space : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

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

    public static Windows.UI.Color ColorOf(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length != 6 || !uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out var v))
            return Colors.Gray;
        return Windows.UI.Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    public Brush IconBrush => IsActive
        ? new SolidColorBrush(ColorOf(Accent))
        : Look.Palette.Brush("IconBrush");

    /// The mode or the colours changed: the brushes are looked up again.
    public void RefreshLook() => Notify(nameof(IconBrush), nameof(BackBrush));

    public Brush BackBrush
    {
        get
        {
            if (!IsActive) return new SolidColorBrush(Colors.Transparent);
            var c = ColorOf(Accent);
            return new SolidColorBrush(Windows.UI.Color.FromArgb(0x26, c.R, c.G, c.B));
        }
    }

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
}
