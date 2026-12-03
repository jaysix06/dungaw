using Dungaw.Wall;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dungaw.Look;

/// The panels' ground (PanelBrush in Design.xaml): glass on a glass window,
/// the old opaque colour on Solid and Mica. One brush serves every panel; each
/// samples what is behind it. GlassLook.Apply sets what all of them are.
public sealed partial class GlassBrush : XamlCompositionBrushBase
{
    static readonly List<WeakReference<GlassBrush>> Live = [];
    static GlassKind _kind = GlassKind.Opaque;
    static double _clear = 0.5;
    /// The effects couldn't be built on this machine: clear glass's plain sheet instead.
    static bool _noEffects;

    /// Set in the dark dictionary: the dark sheet.
    public bool Dark { get; set; }

    /// The colour on Solid and Mica (today's panel colour), and wherever the
    /// compositor can't draw effects (high contrast, some remote sessions).
    public Color Opaque
    {
        get => _opaque;
        set { _opaque = value; FallbackColor = value; Rebuild(); }
    }
    Color _opaque = Microsoft.UI.Colors.White;

    bool _connected;

    public GlassBrush()
    {
        lock (Live) Live.Add(new WeakReference<GlassBrush>(this));
    }

    /// What every panel's glass is now.
    internal static void Set(GlassKind kind, double clear)
    {
        if (kind == _kind && Math.Abs(clear - _clear) < 0.001) return;
        _kind = kind; _clear = clear;
        List<GlassBrush> brushes = [];
        lock (Live)
        {
            Live.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in Live) if (w.TryGetTarget(out var b)) brushes.Add(b);
        }
        foreach (var brush in brushes) brush.Rebuild();
    }

    protected override void OnConnected()
    {
        _connected = true;
        Rebuild();
    }

    protected override void OnDisconnected()
    {
        _connected = false;
        CompositionBrush?.Dispose();
        CompositionBrush = null;
    }

    void Rebuild()
    {
        if (!_connected) return;
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        var old = CompositionBrush;
        CompositionBrush = Make(compositor);
        if (old is not null && !ReferenceEquals(old, CompositionBrush)) old.Dispose();
    }

    CompositionBrush Make(Compositor compositor)
    {
        var kind = _kind == GlassKind.Blur && _noEffects ? GlassKind.Tint : _kind;
        if (kind == GlassKind.Opaque) return compositor.CreateColorBrush(_opaque);
        var sheet = Colour(Glass.WithAlpha(Glass.Sheet(Dark), Glass.SheetAlpha(kind, Dark, _clear)));
        if (kind == GlassKind.Tint) return compositor.CreateColorBrush(sheet);
        try
        {
            var (scale, offset) = Glass.Lift(Dark);
            var graph = new CompositeEffect(
                new ColorMatrixEffect(
                    new GaussianBlurEffect(new CompositionEffectSourceParameter("Backdrop"), (float)Glass.Blur),
                    Glass.Matrix(Glass.Saturation(Dark), scale, offset)),
                new FloodEffect(sheet));
            var brush = compositor.CreateEffectFactory(graph).CreateBrush();
            brush.SetSourceParameter("Backdrop", compositor.CreateBackdropBrush());
            return brush;
        }
        catch (Exception e)
        {
            // Once: clear glass from here on, and a note of why.
            _noEffects = true;
            App.WriteCrash(new InvalidOperationException("Glass: the blur couldn't be built; panels use a plain sheet.", e));
            var plain = Colour(Glass.WithAlpha(Glass.Sheet(Dark), Glass.SheetAlpha(GlassKind.Tint, Dark, _clear)));
            return compositor.CreateColorBrush(plain);
        }
    }

    internal static Color Colour(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
}

/// The glass of everything that isn't the window itself: panels, fields,
/// flyouts, the dim behind a panel. On Solid and Mica it is all as it was.
public static class GlassLook
{
    public static GlassKind Kind { get; private set; } = GlassKind.Opaque;
    static Color _accent = Microsoft.UI.Colors.Gray;
    static double _clear = 0.5;
    static readonly Windows.UI.ViewManagement.UISettings Ui = new();

