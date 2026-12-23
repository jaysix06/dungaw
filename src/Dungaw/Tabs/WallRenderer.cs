using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Dungaw.Store;
using Dungaw.Wall;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace Dungaw.Tabs;

/// Draws the wall behind a blank tab: the source at the screen's own pixel size,
/// through the chosen effect, off the UI thread, and keeps the last result so
/// it costs nothing while you browse.
public static class WallRenderer
{
    static string? _pictureKey;
    /// The source picture, up to 40 MB: kept only until memory is tidied, and read
    /// again when it's wanted after that (the window's size or theme changed).
    static readonly WeakReference<Pixels?> Picture = new(null);

    /// The source picture at width x height pixels, or null when the wall is off.
    public static async Task<Pixels?> SourceAsync(WallPrefs prefs, int width, int height)
    {
        if (!prefs.IsOn) return null;
        var argument = WallPrefs.ArgumentOf(prefs.Source);
        switch (prefs.Kind)
        {
            case WallKind.Photo:
                return await PictureAsync(Path.Combine(AppContext.BaseDirectory, "Assets", "Walls", prefs.Photo!.Id + ".jpg")) is { } photo
                    ? await Task.Run(() => photo.Cover(width, height)) : null;
            case WallKind.Colour:
                return await Task.Run(() => Sources.Solid(argument, width, height));
            case WallKind.Gradient:
                var parts = argument.Split(',');
                return await Task.Run(() => Sources.Gradient(parts[0], parts.Length > 1 ? parts[1] : parts[0], width, height));
            case WallKind.Picture:
                var (x, y, zoom) = (prefs.PictureX, prefs.PictureY, prefs.PictureZoom);
                return await PictureAsync(argument) is { } own ? await Task.Run(() => own.Cover(width, height, x, y, zoom)) : null;
            default:
                return null;
        }
    }

    /// A picture read once and kept, for the wall and its previews.
    static async Task<Pixels?> PictureAsync(string path)
    {
        if (_pictureKey == path && Picture.TryGetTarget(out var kept)) return kept;
        var picture = await Task.Run(() => LoadPictureAsync(path));
        Picture.SetTarget(picture);
        _pictureKey = path;
        return picture;
    }

    /// Your picture small enough to drag about smoothly in Settings' framer, upright
    /// as the wall shows it; null if it can't be read.
    public static async Task<WriteableBitmap?> FramingPreviewAsync(string path, int maxSide = 1400)
    {
        var picture = await PictureAsync(path);
        if (picture is null) return null;
        double s = Math.Min(1, (double)maxSide / Math.Max(picture.Width, picture.Height));
        int w = Math.Max(1, (int)Math.Round(picture.Width * s)), h = Math.Max(1, (int)Math.Round(picture.Height * s));
        var small = s < 1 ? await Task.Run(() => picture.Cover(w, h)) : picture;
        return ToBitmap(small);
    }

    /// The finished wall. (Whoever shows it keeps it: the window draws it again only when
    /// the settings, its size or the theme change.)
    public static async Task<Pixels?> RenderAsync(WallPrefs prefs, int width, int height, bool dark)
    {
        if (!prefs.IsOn || width < 8 || height < 8) return null;
        var source = await SourceAsync(prefs, width, height);
        if (source is null) return null;
        var style = prefs.StyleFor(dark);
        return await Task.Run(() => Effects.Apply(source, style));
    }

    /// A small preview of one effect over the current source, for Settings.
    public static async Task<WriteableBitmap?> ThumbnailAsync(WallPrefs prefs, Effect effect, bool dark, int width = 132, int height = 82)
    {
        var source = await SourceAsync(prefs, width, height);
        if (source is null) return null;
        var style = prefs.StyleFor(dark, effect) with { Size = Math.Max(2, prefs.Size / 2) };
        var result = await Task.Run(() => Effects.Apply(source, style));
        return ToBitmap(result);
    }

    public static WriteableBitmap ToBitmap(Pixels p)
    {
        var bitmap = new WriteableBitmap(p.Width, p.Height);
        // A pixel is already blue, green, red, alpha in memory (0xAARRGGBB, low byte first), and
        // opaque: a row at a time, straight in, with no second copy of the whole picture.
        using (var stream = bitmap.PixelBuffer.AsStream())
            for (int y = 0; y < p.Height; y++)
                stream.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(p.Data.AsSpan(y * p.Width, p.Width)));
        bitmap.Invalidate();
        return bitmap;
    }

    static async Task<Pixels?> LoadPictureAsync(string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            // Pictures bigger than a large screen are read smaller: plenty for a wall.
            double scale = Math.Min(1, 3840.0 / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
            var transform = new BitmapTransform
            {
                ScaledWidth = (uint)Math.Max(1, decoder.PixelWidth * scale),
                ScaledHeight = (uint)Math.Max(1, decoder.PixelHeight * scale),
                InterpolationMode = BitmapInterpolationMode.Fant,
            };
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
            var bytes = data.DetachPixelData();
            int w = (int)transform.ScaledWidth, h = (int)transform.ScaledHeight;
            var p = new Pixels(w, h);
            for (int i = 0; i < w * h; i++)
                p.Data[i] = 0xFF000000u | ((uint)bytes[i * 4 + 2] << 16) | ((uint)bytes[i * 4 + 1] << 8) | bytes[i * 4];
            return p;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
