namespace Dungaw.Wall;

public enum Effect { None, Dithered, Characters, Pixelated, Halftone, FloydSteinberg, Atkinson, Scanlines }

/// How the wall is drawn: the effect, its dot or cell size in screen pixels, and,
/// for the two-tone styles, the ink and paper colours.
public sealed record WallStyle(
    Effect Effect = Effect.Dithered,
    int Size = 4,
    double Contrast = 1.0,
    bool Colored = true,
    string Ramp = "classic",
    string Ink = "#E8E6DF",
    string Paper = "#121214");

/// The effects, modelled on Zeron's: each takes a picture already at the size of
/// the screen area and redraws it on that screen's own pixel grid.
public static class Effects
{
    public static readonly IReadOnlyList<(Effect Effect, string Name)> All =
    [
        (Effect.None, "Plain"),
        (Effect.Dithered, "Dithered"),
        (Effect.Characters, "Characters"),
        (Effect.Pixelated, "Pixelated"),
        (Effect.Halftone, "Halftone"),
        (Effect.FloydSteinberg, "Diffused"),
        (Effect.Atkinson, "Atkinson"),
        (Effect.Scanlines, "Scanlines"),
    ];

    public static Pixels Apply(Pixels source, WallStyle style)
    {
        var src = source.WithContrast(style.Contrast);
        int size = Math.Clamp(style.Size, 1, 64);
        return style.Effect switch
        {
            Effect.Dithered => Dither(src, size),
            Effect.Characters => Characters(src, size, style),
            Effect.Pixelated => Pixelate(src, size),
            Effect.Halftone => Halftone(src, size, style),
            Effect.FloydSteinberg => Diffuse(src, size, style, atkinson: false),
            Effect.Atkinson => Diffuse(src, size, style, atkinson: true),
            Effect.Scanlines => Scanlines(src, size),
            _ => src,
        };
    }

    static readonly int[] Bayer4 = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    /// The colour turned up until its brightest channel is full (hue and saturation kept).
    public static uint FullValue(uint c)
    {
        var (r, g, b) = Pixels.Split(c);
        int max = Math.Max(r, Math.Max(g, b));
        if (max == 0) return Pixels.Rgb(0, 0, 0);
        double k = 255.0 / max;
        return Pixels.Rgb((int)Math.Round(r * k), (int)Math.Round(g * k), (int)Math.Round(b * k));
    }

    static uint Scale(uint c, double k)
    {
        var (r, g, b) = Pixels.Split(c);
        return Pixels.Rgb((int)Math.Round(r * k), (int)Math.Round(g * k), (int)Math.Round(b * k));
    }

    /// Zeron's dithering: one sample per dot, at its centre on the screen's grid;
    /// the colour at full value where its brightest channel passes the dot's 4x4
    /// Bayer threshold, else 8% of it.
    public static Pixels Dither(Pixels src, int dot)
    {
        var dst = new Pixels(src.Width, src.Height);
        for (int cy = 0; cy * dot < src.Height; cy++)
            for (int cx = 0; cx * dot < src.Width; cx++)
            {
                int sx = Math.Min(cx * dot + dot / 2, src.Width - 1), sy = Math.Min(cy * dot + dot / 2, src.Height - 1);
                uint c = src[sx, sy];
                var (r, g, b) = Pixels.Split(c);
                double brightest = Math.Max(r, Math.Max(g, b)) / 255.0;
                double threshold = (Bayer4[(cy % 4) * 4 + cx % 4] + 0.5) / 16.0;
                uint outC = brightest > threshold ? FullValue(c) : Scale(c, 0.08);
                Fill(dst, cx * dot, cy * dot, dot, dot, outC);
            }
        return dst;
    }

    public static Pixels Pixelate(Pixels src, int block)
    {
        var dst = new Pixels(src.Width, src.Height);
        for (int y0 = 0; y0 < src.Height; y0 += block)
            for (int x0 = 0; x0 < src.Width; x0 += block)
                Fill(dst, x0, y0, block, block, Average(src, x0, y0, block, block));
        return dst;
    }

