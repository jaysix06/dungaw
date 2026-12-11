using Dungaw.Wall;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dungaw.Look;

/// The panels' ground (PanelBrush in Design.xaml): glass on a glass window,
/// the old opaque colour on Solid and Mica. One brush serves every panel; each
/// samples what is behind it. GlassLook.Apply sets what all of them are.
///
/// The effect is made once for each kind of glass and mode; Transparency and
/// Grain only change the sheet's colour and the grain's opacity on the brush,
/// so dragging their sliders makes nothing new.
public sealed partial class GlassBrush : XamlCompositionBrushBase
{
    static readonly List<WeakReference<GlassBrush>> Live = [];
    static GlassKind _kind = GlassKind.Opaque;
    static double _clear = 0.5;
    static double _grain;
    /// The effects couldn't be built on this machine: opaque panels instead.
    static bool _noEffects;
    static readonly Dictionary<(GlassKind, bool), CompositionEffectFactory> Factories = [];
    /// What can change on a made brush. Arrays, not [...] at the call: the app is
    /// compiled ahead of time, and Windows can only be handed a list whose type
    /// is known when it is built (a collection expression's isn't).
    static readonly string[] GlassLive = ["Sheet.Color", "Grain.Opacity"];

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
    /// The kind the brush now on screen was made for.
    GlassKind? _made;

    public GlassBrush()
    {
        lock (Live) Live.Add(new WeakReference<GlassBrush>(this));
    }

    /// What every panel's glass is now: its kind, Transparency, and the grain's opacity.
    internal static void Set(GlassKind kind, double clear, double grain)
    {
        if (kind == _kind && Math.Abs(clear - _clear) < 0.001 && Math.Abs(grain - _grain) < 0.001) return;
        _kind = kind; _clear = clear; _grain = grain;
        List<GlassBrush> brushes = [];
        lock (Live)
        {
            Live.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in Live) if (w.TryGetTarget(out var b)) brushes.Add(b);
        }
        foreach (var brush in brushes)
            if (brush._made == kind) brush.Tune(); else brush.Rebuild();
        GrainBrush.SetAll(grain);
    }

    protected override void OnConnected()
    {
        _connected = true;
        Rebuild();
    }

    protected override void OnDisconnected()
    {
        _connected = false;
        _made = null;
        var old = CompositionBrush;
        CompositionBrush = null;
        Retire(old);
    }

    void Rebuild()
    {
        if (!_connected) return;
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        var old = CompositionBrush;
        CompositionBrush = Make(compositor);
        Tune();
        if (!ReferenceEquals(old, CompositionBrush)) Retire(old);
    }

    /// A brush that has just left the screen goes once the compositor has
    /// finished with it, not in the middle of the frame that swapped it out.
    internal static void Retire(CompositionBrush? old)
    {
        if (old is null) return;
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (queue is null || !queue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => old.Dispose())) old.Dispose();
    }

    /// The sheet's colour and the grain on the brush there is.
    void Tune()
    {
        if (CompositionBrush is not CompositionEffectBrush brush) return;
        brush.Properties.InsertColor("Sheet.Color", Colour(Glass.WithAlpha(Glass.Sheet(Dark), Glass.SheetAlpha(_kind, Dark, _clear))));
        brush.Properties.InsertScalar("Grain.Opacity", (float)_grain);
    }

    CompositionBrush Make(Compositor compositor)
    {
        // Without the blur, a sheet over a page would let its text through: opaque instead.
        if (_kind == GlassKind.Opaque || _noEffects)
        {
            _made = GlassKind.Opaque;
            return compositor.CreateColorBrush(_opaque);
        }
        try
        {
            if (!Factories.TryGetValue((_kind, Dark), out var factory))
            {
                var (scale, offset) = Glass.Lift(Dark);
                var graph = new CompositeEffect(
                    new ColorMatrixEffect(
                        new GaussianBlurEffect(new CompositionEffectSourceParameter("Backdrop"), (float)Glass.BlurFor(_kind)),
                        Glass.Matrix(Glass.Saturation(Dark), scale, offset)),
                    new FloodEffect(Microsoft.UI.Colors.Transparent) { Name = "Sheet" },
                    GrainBrush.Layer());
                Factories[(_kind, Dark)] = factory = compositor.CreateEffectFactory(graph, GlassLive);
            }
            var brush = factory.CreateBrush();
            brush.SetSourceParameter("Backdrop", compositor.CreateBackdropBrush());
            brush.SetSourceParameter("Noise", GrainBrush.Noise(compositor));
            _made = _kind;
            return brush;
        }
        catch (Exception e)
        {
            // Once: opaque panels from here on, and a note of why.
            _noEffects = true;
            _made = GlassKind.Opaque;
            App.WriteCrash(new InvalidOperationException("Glass: the blur couldn't be built; panels stay opaque.", e));
            return compositor.CreateColorBrush(_opaque);
        }
    }

    internal static Color Colour(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
}

/// The grain alone, for a flyout's ground over the frosted backdrop Windows
/// draws under it (Settings › Appearance › Grain), as the window has it.
public sealed partial class GrainBrush : XamlCompositionBrushBase
{
    static readonly List<WeakReference<GrainBrush>> Live = [];
    static double _grain;
    static CompositionEffectFactory? _factory;
    static readonly string[] GrainLive = ["Grain.Opacity"];
    static CompositionSurfaceBrush? _noise;
    static bool _broken;

