namespace Dungaw.Wall;

/// An image as 0xAARRGGBB pixels, row by row. All of the wall's drawing works on
/// these, so it's plain code that runs anywhere and can be tested.
public sealed class Pixels
{
    public int Width { get; }
    public int Height { get; }
    public uint[] Data { get; }

    public Pixels(int width, int height, uint[]? data = null)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        Width = width;
        Height = height;
        Data = data ?? new uint[width * height];
        if (Data.Length != width * height) throw new ArgumentException("Pixel count doesn't match the size.");
    }

    public uint this[int x, int y]
    {
        get => Data[y * Width + x];
        set => Data[y * Width + x] = value;
    }

    public static uint Rgb(int r, int g, int b) =>
        0xFF000000u | ((uint)Math.Clamp(r, 0, 255) << 16) | ((uint)Math.Clamp(g, 0, 255) << 8) | (uint)Math.Clamp(b, 0, 255);

    public static (int R, int G, int B) Split(uint c) => ((int)(c >> 16) & 255, (int)(c >> 8) & 255, (int)c & 255);

    /// Perceived brightness, 0..1.
    public static double Luma(uint c)
    {
        var (r, g, b) = Split(c);
        return (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
    }

    public static uint Parse(string hex)
    {
        var h = hex.TrimStart('#');
        return h.Length == 6 && uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out var v)
            ? 0xFF000000u | v : 0xFF808080u;
    }

    public static uint Mix(uint a, uint b, double t)
    {
        var (ar, ag, ab) = Split(a);
        var (br, bg, bb) = Split(b);
        return Rgb((int)Math.Round(ar + (br - ar) * t), (int)Math.Round(ag + (bg - ag) * t), (int)Math.Round(ab + (bb - ab) * t));
    }

    /// The colour at (x, y) in a picture of another size, stretched to cover this one
    /// (cropped, never squashed), nearest pixel; centred unless framed otherwise (Framing).
    public uint SampleCover(double u, double v, int targetWidth, int targetHeight,
        double focusX = 0.5, double focusY = 0.5, double zoom = 1)
    {
        var (scale, offX, offY) = Framing.Place(Width, Height, targetWidth, targetHeight, focusX, focusY, zoom);
        int sx = Math.Clamp((int)((u + offX) / scale), 0, Width - 1);
        int sy = Math.Clamp((int)((v + offY) / scale), 0, Height - 1);
        return this[sx, sy];
    }

    /// This picture redrawn at another size (cover; centred, or framed by a focus and zoom).
    public Pixels Cover(int width, int height, double focusX = 0.5, double focusY = 0.5, double zoom = 1)
    {
        var (scale, offX, offY) = Framing.Place(Width, Height, width, height, focusX, focusY, zoom);
        var result = new Pixels(width, height);
        for (int y = 0; y < height; y++)
        {
            int sy = Math.Clamp((int)((y + 0.5 + offY) / scale), 0, Height - 1);
            for (int x = 0; x < width; x++)
                result[x, y] = this[Math.Clamp((int)((x + 0.5 + offX) / scale), 0, Width - 1), sy];
        }
        return result;
    }

    /// Contrast around the middle: 1 = unchanged, 1.5 = stronger, 0.5 = flatter.
    public Pixels WithContrast(double amount)
    {
        if (Math.Abs(amount - 1) < 0.001) return this;
        var result = new Pixels(Width, Height);
        for (int i = 0; i < Data.Length; i++)
        {
            var (r, g, b) = Split(Data[i]);
            int C(int v) => (int)Math.Round((v - 128) * amount + 128);
            result.Data[i] = Rgb(C(r), C(g), C(b));
        }
        return result;
    }
}
