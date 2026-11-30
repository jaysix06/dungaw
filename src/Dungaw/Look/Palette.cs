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
    // white on dark, each with a little of the space's colour so they belong to
    // it, and the quieter ones still well clear of grey-on-grey.
    static readonly Color LightText = Color.FromArgb(255, 0x12, 0x12, 0x14);
    static readonly Color LightIcon = Color.FromArgb(255, 0x34, 0x34, 0x38);
    static readonly Color LightMuted = Color.FromArgb(255, 0x56, 0x56, 0x5C);
    static readonly Color DarkText = Color.FromArgb(255, 0xF4, 0xF4, 0xF5);
    static readonly Color DarkIcon = Color.FromArgb(255, 0xD8, 0xD8, 0xDC);
    static readonly Color DarkMuted = Color.FromArgb(255, 0xAE, 0xAE, 0xB4);

    /// Tints the text, icon and quiet text colours of both modes with the space's
    /// colour. The brushes are shared, so everything drawn with them follows.
    public static void TintText(Color accent)
    {
        Tint(ElementTheme.Light, "TextBrush", LightText, accent, 0.06);
        Tint(ElementTheme.Light, "IconBrush", LightIcon, accent, 0.16);
        Tint(ElementTheme.Light, "MutedTextBrush", LightMuted, accent, 0.18);
        Tint(ElementTheme.Dark, "TextBrush", DarkText, accent, 0.05);
        Tint(ElementTheme.Dark, "IconBrush", DarkIcon, accent, 0.14);
        Tint(ElementTheme.Dark, "MutedTextBrush", DarkMuted, accent, 0.16);
    }

    static void Tint(ElementTheme theme, string key, Color baseColour, Color accent, double amount)
    {
        if (Dictionary(theme) is { } dict && dict.TryGetValue(key, out var value) && value is SolidColorBrush brush)
            brush.Color = Grounds.Mix(baseColour, accent, amount);
    }
}
