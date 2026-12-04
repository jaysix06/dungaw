using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Look;
using Dungaw.Store;
using Dungaw.Tabs;
using Dungaw.Wall;

namespace Dungaw;

// Settings › Blank tab › Your picture: the framer. The picture in a frame the
// shape of the page, placed with the same Framing as the wall, so what you
// frame here is what a blank tab shows. Drag to move it, scroll or slide to zoom.
public sealed partial class SettingsPanel
{
    /// The page area's size, for the frame's shape.
    public Func<Windows.Foundation.Size>? PageSize { get; set; }

    const double FrameWidth = 440;

    WriteableBitmap? _frameBitmap;
    string? _framePath;
    bool _framing;
    Windows.Foundation.Point _dragFrom;
    (double X, double Y) _dragStartOffset;
    Debounce? _frameSave;

    void ShowFramer(bool show)
    {
        if (show && Wall.Kind != WallKind.Picture) return;
        if (show == Motion.IsShown(WallFramer)) return;
        Motion.Toggle(WallFramer, show, e => Motion.FadeUp(e, 0, 8, 300), Motion.Exit);
        if (!show) return;
        WallSourceExtras.Visibility = Visibility.Visible;
        ShapeFrame();
        _ = LoadFramePictureAsync();
    }

    void OnWallFrameClick(object sender, RoutedEventArgs e) => ShowFramer(!Motion.IsShown(WallFramer));
    void OnWallFrameDoneClick(object sender, RoutedEventArgs e) { SaveFrameNow(); ShowFramer(false); }

    void OnWallFrameResetClick(object sender, RoutedEventArgs e)
    {
        Wall.ResetFraming();
        _framing = true;
        WallZoomSlider.Value = 1;
        _framing = false;
        PlaceFramePicture(animate: true);
        SaveFrameSoon();
    }

    /// The frame as wide as the panel allows and as tall as the page is, for its width.
    void ShapeFrame()
    {
        var page = PageSize?.Invoke() ?? new Windows.Foundation.Size(16, 10);
        double ratio = page.Width > 8 && page.Height > 8 ? page.Height / page.Width : 10.0 / 16;
        WallFrameBox.Width = FrameWidth;
        WallFrameBox.Height = Math.Clamp(FrameWidth * ratio, 160, 340);
    }

    async Task LoadFramePictureAsync()
    {
        var path = WallPrefs.ArgumentOf(Wall.Source);
        _framing = true;
        WallZoomSlider.Value = Wall.PictureZoom;
        _framing = false;
        if (path != _framePath || _frameBitmap is null)
        {
            WallFrameImage.Opacity = 0;
            var bitmap = await WallRenderer.FramingPreviewAsync(path);
            if (WallPrefs.ArgumentOf(Wall.Source) != path) return; // another picture came meanwhile
            _frameBitmap = bitmap;
            _framePath = path;
            WallFrameImage.Source = bitmap;
            if (bitmap is not null) _ = Motion.FadeIn(WallFrameImage, Motion.Fade);
        }
        PlaceFramePicture();
    }

    double FrameW => WallFrameCanvas.ActualWidth > 0 ? WallFrameCanvas.ActualWidth : WallFrameBox.Width - 2;
    double FrameH => WallFrameCanvas.ActualHeight > 0 ? WallFrameCanvas.ActualHeight : WallFrameBox.Height - 2;

    (double Scale, double OffX, double OffY) FramePlacement() =>
        Framing.Place(_frameBitmap!.PixelWidth, _frameBitmap.PixelHeight, FrameW, FrameH, Wall.PictureX, Wall.PictureY, Wall.PictureZoom);

    /// The picture where the framing says, cropped to the frame.
    void PlaceFramePicture(bool animate = false)
    {
        WallFrameCanvas.Clip = new RectangleGeometry { Rect = new(0, 0, FrameW, FrameH) };
        if (_frameBitmap is null) return;
        var (scale, offX, offY) = FramePlacement();
        WallFrameImage.Width = _frameBitmap.PixelWidth * scale;
        WallFrameImage.Height = _frameBitmap.PixelHeight * scale;
        Canvas.SetLeft(WallFrameImage, -offX);
        Canvas.SetTop(WallFrameImage, -offY);
        if (animate) _ = Motion.Pop(WallFrameImage, 0, 0.97f);
    }

