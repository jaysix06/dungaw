using System.Numerics;
using Dungaw.Wall;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Dungaw.Look;

/// look:GlassShadow.On="True" (the panels' style sets it): a soft shadow under
/// the card, the shape of its round corners. It is drawn on a layer of its own
/// just behind the card (a visual laid on the card itself would cover what is in it).
public sealed class GlassShadow
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(GlassShadow), new PropertyMetadata(false, (d, e) =>
        {
            if (d is FrameworkElement card && e.NewValue is true && e.OldValue is not true)
                Shade.For(card, dark => Glass.Shadow(GlassLook.Kind, dark), null);
        }));

    public static bool GetOn(DependencyObject o) => (bool)o.GetValue(OnProperty);
    public static void SetOn(DependencyObject o, bool value) => o.SetValue(OnProperty, value);

    static readonly List<WeakReference<Shade>> Live = [];

    /// A shadow (or a glow) of another look under any element in a panel: its
    /// colour, offset and softness asked for each time it is painted (Paint
    /// after what they depend on changes), its corners those given or the element's own.
    public static Shade Under(FrameworkElement element, Func<bool, (uint Colour, double Down, double Soft)> look, Func<float>? corner = null) =>
        Shade.For(element, look, corner);

    /// The ground changed: every shadow takes its colour for it.
    internal static void Refresh()
    {
        lock (Live)
        {
            Live.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in Live) if (w.TryGetTarget(out var shade)) shade.Paint();
        }
    }

    public sealed class Shade
    {
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, Shade> Shades = new();

        readonly FrameworkElement _card;
        readonly Func<bool, (uint Colour, double Down, double Soft)> _look;
        readonly Func<float>? _corner;
        Canvas? _host;
        SpriteVisual? _visual;
        DropShadow? _shadow;
        ShapeVisual? _shape;
        CompositionRoundedRectangleGeometry? _outline;
        CompositionVisualSurface? _surface;

        Shade(FrameworkElement card, Func<bool, (uint, double, double)> look, Func<float>? corner)
        {
            _card = card;
            _look = look;
            _corner = corner;
            card.Loaded += (_, _) => Place();
            card.SizeChanged += (_, _) => Fit();
            // Moved without changing size (a new margin, re-centred above the page):
            // no SizeChanged comes, so it's fitted again once the move is laid out.
            card.RegisterPropertyChangedCallback(FrameworkElement.MarginProperty, (_, _) => FitAfterLayout());
            card.RegisterPropertyChangedCallback(FrameworkElement.HorizontalAlignmentProperty, (_, _) => FitAfterLayout());
            card.ActualThemeChanged += (_, _) => Paint();
            if (card.IsLoaded) Place();
        }

        public static Shade For(FrameworkElement card, Func<bool, (uint, double, double)> look, Func<float>? corner)
        {
            if (Shades.TryGetValue(card, out var existing)) return existing;
            var shade = new Shade(card, look, corner);
            Shades.Add(card, shade);
            lock (Live) Live.Add(new WeakReference<Shade>(shade));
            return shade;
        }

        /// Its layer, behind the card: beside it in its panel, or with the card
        /// put into a grid of its own when it is all a control holds (a panel's card).
        void Place()
        {
            if (_host is not null) return;
            var host = new Canvas { IsHitTestVisible = false };
            switch (_card.Parent)
            {
                case Panel panel:
                    Grid.SetRow(host, Grid.GetRow(_card)); Grid.SetRowSpan(host, Grid.GetRowSpan(_card));
                    Grid.SetColumn(host, Grid.GetColumn(_card)); Grid.SetColumnSpan(host, Grid.GetColumnSpan(_card));
                    Canvas.SetZIndex(host, Canvas.GetZIndex(_card));
                    _host = host;
                    panel.Children.Insert(panel.Children.IndexOf(_card), host);
                    break;
                case UserControl control when ReferenceEquals(control.Content, _card):
                    _host = host;
                    control.Content = null;
                    var grid = new Grid();
                    grid.Children.Add(host);
                    grid.Children.Add(_card);
                    control.Content = grid;
                    break;
                default:
                    return;
            }
            // Its layer shows only as much as the card does.
            _card.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => host.Visibility = _card.Visibility);
            host.Visibility = _card.Visibility;
            host.SizeChanged += (_, _) => Fit();
            Build();
            Fit();
        }

        void Build()
        {
            var compositor = CompositionTarget.GetCompositorForCurrentThread();
            _outline = compositor.CreateRoundedRectangleGeometry();
            var fill = compositor.CreateSpriteShape(_outline);
            fill.FillBrush = compositor.CreateColorBrush(Microsoft.UI.Colors.Black);
            _shape = compositor.CreateShapeVisual();
            _shape.Shapes.Add(fill);
            _surface = compositor.CreateVisualSurface();
            _surface.SourceVisual = _shape;
            _shadow = compositor.CreateDropShadow();
            _shadow.Mask = compositor.CreateSurfaceBrush(_surface);
            _visual = compositor.CreateSpriteVisual();
            _visual.Shadow = _shadow;
            ElementCompositionPreview.SetElementChildVisual(_host!, _visual);
            Paint();
        }

        bool _fitPending;

        /// Fits it once the next layout pass has put the element where it now goes.
        public void FitAfterLayout()
        {
            if (_fitPending) return;
            _fitPending = true;
            void Once(object? sender, object e)
            {
                _card.LayoutUpdated -= Once;
                _fitPending = false;
                Fit();
            }
            _card.LayoutUpdated += Once;
        }

        /// Fits it to the element again (its corners changed, say).
        public void Fit()
        {
            if (_host is null || _visual is null) return;
            // Nothing in it now (the field went elsewhere): no shadow either.
            if (_card.ActualWidth <= 0 || _card.ActualHeight <= 0) { _visual.Size = Vector2.Zero; return; }
            var at = _card.TransformToVisual(_host).TransformPoint(new Windows.Foundation.Point(0, 0));
            var size = new Vector2((float)_card.ActualWidth, (float)_card.ActualHeight);
            float corner = _corner?.Invoke() ?? _card switch
            {
                Border b => (float)b.CornerRadius.TopLeft,
                Grid g => (float)g.CornerRadius.TopLeft,
                Control c => (float)c.CornerRadius.TopLeft,
                _ => 10,
            };
            _visual.Offset = new Vector3((float)at.X, (float)at.Y, 0);
            _visual.Size = size;
            _shape!.Size = size;
            _surface!.SourceSize = size;
            _outline!.Size = size;
            _outline.CornerRadius = new Vector2(corner);
        }

        /// Fades the glow out (its element has gone somewhere for a while) or back in.
        public void Show(bool on, int ms = 200)
        {
            if (_visual is null) return;
            var fade = _visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertExpressionKeyFrame(0, "this.StartingValue");
            fade.InsertKeyFrame(1, on ? 1 : 0, Motion.Out());
            fade.Duration = TimeSpan.FromMilliseconds(Motion.On ? ms : 1);
            _visual.StartAnimation("Opacity", fade);
        }

        public void Paint()
        {
            if (_shadow is null) return;
            bool dark = _card.ActualTheme == ElementTheme.Dark;
            var (colour, down, soft) = _look(dark);
            if (_outline is not null && _corner is not null) _outline.CornerRadius = new Vector2(_corner());
            _shadow.Color = GlassBrush.Colour(colour);
            _shadow.Offset = new Vector3(0, (float)down, 0);
            _shadow.BlurRadius = (float)soft;
        }
    }
}