    /// Dots whose size follows brightness: coloured light on dark, or ink on paper.
    static Pixels Halftone(Pixels src, int cell, WallStyle style)
    {
        cell = Math.Max(cell, 3);
        uint paper = style.Colored ? Pixels.Rgb(10, 10, 12) : Pixels.Parse(style.Paper);
        uint ink = Pixels.Parse(style.Ink);
        var dst = new Pixels(src.Width, src.Height);
        Array.Fill(dst.Data, paper);
        var level = Levels(src);
        for (int y0 = 0; y0 < src.Height; y0 += cell)
            for (int x0 = 0; x0 < src.Width; x0 += cell)
            {
                uint c = Average(src, x0, y0, cell, cell);
                double l = level(Pixels.Luma(c));
                double r = cell / 2.0 * 1.2 * Math.Sqrt(style.Colored ? l : 1 - l);
                uint dotC = style.Colored ? FullValue(c) : ink;
                double cx = x0 + cell / 2.0, cy = y0 + cell / 2.0;
                for (int y = y0; y < Math.Min(y0 + cell, src.Height); y++)
                    for (int x = x0; x < Math.Min(x0 + cell, src.Width); x++)
                        if ((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy) <= r * r)
                            dst[x, y] = dotC;
            }
        return dst;
    }

    /// Error-diffusion dithering on brightness, in dots of the given size, ink on paper.
    static Pixels Diffuse(Pixels src, int dot, WallStyle style, bool atkinson)
    {
        int gw = (src.Width + dot - 1) / dot, gh = (src.Height + dot - 1) / dot;
        var level = new double[gw * gh];
        var levels = Levels(src);
        for (int gy = 0; gy < gh; gy++)
            for (int gx = 0; gx < gw; gx++)
                level[gy * gw + gx] = levels(Pixels.Luma(src[Math.Min(gx * dot + dot / 2, src.Width - 1),
                                                            Math.Min(gy * dot + dot / 2, src.Height - 1)]));
        uint ink = Pixels.Parse(style.Ink), paper = Pixels.Parse(style.Paper);
        var dst = new Pixels(src.Width, src.Height);
        void Spread(int x, int y, double e)
        {
            if (x >= 0 && x < gw && y < gh) level[y * gw + x] += e;
        }
        for (int gy = 0; gy < gh; gy++)
            for (int gx = 0; gx < gw; gx++)
            {
                double old = level[gy * gw + gx];
                bool on = old >= 0.5;
                double err = old - (on ? 1 : 0);
                if (atkinson)
                {
                    double e = err / 8;
                    Spread(gx + 1, gy, e); Spread(gx + 2, gy, e);
                    Spread(gx - 1, gy + 1, e); Spread(gx, gy + 1, e); Spread(gx + 1, gy + 1, e);
                    Spread(gx, gy + 2, e);
                }
                else
                {
                    Spread(gx + 1, gy, err * 7 / 16);
                    Spread(gx - 1, gy + 1, err * 3 / 16); Spread(gx, gy + 1, err * 5 / 16); Spread(gx + 1, gy + 1, err / 16);
                }
                Fill(dst, gx * dot, gy * dot, dot, dot, on ? ink : paper);
            }
        return dst;
    }

