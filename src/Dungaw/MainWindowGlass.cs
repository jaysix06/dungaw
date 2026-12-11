using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Streams;

namespace Dungaw;

/// Glass over the page. The engine draws a page beneath the window's own
/// drawing, where a panel's glass can't see it: over a page, the glass would blur
/// only the empty ground around it. So while a panel (or the side out at the
/// window's edge) covers the page, a picture of the page lies over it, and the
/// glass blurs that. The picture lies only under the glass (the panel's card, the
/// side), and the rest of the page goes on moving: a picture over all of it
/// froze a playing video while its sound went on.
public sealed partial class MainWindow
{
    int _stillTurn;

    /// The glass the picture lies under now.
    FrameworkElement? _stillsUnder;

    /// A picture of the page for over's glass (a panel, or the side at the edge).
    async void TakeStills(FrameworkElement over)
    {
        if (Look.GlassLook.Kind == Wall.GlassKind.Opaque) return;
        // One already there (a panel in place of another, or over the side at the
        // edge), taken a moment ago: moved under the new glass.
        if (PageStills.Visibility == Visibility.Visible)
        {
            CutStills(over);
            return;
        }
        int turn = ++_stillTurn;
        var shots = new List<(FrameworkElement View, BitmapImage Picture)>();
        try
        {
            foreach (var view in _pages.OnScreen().ToList())
            {
                using var stream = new InMemoryRandomAccessStream();
                await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, stream);
                if (turn != _stillTurn) return;
                stream.Seek(0);
                var picture = new BitmapImage();
                await picture.SetSourceAsync(stream);
                if (turn != _stillTurn) return;
                // A picture that isn't the page's size (the engine's idea of it can
                // lag behind) would show the page shrunk or cropped: no picture
                // then, and the glass blurs the window's ground instead.
                double scale = view.XamlRoot?.RasterizationScale ?? 1;
                double wide = view.ActualWidth * scale, high = view.ActualHeight * scale;
                App.Debug($"glass: picture {picture.PixelWidth}x{picture.PixelHeight}, page {wide:0}x{high:0} at {scale:0.##}");
                if (Math.Abs(picture.PixelWidth - wide) > Math.Max(4, wide * 0.02)
                    || Math.Abs(picture.PixelHeight - high) > Math.Max(4, high * 0.02)) return;
                shots.Add((view, picture));
            }
        }
        catch (Exception e) { App.Debug($"glass: no picture of the page ({e.Message})"); }
        if (turn != _stillTurn || shots.Count == 0) return;
        PageStills.Children.Clear();
        foreach (var (view, picture) in shots)
        {
            var at = view.TransformToVisual(PageStills)
                .TransformBounds(new Windows.Foundation.Rect(0, 0, view.ActualWidth, view.ActualHeight));
            var still = new Image { Source = picture, Width = at.Width, Height = at.Height, Stretch = Stretch.Fill };
            Canvas.SetLeft(still, at.X);
            Canvas.SetTop(still, at.Y);
            PageStills.Children.Add(still);
        }
        CutStills(over);
        PageStills.Visibility = Visibility.Visible;
    }

    /// The glass of a panel: its card (the panel itself fills the window).
    /// (GlassShadow puts a card that is all its panel holds into a grid of its own,
    /// after its shadow's layer: the card is the grid's last.)
    static FrameworkElement GlassOf(FrameworkElement panel) => panel switch
    {
        UserControl { Content: Grid { Children: [Canvas, FrameworkElement card] } } => card,
        UserControl { Content: FrameworkElement card } => card,
        _ => panel,
    };

    /// The picture cut to over's area, with a little to spare for its shadow, and
    /// cut again as that changes size (laid out only after it's asked for, or the
    /// window resized). Each picture is cut, not the layer they're on: that one's
    /// visual is already cut round (RoundFrameParts), and WinUI closes the app
    /// when an element's Clip goes on top of that.
    void CutStills(FrameworkElement? over)
    {
        if (!ReferenceEquals(_stillsUnder, over))
        {
            if (_stillsUnder is not null) _stillsUnder.SizeChanged -= OnStillsUnderSized;
            _stillsUnder = over;
            if (over is not null) over.SizeChanged += OnStillsUnderSized;
        }
        // In the page's place (the layer of pictures lies exactly over it, and
        // is laid out only once it shows).
        var area = default(Windows.Foundation.Rect);
        if (over is { ActualWidth: > 0, ActualHeight: > 0 })
        {
            // Enough for the blur at the glass's edges to read page, not ground;
            // little enough that no band of still picture shows beside a moving one.
            const double spare = 8;
            var at = over.TransformToVisual(PageHost)
                .TransformBounds(new Windows.Foundation.Rect(0, 0, over.ActualWidth, over.ActualHeight));
            area = new(at.X - spare, at.Y - spare, at.Width + 2 * spare, at.Height + 2 * spare);
        }
        // Not laid out yet: no picture until it is, rather than all of the page.
        foreach (var still in PageStills.Children.OfType<FrameworkElement>())
            still.Clip = new RectangleGeometry
            {
                Rect = area.IsEmpty || area.Width <= 0 ? default
                    : new(area.X - Canvas.GetLeft(still), area.Y - Canvas.GetTop(still), area.Width, area.Height),
            };
    }

    void OnStillsUnderSized(object sender, SizeChangedEventArgs e)
    {
        if (ReferenceEquals(sender, _stillsUnder)) CutStills(_stillsUnder);
    }

    /// The live page again.
    void DropStills()
    {
        _stillTurn++;
        PageStills.Visibility = Visibility.Collapsed;
        PageStills.Children.Clear();
        CutStills(null);
    }

    /// Once the panel has gone: unless another has come meanwhile.
    async void DropStillsAfter(Task leaving)
    {
        int turn = _stillTurn;
        try { await leaving; } catch { }
        if (turn != _stillTurn || Look.Motion.IsShown(Scrim)) return;
        // The side still out at the edge: the picture back under it.
        if (_sidebarAtEdge) CutStills(Sidebar);
        else DropStills();
    }
}
