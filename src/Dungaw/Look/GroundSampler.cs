using System.Runtime.InteropServices;

namespace Dungaw.Look;

/// How light the glass looks where the tabs sit: a few hundred dots of what is
/// on screen there (the window's glass with whatever is behind it showing
/// through), so the text on it can be dark on a light ground and light on a
/// dark one. Nothing is kept or sent anywhere; the sample is a 24×48 grid of
/// colours, averaged down from the screen and thrown away.
public static class GroundSampler
{
    const int SampleWidth = 24, SampleHeight = 48;

    /// The relative luminance (0 black to 1 white) most of the area has, from a
    /// rectangle in screen pixels; null if the screen couldn't be read.
    public static double? Luminance(int x, int y, int width, int height)
    {
        if (width < 4 || height < 4) return null;
        if (Sample(x, y, width, height, SampleWidth, SampleHeight) is not { } pixels) return null;
        // The middle value, not the mean: the text and the tab in front are a
        // small share of the area and shouldn't sway it.
        var values = pixels.Select(p => Relative((byte)(p >> 16), (byte)(p >> 8), (byte)p)).Order().ToArray();
        return values[values.Length / 2];
    }

    /// The average colour of a small rectangle of the screen, in screen pixels.
    public static Windows.UI.Color? Colour(int x, int y, int width, int height)
    {
        if (Sample(x, y, Math.Max(1, width), Math.Max(1, height), 1, 1) is not [var p]) return null;
        return Windows.UI.Color.FromArgb(255, (byte)(p >> 16), (byte)(p >> 8), (byte)p);
    }

    /// A rectangle of the screen shrunk to columns x rows dots, each the average of
    /// its block, as 0xRRGGBB; null if the screen couldn't be read.
    static int[]? Sample(int x, int y, int width, int height, int columns, int rows)
    {
        nint screen = GetDC(0);
        if (screen == 0) return null;
        nint memory = CreateCompatibleDC(screen);
        nint bitmap = CreateCompatibleBitmap(screen, columns, rows);
        nint old = SelectObject(memory, bitmap);
        try
        {
            SetStretchBltMode(memory, 4); // HALFTONE: each dot the average of its block
            SetBrushOrgEx(memory, 0, 0, 0);
            if (!StretchBlt(memory, 0, 0, columns, rows, screen, x, y, width, height, 0x00CC0020)) return null;
            var info = new BitmapInfoHeader
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = columns, Height = -rows, Planes = 1, BitCount = 32,
            };
            var pixels = new int[columns * rows];
            SelectObject(memory, old);
            return GetDIBits(memory, bitmap, 0, rows, pixels, ref info, 0) == 0 ? null : pixels;
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    static double Relative(byte r, byte g, byte b) => 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);

    static double Linear(byte c)
    {
        double v = c / 255.0;
        return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [DllImport("user32.dll")] static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(nint dc, int x, int y, nint previous);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(nint dest, int dx, int dy, int dw, int dh, nint src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] static extern int GetDIBits(nint dc, nint bitmap, int start, int lines, [Out] int[] bits, ref BitmapInfoHeader info, uint usage);
}