    /// The ground the window is on (Settings › Appearance), the space's colour and Transparency.
    public static void Apply(string ground, Color accent, double clear)
    {
        // Windows' transparency effects off (or battery saver): no glass anywhere.
        var kind = Glass.KindFor(ground);
        if (kind != GlassKind.Opaque && !Ui.AdvancedEffectsEnabled) kind = GlassKind.Opaque;
        Kind = kind; _accent = accent; _clear = clear;
        GlassBrush.Set(kind, clear);
        foreach (var dark in new[] { false, true })
        {
            var theme = dark ? ElementTheme.Dark : ElementTheme.Light;
            Gradient(theme, "PanelBorderBrush", Glass.Edge(kind, dark));
            Gradient(theme, "FieldEdgeBrush", Glass.FieldEdge(kind, dark));
            var (rest, focused) = Glass.Field(kind, dark);
            Solid(theme, "FieldBrush", rest);
            Solid(theme, "FieldFocusedBrush", focused);
            Solid(theme, "ScrimBrush", Glass.Scrim(kind, dark));
        }
        GlassShadow.Refresh();
    }

    static void Solid(ElementTheme theme, string key, uint argb)
    {
        if (Palette.Entry(key, theme) is SolidColorBrush brush) brush.Color = GlassBrush.Colour(argb);
    }

    static void Gradient(ElementTheme theme, string key, (uint Top, uint Bottom) edge)
    {
        if (Palette.Entry(key, theme) is not LinearGradientBrush brush || brush.GradientStops.Count < 2) return;
        brush.GradientStops[0].Color = GlassBrush.Colour(edge.Top);
        brush.GradientStops[^1].Color = GlassBrush.Colour(edge.Bottom);
    }

    // ------------------------------------------------------------ flyouts

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase, object> Dressed = new();
    static Style? _flyoutStyle, _menuStyle;

    /// A flyout (a menu, the site card, extensions) in frosted glass on a glass
    /// window: its own window, blurred by Windows over whatever is under it,
    /// the page included. As before on Solid and Mica.
    public static void Dress(Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase flyout)
    {
        if (Dressed.TryGetValue(flyout, out _)) return;
        Dressed.Add(flyout, true);
        flyout.Opening += (_, _) => Clothe(flyout);
    }

    static void Clothe(Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase flyout)
    {
        bool glass = Kind != GlassKind.Opaque;
        bool dark = Palette.Theme == ElementTheme.Dark;
        if (glass)
        {
            flyout.ShouldConstrainToRootBounds = false;
            if (flyout.SystemBackdrop is not FrostedBackdrop frosted) flyout.SystemBackdrop = frosted = new FrostedBackdrop();
            frosted.Tint(_accent, _clear, dark);
        }
        else flyout.SystemBackdrop = null;
        switch (flyout)
        {
            case Microsoft.UI.Xaml.Controls.Flyout f:
                f.FlyoutPresenterStyle = glass ? _flyoutStyle ??= Clear(typeof(Microsoft.UI.Xaml.Controls.FlyoutPresenter)) : null;
                break;
            case Microsoft.UI.Xaml.Controls.MenuFlyout m:
                m.MenuFlyoutPresenterStyle = glass ? _menuStyle ??= Clear(typeof(Microsoft.UI.Xaml.Controls.MenuFlyoutPresenter)) : null;
                break;
        }
    }

    /// A presenter with no ground of its own, so the flyout's backdrop shows.
    static Style Clear(Type presenter)
    {
        var style = new Style(presenter);
        if (Application.Current.Resources.TryGetValue(presenter == typeof(Microsoft.UI.Xaml.Controls.MenuFlyoutPresenter)
                ? "DefaultMenuFlyoutPresenterStyle" : "DefaultFlyoutPresenterStyle", out var based) && based is Style b)
            style.BasedOn = b;
        style.Setters.Add(new Setter(Microsoft.UI.Xaml.Controls.Control.BackgroundProperty, Palette.Transparent));
        return style;
    }
}