    /// Takes a placement (after a drag or a zoom) as the framing, kept inside the picture.
    void SetFraming(double scale, double offX, double offY)
    {
        if (_frameBitmap is null) return;
        var (x, y) = Framing.Focus(_frameBitmap.PixelWidth, _frameBitmap.PixelHeight, FrameW, FrameH, scale, offX, offY);
        Wall.PictureX = Math.Clamp(x, 0, 1);
        Wall.PictureY = Math.Clamp(y, 0, 1);
        // Back through Place, so a drag past an edge stops at it.
        var (_, cx, cy) = FramePlacement();
        (Wall.PictureX, Wall.PictureY) = Framing.Focus(_frameBitmap.PixelWidth, _frameBitmap.PixelHeight, FrameW, FrameH, scale, cx, cy);
        PlaceFramePicture();
        SaveFrameSoon();
    }

    void OnWallFrameSizeChanged(object sender, SizeChangedEventArgs e) => PlaceFramePicture();

    void OnWallFramePressed(object sender, PointerRoutedEventArgs e)
    {
        if (_frameBitmap is null) return;
        WallFrameCanvas.CapturePointer(e.Pointer);
        _dragFrom = e.GetCurrentPoint(WallFrameCanvas).Position;
        var (_, offX, offY) = FramePlacement();
        _dragStartOffset = (offX, offY);
        ProtectedCursor = Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.SizeAll);
        e.Handled = true;
    }

    void OnWallFrameMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_frameBitmap is null || WallFrameCanvas.PointerCaptures is not { Count: > 0 }) return;
        var at = e.GetCurrentPoint(WallFrameCanvas).Position;
        var (scale, _, _) = FramePlacement();
        SetFraming(scale, _dragStartOffset.X - (at.X - _dragFrom.X), _dragStartOffset.Y - (at.Y - _dragFrom.Y));
        e.Handled = true;
    }

    void OnWallFrameReleased(object sender, PointerRoutedEventArgs e)
    {
        WallFrameCanvas.ReleasePointerCaptures();
        ProtectedCursor = null;
    }

    /// The wheel zooms around the pointer: the part of the picture under it stays there.
    void OnWallFrameWheel(object sender, PointerRoutedEventArgs e)
    {
        if (_frameBitmap is null) return;
        var point = e.GetCurrentPoint(WallFrameCanvas);
        double zoom = Math.Clamp(Wall.PictureZoom * Math.Pow(1.0015, point.Properties.MouseWheelDelta), 1, Framing.MaxZoom);
        ZoomAround(zoom, point.Position.X, point.Position.Y);
        _framing = true;
        WallZoomSlider.Value = zoom;
        _framing = false;
        e.Handled = true;
    }

    void OnWallZoomChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_state is null || _framing || _frameBitmap is null) return;
        ZoomAround(e.NewValue, FrameW / 2, FrameH / 2);
    }

    void ZoomAround(double zoom, double x, double y)
    {
        var (scale, offX, offY) = FramePlacement();
        double px = (offX + x) / scale, py = (offY + y) / scale; // the picture's point under (x, y)
        Wall.PictureZoom = Math.Round(zoom, 3);
        var (scale2, _, _) = FramePlacement();
        SetFraming(scale2, px * scale2 - x, py * scale2 - y);
    }

    void SaveFrameSoon()
    {
        _frameSave ??= new Debounce(DispatcherQueue, 150, FrameSaved);
        _frameSave.Poke();
    }

    void SaveFrameNow()
    {
        _frameSave?.Cancel();
        FrameSaved();
    }

    /// The blank tab behind redraws, and so do the style previews.
    void FrameSaved()
    {
        WallSaved();
        _ = RefreshPreviewsAsync();
    }
}
