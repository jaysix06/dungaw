using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Dungaw.Look;

/// A fine speckle over the glass (Settings › Appearance › Grain): one small tile of
/// noise, made once, laid edge to edge. WinUI's brushes don't tile, so it is
/// a canvas of images sharing the one bitmap, as many as the window needs.
public sealed class GrainLayer : Canvas
{
    const int TileSize = 160;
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
        var pixels = new byte[TileSize * TileSize * 4];
        var random = new Random(1729);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte alpha = (byte)random.Next(0, 256);
            byte shade = random.Next(2) == 0 ? (byte)0 : (byte)255;
            // Premultiplied BGRA.
            byte value = (byte)(shade * alpha / 255);
            pixels[i] = pixels[i + 1] = pixels[i + 2] = value;
            pixels[i + 3] = alpha;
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
