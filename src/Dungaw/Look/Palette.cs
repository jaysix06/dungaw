using Dungaw.Wall;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dungaw.Look;

/// The window's colours (Design.xaml) for code that sets them itself. They are
/// looked up for the mode the window is in, which can differ from Windows' own
/// (Settings › Appearance › Light and dark); a plain lookup in the app's
/// resources would give Windows' mode instead.
public static class Palette
{
    /// The mode the window is in; MainWindow keeps it current.
    public static ElementTheme Theme { get; set; } = ElementTheme.Light;

    public static Brush Brush(string key) => Brush(key, Theme);

    public static Brush Brush(string key, ElementTheme theme)
    {
        if (Dictionary(theme) is { } dict && dict.TryGetValue(key, out var value) && value is Brush brush) return brush;
        return (Brush)Application.Current.Resources[key];
    }

    /// A solid brush's colour, for what takes a colour rather than a brush (the caption buttons).
    public static Color ColorOf(string key, ElementTheme theme) =>
        Brush(key, theme) is SolidColorBrush solid ? solid.Color : Microsoft.UI.Colors.Transparent;

    /// "#RRGGBB" as a colour; grey if it isn't one.
    public static Color Parse(string hex)
    {
        var (r, g, b) = Pixels.Split(Pixels.Parse(hex));
        return Color.FromArgb(255, (byte)r, (byte)g, (byte)b);
    }

    public static readonly SolidColorBrush Transparent = new(Microsoft.UI.Colors.Transparent);

    /// The resource itself in that mode's dictionary, to change it in place (glass).
    public static object? Entry(string key, ElementTheme theme) =>
        Dictionary(theme) is { } dict && dict.TryGetValue(key, out var value) ? value : null;

    static ResourceDictionary? Dictionary(ElementTheme theme)
    {
        var name = theme == ElementTheme.Dark ? "Dark" : "Light";
        foreach (var merged in Application.Current.Resources.MergedDictionaries)
            if (merged.ThemeDictionaries.TryGetValue(name, out var d) && d is ResourceDictionary rd && rd.ContainsKey("TextBrush"))
                return rd;
        return null;
    }

    // ------------------------------------------------------------ text and icons

    // The text and icons on the column and the frame: near black on light, near
    // white on dark (Design.xaml), each with a little of the space's colour so
    // they belong to it, and the quieter ones still well clear of grey-on-grey.
    static readonly Dictionary<(ElementTheme, string), Color> Untinted = [];

    /// Tints the text, icon and quiet text colours of both modes with the space's
    /// colour. The brushes are shared, so everything drawn with them follows.
    public static void TintText(Color accent)
    {
        Tint(ElementTheme.Light, "TextBrush", accent, 0.06);
        Tint(ElementTheme.Light, "IconBrush", accent, 0.16);
        Tint(ElementTheme.Light, "MutedTextBrush", accent, 0.18);
        Tint(ElementTheme.Dark, "TextBrush", accent, 0.05);
        Tint(ElementTheme.Dark, "IconBrush", accent, 0.14);
        Tint(ElementTheme.Dark, "MutedTextBrush", accent, 0.16);
    }

    // ------------------------------------------------------------ private

    /// A private tab's marks (its wash, its dashed edge, its lock) in the space's
    /// colour: as it is on light, a little lighter on dark so it still reads.
    /// Each keeps its own strength (the wash faint, the edge firmer).
    public static void TintPrivate(Color accent)
    {
        var light = accent;
        var dark = Grounds.Mix(accent, Microsoft.UI.Colors.White, 0.3);
        foreach (var key in new[] { "PrivateBrush", "PrivateTintBrush", "PrivateStrokeBrush" })
        {
            Recolour(ElementTheme.Light, key, light);
            Recolour(ElementTheme.Dark, key, dark);
        }
    }

    static void Recolour(ElementTheme theme, string key, Color colour)
    {
        if (Dictionary(theme) is not { } dict || !dict.TryGetValue(key, out var value) || value is not SolidColorBrush brush) return;
        brush.Color = Color.FromArgb(brush.Color.A, colour.R, colour.G, colour.B);
    }

    static void Tint(ElementTheme theme, string key, Color accent, double amount)
    {
        if (Dictionary(theme) is not { } dict || !dict.TryGetValue(key, out var value) || value is not SolidColorBrush brush) return;
        if (!Untinted.TryGetValue((theme, key), out var original)) Untinted[(theme, key)] = original = brush.Color;
        brush.Color = Grounds.Mix(original, accent, amount);
    }
}

/// The colours the window's grounds share.
public static class Grounds
{
    public static Color Base(bool dark) => dark ? Color.FromArgb(255, 0x1C, 0x1C, 0x1C) : Color.FromArgb(255, 0xF3, 0xF3, 0xF3);

    /// Glass's sheet: white, or near black (Wall.Glass).
    public static Color Sheet(bool dark) => dark ? Color.FromArgb(255, 0x1E, 0x1E, 0x22) : Color.FromArgb(255, 0xFF, 0xFF, 0xFF);

    /// Mica's usual colour, a first guess before the screen is sampled.
    public static Color Mica(bool dark) => dark ? Color.FromArgb(255, 0x20, 0x20, 0x20) : Base(dark);

    /// Solid: on dark the grey of the welcome's card, neutral whatever the space's
    /// colour (SidebarEdgeBrush matches it); on light a touch of that colour.
    public static Color Solid(Color accent, bool dark) =>
        dark ? Color.FromArgb(255, 0x25, 0x25, 0x28) : Mix(Base(false), accent, 0.07);

    public static Color Mix(Color a, Color b, double t)
    {
        var (r, g, bl) = Pixels.Split(Pixels.Mix(Pack(a), Pack(b), t));
        return Color.FromArgb(255, (byte)r, (byte)g, (byte)bl);
    }

    static uint Pack(Color c) => Pixels.Rgb(c.R, c.G, c.B);
}