    /// An old screen: every third line dark, and a faint red-green-blue mask.
    static Pixels Scanlines(Pixels src, int size)
    {
        int line = Math.Max(2, size);
        var dst = new Pixels(src.Width, src.Height);
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < src.Width; x++)
            {
                var (r, g, b) = Pixels.Split(src[x, y]);
                double k = (y % line) == line - 1 ? 0.35 : 1.0;
                int m = x % 3;
                dst[x, y] = Pixels.Rgb((int)(r * k * (m == 0 ? 1.0 : 0.82)),
                                       (int)(g * k * (m == 1 ? 1.0 : 0.82)),
                                       (int)(b * k * (m == 2 ? 1.0 : 0.82)));
            }
        return dst;
    }

    // ------------------------------------------------------------ characters

    /// Character sets, darkest to brightest.
    public static readonly IReadOnlyDictionary<string, string> Ramps = new Dictionary<string, string>
    {
        ["classic"] = " .:-=+*#%@",
        ["dots"] = " .:oO@",
        ["blocks"] = " ░▒▓█",
    };

    /// 5x7 glyphs, one row per entry, high bit on the left.
    static readonly Dictionary<char, byte[]> Font = new()
    {
        [' '] = [0, 0, 0, 0, 0, 0, 0],
        ['.'] = [0, 0, 0, 0, 0, 0b01100, 0b01100],
        [':'] = [0, 0b01100, 0b01100, 0, 0b01100, 0b01100, 0],
        ['-'] = [0, 0, 0, 0b11111, 0, 0, 0],
        ['='] = [0, 0, 0b11111, 0, 0b11111, 0, 0],
        ['+'] = [0, 0b00100, 0b00100, 0b11111, 0b00100, 0b00100, 0],
        ['*'] = [0, 0b10101, 0b01110, 0b11111, 0b01110, 0b10101, 0],
        ['#'] = [0b01010, 0b01010, 0b11111, 0b01010, 0b11111, 0b01010, 0b01010],
        ['%'] = [0b11001, 0b11010, 0b00010, 0b00100, 0b01000, 0b01011, 0b10011],
        ['@'] = [0b01110, 0b10001, 0b10111, 0b10101, 0b10111, 0b10000, 0b01111],
        ['o'] = [0, 0, 0b01110, 0b10001, 0b10001, 0b10001, 0b01110],
        ['O'] = [0b01110, 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01110],
    };

    /// Coverage of the shade blocks, for the "blocks" set.
    static double BlockCoverage(char c) => c switch
    {
        '░' => 0.25, '▒' => 0.5, '▓' => 0.75, '█' => 1.0, _ => 0,
    };

    /// The picture drawn as characters, one per cell, picked by brightness: coloured
    /// (each character in its cell's colour, at full value, on near-black) or ink on paper.
    static Pixels Characters(Pixels src, int size, WallStyle style)
    {
        int cw = Math.Max(size, 4), ch = Math.Max((int)Math.Round(cw * 1.6), 6);
        var ramp = Ramps.TryGetValue(style.Ramp, out var r) ? r : Ramps["classic"];
        uint paper = style.Colored ? Pixels.Rgb(8, 8, 10) : Pixels.Parse(style.Paper);
        uint ink = Pixels.Parse(style.Ink);
        var dst = new Pixels(src.Width, src.Height);
        Array.Fill(dst.Data, paper);
        var level = Levels(src);
        for (int y0 = 0; y0 < src.Height; y0 += ch)
            for (int x0 = 0; x0 < src.Width; x0 += cw)
            {
                uint c = Average(src, x0, y0, cw, ch);
                double l = level(Pixels.Luma(c));
                int index = Math.Clamp((int)Math.Round(l * (ramp.Length - 1)), 0, ramp.Length - 1);
                char glyph = ramp[index];
                uint fg = style.Colored ? FullValue(c) : ink;
                double cover = BlockCoverage(glyph);
                for (int y = y0; y < Math.Min(y0 + ch, src.Height); y++)
                    for (int x = x0; x < Math.Min(x0 + cw, src.Width); x++)
                    {
                        bool on;
                        if (cover > 0)
                            on = (Bayer4[(y % 4) * 4 + x % 4] + 0.5) / 16.0 < cover;
                        else if (Font.TryGetValue(glyph, out var rows))
                        {
                            // A pixel's gap on the right and two below, so characters don't run together.
                            int ix = x - x0, iy = y - y0;
                            if (ix >= cw - 1 || iy >= ch - 2) on = false;
                            else
                            {
                                int gx = ix * 5 / (cw - 1), gy = iy * 7 / (ch - 2);
                                on = ((rows[gy] >> (4 - gx)) & 1) == 1;
                            }
                        }
                        else on = false;
                        if (on) dst[x, y] = fg;
                    }
            }
        return dst;
    }

    // ------------------------------------------------------------ helpers

    /// The picture's own darkest and brightest (2nd and 98th percentile), so a dark
    /// scene still uses every character and dot size, not just the dimmest few.
    static Func<double, double> Levels(Pixels p)
    {
        var hist = new int[256];
        int step = Math.Max(1, p.Data.Length / 20000);
        int n = 0;
        for (int i = 0; i < p.Data.Length; i += step) { hist[(int)(Pixels.Luma(p.Data[i]) * 255)]++; n++; }
        int lo = 0, hi = 255, acc = 0;
        for (int i = 0; i < 256; i++) { acc += hist[i]; if (acc >= n * 0.02) { lo = i; break; } }
        acc = 0;
        for (int i = 255; i >= 0; i--) { acc += hist[i]; if (acc >= n * 0.02) { hi = i; break; } }
        if (hi - lo < 8) return l => l;
        double a = lo / 255.0, b = hi / 255.0;
        return l => Math.Clamp((l - a) / (b - a), 0, 1);
    }

    static void Fill(Pixels p, int x0, int y0, int w, int h, uint c)
    {
        int x1 = Math.Min(x0 + w, p.Width), y1 = Math.Min(y0 + h, p.Height);
        for (int y = y0; y < y1; y++)
            Array.Fill(p.Data, c, y * p.Width + x0, x1 - x0);
    }

    static uint Average(Pixels p, int x0, int y0, int w, int h)
    {
        int x1 = Math.Min(x0 + w, p.Width), y1 = Math.Min(y0 + h, p.Height);
        long r = 0, g = 0, b = 0, n = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                var (pr, pg, pb) = Pixels.Split(p[x, y]);
                r += pr; g += pg; b += pb; n++;
            }
        return n == 0 ? 0xFF000000u : Pixels.Rgb((int)(r / n), (int)(g / n), (int)(b / n));
    }
}
