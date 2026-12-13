using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Dungaw.Look;

/// The app's fonts for code-made controls. A FontFamily read from the resources
/// can't be cast in the AOT build (InvalidCastException), so these are made here,
/// from the same names Design.xaml gives (UiFont) and WinUI's symbol font.
public static class Fonts
{
    static FontFamily? _ui, _symbols;

    /// UiFont: Satoshi, then Segoe UI.
    public static FontFamily Ui => _ui ??= Find("UiFont")
        ?? new FontFamily("ms-appx:///Assets/Fonts/Satoshi-Variable.ttf#Satoshi Variable, Segoe UI Variable Text, Segoe UI");

    /// SymbolThemeFontFamily: the icon font WinUI draws its own glyphs in.
    public static FontFamily Symbols => _symbols ??= Find("SymbolThemeFontFamily")
        ?? new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

    static FontFamily? Find(string key)
    {
        try { return Application.Current.Resources.TryGetValue(key, out var value) ? value as FontFamily : null; }
        catch (Exception) { return null; }
    }
}