    public GrainBrush()
    {
        FallbackColor = Microsoft.UI.Colors.Transparent;
        lock (Live) Live.Add(new WeakReference<GrainBrush>(this));
    }

    /// The speckle, repeated without end and as faint as Grain says.
    internal static D2DEffect Layer() =>
        new OpacityEffect(new TileEffect(new CompositionEffectSourceParameter("Noise")), 0) { Name = "Grain" };

    /// The speckle's tile (the window's own, Look.GrainLayer), as a brush for an effect.
    internal static CompositionSurfaceBrush Noise(Compositor compositor)
    {
        if (_noise is not null) return _noise;
        int size = GrainLayer.TileSize;
        var png = Wall.Png.Encode(size, size, Wall.Png.Speckle(size));
        var surface = LoadedImageSurface.StartLoadFromStream(new MemoryStream(png).AsRandomAccessStream());
        _noise = compositor.CreateSurfaceBrush(surface);
        _noise.Stretch = CompositionStretch.None;
        return _noise;
    }

    internal static void SetAll(double grain)
    {
        _grain = grain;
        List<GrainBrush> brushes = [];
        lock (Live)
        {
            Live.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in Live) if (w.TryGetTarget(out var b)) brushes.Add(b);
        }
        foreach (var brush in brushes) brush.Tune();
    }

    protected override void OnConnected()
    {
        if (_broken || CompositionBrush is not null) { Tune(); return; }
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        try
        {
            _factory ??= compositor.CreateEffectFactory(Layer(), GrainLive);
            var brush = _factory.CreateBrush();
            brush.SetSourceParameter("Noise", Noise(compositor));
            CompositionBrush = brush;
            Tune();
        }
        catch (Exception e)
        {
            _broken = true;
            App.WriteCrash(new InvalidOperationException("Glass: the grain couldn't be built; flyouts go without.", e));
        }
    }

    protected override void OnDisconnected()
    {
        var old = CompositionBrush;
        CompositionBrush = null;
        GlassBrush.Retire(old);
    }

    void Tune()
    {
        if (CompositionBrush is CompositionEffectBrush brush) brush.Properties.InsertScalar("Grain.Opacity", (float)_grain);
    }
}

/// The glass of everything that isn't the window itself: panels, fields,
/// flyouts, the dim behind a panel. On Solid and Mica it is all as it was.
public static class GlassLook
{
    public static GlassKind Kind { get; private set; } = GlassKind.Opaque;
    static Color _accent = Microsoft.UI.Colors.Gray;
    static double _clear = 0.5;
    static readonly Windows.UI.ViewManagement.UISettings Ui = new();

    /// The ground the window is on (Settings › Appearance), the space's colour,
    /// Transparency, and the grain's opacity (as the window's).
    public static void Apply(string ground, Color accent, double clear, double grain)
    {
        // Windows' transparency effects off (or battery saver): no glass anywhere.
        var kind = Glass.KindFor(ground);
        if (kind != GlassKind.Opaque && !Ui.AdvancedEffectsEnabled) kind = GlassKind.Opaque;
        Kind = kind; _accent = accent; _clear = clear;
        GlassBrush.Set(kind, clear, kind == GlassKind.Opaque ? 0 : grain);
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
    public static T Dress<T>(T flyout) where T : Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase
    {
        if (Dressed.TryGetValue(flyout, out _)) return flyout;
        Dressed.Add(flyout, true);
        flyout.Opening += (_, _) => Clothe(flyout);
        // Dressed while opening (a menu filled as it opens): this time too.
        Clothe(flyout);
        return flyout;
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

    /// A panel's card in a window of its own (MainWindowPanelWindows), dressed as a
    /// flyout is: on a glass window, Windows' frosted glass for the window and only
    /// the grain on the card, so the live page shows through; otherwise the card's
    /// own ground (PanelBrush, opaque there) and no backdrop.
    public static void DressPanel(Microsoft.UI.Xaml.Controls.Primitives.Popup window, Microsoft.UI.Xaml.Controls.Border card)
    {
        if (Kind != GlassKind.Opaque)
        {
            if (window.SystemBackdrop is not FrostedBackdrop frosted) window.SystemBackdrop = frosted = new FrostedBackdrop();
            frosted.Tint(_accent, _clear, Palette.Theme == ElementTheme.Dark);
            card.Background = Grain;
        }
        else
        {
            window.SystemBackdrop = null;
            card.ClearValue(Microsoft.UI.Xaml.Controls.Border.BackgroundProperty);
        }
    }

    static readonly GrainBrush Grain = new();

    /// A presenter whose ground is only the grain, so the flyout's backdrop shows.
    static Style Clear(Type presenter)
    {
        var style = new Style(presenter);
        if (Application.Current.Resources.TryGetValue(presenter == typeof(Microsoft.UI.Xaml.Controls.MenuFlyoutPresenter)
                ? "DefaultMenuFlyoutPresenterStyle" : "DefaultFlyoutPresenterStyle", out var based) && based is Style b)
            style.BasedOn = b;
        style.Setters.Add(new Setter(Microsoft.UI.Xaml.Controls.Control.BackgroundProperty, Grain));
        return style;
    }
}
