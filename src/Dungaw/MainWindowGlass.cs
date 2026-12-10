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
/// glass blurs that. The picture is the page as it was a moment ago, under the
/// dim, so nobody sees the swap.
public sealed partial class MainWindow
{
    int _stillTurn;

    async void TakeStills()
    {
        if (Look.GlassLook.Kind == Wall.GlassKind.Opaque || PageStills.Visibility == Visibility.Visible) return;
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
        PageStills.Visibility = Visibility.Visible;
    }

    /// The live page again.
    void DropStills()
    {
        _stillTurn++;
        PageStills.Visibility = Visibility.Collapsed;
        PageStills.Children.Clear();
    }

    /// Once the panel has gone: unless another has come meanwhile.
    async void DropStillsAfter(Task leaving)
    {
        int turn = _stillTurn;
        try { await leaving; } catch { }
        if (turn == _stillTurn && !Look.Motion.IsShown(Scrim) && !_sidebarAtEdge) DropStills();
    }
}
