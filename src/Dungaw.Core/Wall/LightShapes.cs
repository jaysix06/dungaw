namespace Dungaw.Wall;

/// The light in the welcome, as pictures: white, with how bright it is in the
/// alpha (straight, row by row, as Png.Encode takes them). Both are soft all
/// over, so small pictures stretched large lose nothing. The alpha is dithered:
/// drawn faint over a dark ground, a smooth fade would otherwise show its steps.
public static class LightShapes
{
    /// A shaft's width, and the frame's bar between the two, as shares of the
    /// whole beam's width; each shaft's soft sides reach a little past it.
    const double Shaft = 0.415, Bar = 0.087, Overhang = 0.0415;
    /// Where the frame's crossbar falls, along the beam.
    const double Cross = 0.3, CrossSoft = 0.045;

    /// Light through a window of four panes, falling down the picture: two shafts,
    /// parted by the frame's upright and cut by its crossbar, fading along their length.
    public static byte[] Beam(int width, int height)
    {
        var across = new double[width];
        for (int x = 0; x < width; x++) across[x] = AcrossAt((x + 0.5) / width);
        return Draw(width, height, (x, y) => across[x] * AlongAt((y + 0.5) / height));
    }

    /// A soft round glow, brightest in the middle and gone at the picture's edge.
    public static byte[] Glow(int size) => Draw(size, size, (x, y) =>
    {
        double dx = (x + 0.5) / size * 2 - 1, dy = (y + 0.5) / size * 2 - 1;
        double left = Math.Clamp(1 - Math.Sqrt(dx * dx + dy * dy), 0, 1);
        return left * left * (3 - 2 * left);
    });

    /// How bright the beam is at a point across it (0..1 from side to side).
    public static double AcrossAt(double x)
    {
        double middle = Math.Abs(x - 0.5);
        double from = Bar / 2 - Overhang, to = Bar / 2 + Shaft + Overhang;
        double soft = (to - from) * 0.22;
        return Smooth((middle - from) / soft) * Smooth((to - middle) / soft);
    }

    /// And along it (0 at the window, 1 at its far end).
    public static double AlongAt(double y)
    {
        // Bright at the window, under half by the middle, gone at the end.
        double fade = y < 0.5 ? 1 - y * 1.14 : 0.43 * (1 - y) * 2;
        double cross = Smooth(Math.Abs(y - Cross) / CrossSoft - 0.35);
        return Math.Clamp(fade, 0, 1) * cross;
    }

    static double Smooth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    static byte[] Draw(int width, int height, Func<int, int, double> bright)
    {
        var pixels = new byte[width * height * 4];
        var random = new Random(1729);
        for (int y = 0, i = 0; y < height; y++)
            for (int x = 0; x < width; x++, i += 4)
            {
                double b = bright(x, y) * 255;
                // None where there's no light: the picture's edge must not show.
                if (b > 0.5) b += (random.NextDouble() - 0.5) * 14 * Math.Min(1, b / 14);
                pixels[i] = pixels[i + 1] = pixels[i + 2] = 255;
                pixels[i + 3] = (byte)Math.Round(Math.Clamp(b, 0, 255));
            }
        return pixels;
    }
}
