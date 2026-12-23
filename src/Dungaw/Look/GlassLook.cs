using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Dungaw.Wall;

namespace Dungaw.Look;

/// The ground of what isn't the window itself. Panels, flyouts and menus are solid
/// on a solid window, and Mica on every other (Mica, frosted and clear glass).
/// Fields, the edges of panels and the dim behind them are glass on a glass window.
public static class GlassLook
{
    public static GlassKind Kind { get; private set; } = GlassKind.Opaque;
    /// Whether panels, flyouts and menus are Mica: on every ground but Solid.
    public static bool Mica { get; private set; }
    static readonly Windows.UI.ViewManagement.UISettings Ui = new();

    /// The ground the window is on (Settings › Appearance).
    public static void Apply(string ground)
    {
        // Windows' transparency effects off (or battery saver): no glass anywhere.
        var kind = Glass.KindFor(ground);
        if (kind != GlassKind.Opaque && !Ui.AdvancedEffectsEnabled) kind = GlassKind.Opaque;
        Kind = kind;
        Mica = Glass.PanelsAreMica(ground) && Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported();
        foreach (var dark in new[] { false, true })
        {
            var theme = dark ? ElementTheme.Dark : ElementTheme.Light;
            Gradient(theme, "PanelBorderBrush", Glass.Edge(kind, dark));
            Gradient(theme, "FieldEdgeBrush", Glass.FieldEdge(kind, dark));
            var (rest, focused) = Glass.Field(kind, dark);
            Solid(theme, "FieldBrush", rest);
            Solid(theme, "FieldFocusedBrush", focused);
            Solid(theme, "ScrimBrush", Glass.Scrim(kind, dark));
            if (Palette.Entry("HeadingGroundBrush", theme) is SolidColorBrush heading)
                heading.Color = Mica ? Microsoft.UI.Colors.Transparent : Palette.ColorOf("PanelBrush", theme);
        }
        GlassShadow.Refresh();
        Look.Mica.Refresh();
    }

    /// A colour written 0xAARRGGBB, as Wall.Glass has them.
    internal static Color Colour(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    static void Solid(ElementTheme theme, string key, uint argb)
    {
        if (Palette.Entry(key, theme) is SolidColorBrush brush) brush.Color = Colour(argb);
    }

    static void Gradient(ElementTheme theme, string key, (uint Top, uint Bottom) edge)
    {
        if (Palette.Entry(key, theme) is not LinearGradientBrush brush || brush.GradientStops.Count < 2) return;
        brush.GradientStops[0].Color = Colour(edge.Top);
        brush.GradientStops[^1].Color = Colour(edge.Bottom);
    }

    // ------------------------------------------------------------ flyouts

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase, object> Dressed = new();
    /// The presenters' styles made so far: for a menu or not, Mica or solid, dark or light.
    static readonly Dictionary<(bool Menu, bool Mica, bool Dark), Style> Presenters = [];

    /// A flyout (a menu, the site card, extensions) on Mica, or on the panels'
    /// solid colour on a solid window.
    public static T Dress<T>(T flyout) where T : Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase
    {
        if (Dressed.TryGetValue(flyout, out _)) return flyout;
        Dressed.Add(flyout, true);
        flyout.Opening += (_, _) => { CrashWatch.Step("opened a " + flyout.GetType().Name); Clothe(flyout); };
        // Dressed while opening (a menu filled as it opens): this time too.
        Clothe(flyout);
        return flyout;
    }

    static void Clothe(Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase flyout)
    {
        // A flyout is in the mode of what it opens from.
        var theme = flyout.Target?.ActualTheme ?? Palette.Theme;
        if (Mica)
        {
            flyout.ShouldConstrainToRootBounds = false;
            if (flyout.SystemBackdrop is not MicaGround mica) flyout.SystemBackdrop = mica = new MicaGround();
            mica.Theme = theme;
        }
        else flyout.SystemBackdrop = null;
        switch (flyout)
        {
            case Microsoft.UI.Xaml.Controls.Flyout f: f.FlyoutPresenterStyle = Presenter(menu: false, theme); break;
            case Microsoft.UI.Xaml.Controls.MenuFlyout m: m.MenuFlyoutPresenterStyle = Presenter(menu: true, theme); break;
        }
    }

    /// A presenter with nothing of its own over the Mica, or in the panels' solid colour.
    static Style Presenter(bool menu, ElementTheme theme)
    {
        var key = (menu, Mica, theme == ElementTheme.Dark);
        if (Presenters.TryGetValue(key, out var made)) return made;
        var style = new Style(menu ? typeof(Microsoft.UI.Xaml.Controls.MenuFlyoutPresenter) : typeof(Microsoft.UI.Xaml.Controls.FlyoutPresenter));
        if (Application.Current.Resources.TryGetValue(menu ? "DefaultMenuFlyoutPresenterStyle" : "DefaultFlyoutPresenterStyle", out var based) && based is Style b)
            style.BasedOn = b;
        style.Setters.Add(new Setter(Microsoft.UI.Xaml.Controls.Control.BackgroundProperty,
            Mica ? Palette.Transparent : Palette.Brush("PanelBrush", theme)));
        // A flyout isn't inside the window's content, so plain text in it doesn't inherit the font there.
        style.Setters.Add(new Setter(Microsoft.UI.Xaml.Controls.Control.FontFamilyProperty, Fonts.Ui));
        return Presenters[key] = style;
    }
}
