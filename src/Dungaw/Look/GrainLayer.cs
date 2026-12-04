using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Dungaw.Look;

/// A fine speckle over the glass (Settings › Appearance › Grain): one small tile of
/// noise, made once, laid edge to edge. WinUI's brushes don't tile, so it is
/// a canvas of images sharing the one bitmap, as many as the window needs.
public sealed partial class GrainLayer : Canvas
{
    internal const int TileSize = 160;
    static WriteableBitmap? _tile;

    public GrainLayer()
    {
        IsHitTestVisible = false;
        SizeChanged += (_, _) => Fill();
    }

    /// Light specks and dark, each faint, so it reads on light glass and dark.
    static WriteableBitmap Tile()
    {
        if (_tile is not null) return _tile;
        var bitmap = new WriteableBitmap(TileSize, TileSize);
        var pixels = Wall.Png.Speckle(TileSize);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            // Premultiplied BGRA (the speckle is grey, so the order doesn't matter).
            byte value = (byte)(pixels[i] * pixels[i + 3] / 255);
            pixels[i] = pixels[i + 1] = pixels[i + 2] = value;
        }
        using (var stream = bitmap.PixelBuffer.AsStream()) stream.Write(pixels, 0, pixels.Length);
        bitmap.Invalidate();
        return _tile = bitmap;
    }

    void Fill()
    {
        int across = (int)Math.Ceiling(ActualWidth / TileSize), down = (int)Math.Ceiling(ActualHeight / TileSize);
        int needed = Math.Max(0, across * down);
        var tile = Tile();
        while (Children.Count < needed)
            Children.Add(new Image { Source = tile, Width = TileSize, Height = TileSize, Stretch = Stretch.None });
        while (Children.Count > needed) Children.RemoveAt(Children.Count - 1);
        for (int i = 0; i < needed; i++)
        {
            SetLeft(Children[i], i % across * TileSize);
            SetTop(Children[i], i / across * TileSize);
        }
    }
}
