namespace Dungaw.Wall;

/// The set backgrounds, drawn in code: no borrowed artwork, any size.
public static class Sources
{
    public static readonly IReadOnlyList<(string Id, string Name)> BuiltIn =
    [
        ("hills", "Dusk hills"),
        ("sea", "Night sea"),
        ("aurora", "Aurora"),
        ("bloom", "Bloom"),
    ];

    public static Pixels Draw(string id, int width, int height) => id switch
    {
        "sea" => Sea(width, height),
        "aurora" => Aurora(width, height),
        "bloom" => Bloom(width, height),
        _ => Hills(width, height),
    };

    public static Pixels Solid(string hex, int width, int height)
    {
        var p = new Pixels(width, height);
        Array.Fill(p.Data, Pixels.Parse(hex));
        return p;
    }

    /// Top colour to bottom colour.
    public static Pixels Gradient(string topHex, string bottomHex, int width, int height)
    {
        uint top = Pixels.Parse(topHex), bottom = Pixels.Parse(bottomHex);
        var p = new Pixels(width, height);
        for (int y = 0; y < height; y++)
        {
            var c = Pixels.Mix(top, bottom, height == 1 ? 0 : (double)y / (height - 1));
            Array.Fill(p.Data, c, y * width, width);
        }
        return p;
    }

    /// Layered hills under a dusk sky with a low sun.
    static Pixels Hills(int w, int h)
    {
        var p = new Pixels(w, h);
        uint skyTop = Pixels.Parse("#1B1F4B"), skyLow = Pixels.Parse("#F0915A");
        uint[] layers = [Pixels.Parse("#5B3A6E"), Pixels.Parse("#3E2B5A"), Pixels.Parse("#271E43"), Pixels.Parse("#161230")];
        double sunX = 0.68 * w, sunY = 0.58 * h, sunR = 0.09 * Math.Min(w, h);
        for (int y = 0; y < h; y++)
        {
            double v = (double)y / h;
            for (int x = 0; x < w; x++)
            {
                double u = (double)x / w;
                uint c = Pixels.Mix(skyTop, skyLow, Math.Pow(v, 1.4));
                double d = Math.Sqrt((x - sunX) * (x - sunX) + (y - sunY) * (y - sunY));
                if (d < sunR) c = Pixels.Mix(Pixels.Parse("#FFE2A8"), c, Math.Pow(d / sunR, 6));
                else if (d < sunR * 3) c = Pixels.Mix(c, Pixels.Parse("#FFB37A"), 0.25 * (1 - (d - sunR) / (sunR * 2)));
                for (int i = 0; i < layers.Length; i++)
                {
                    double ridge = 0.55 + i * 0.1
                        + 0.06 * Math.Sin(u * (3 + i * 1.7) * Math.PI + i * 1.3)
                        + 0.03 * Math.Sin(u * (9 + i * 2.1) * Math.PI + i);
                    if (v > ridge) c = layers[i];
                }
                p[x, y] = c;
            }
        }
        return p;
    }

    /// A moonlit sea: banded water under a deep sky.
    static Pixels Sea(int w, int h)
    {
        var p = new Pixels(w, h);
        uint skyTop = Pixels.Parse("#050B1E"), skyLow = Pixels.Parse("#24406E"),
             waterTop = Pixels.Parse("#1D3B66"), waterLow = Pixels.Parse("#040A18"),
             moon = Pixels.Parse("#F3F1E4");
        double horizon = 0.56, moonX = 0.3 * w, moonY = 0.24 * h, moonR = 0.06 * Math.Min(w, h);
        for (int y = 0; y < h; y++)
        {
            double v = (double)y / h;
            for (int x = 0; x < w; x++)
            {
                double u = (double)x / w;
                uint c;
                if (v < horizon)
                {
                    c = Pixels.Mix(skyTop, skyLow, v / horizon);
                    double d = Math.Sqrt((x - moonX) * (x - moonX) + (y - moonY) * (y - moonY));
                    if (d < moonR) c = moon;
                    else if (d < moonR * 4) c = Pixels.Mix(c, moon, 0.18 * (1 - (d - moonR) / (moonR * 3)));
                }
                else
                {
                    double t = (v - horizon) / (1 - horizon);
                    c = Pixels.Mix(waterTop, waterLow, t);
                    // Moonlight on the water: a path of glints under the moon.
                    double wave = Math.Sin(u * 60 + Math.Sin(v * 40) * 2) * Math.Sin(v * 120 * (1 + t));
                    double path = Math.Exp(-Math.Pow((x - moonX) / (w * (0.04 + 0.12 * t)), 2));
                    if (wave > 0.55) c = Pixels.Mix(c, moon, 0.6 * path + 0.08);
                }
                p[x, y] = c;
            }
        }
        return p;
    }

    /// Curtains of green and violet light over a dark ridge.
    static Pixels Aurora(int w, int h)
    {
        var p = new Pixels(w, h);
        uint night = Pixels.Parse("#030712"), green = Pixels.Parse("#3BF0A0"), violet = Pixels.Parse("#8B5CF6"),
             ridge = Pixels.Parse("#020409");
        for (int y = 0; y < h; y++)
        {
            double v = (double)y / h;
            for (int x = 0; x < w; x++)
            {
                double u = (double)x / w;
                double band = 0.35 + 0.12 * Math.Sin(u * 5.5 + 0.8) + 0.05 * Math.Sin(u * 17);
                double glow = Math.Exp(-Math.Pow((v - band) / 0.09, 2)) * (0.6 + 0.4 * Math.Sin(u * 40 + v * 8));
                double high = Math.Exp(-Math.Pow((v - band + 0.16) / 0.12, 2)) * 0.5;
                uint c = Pixels.Mix(night, green, Math.Clamp(glow, 0, 1));
                c = Pixels.Mix(c, violet, Math.Clamp(high, 0, 1) * 0.8);
                if (v > 0.82 + 0.04 * Math.Sin(u * 7) + 0.02 * Math.Sin(u * 23)) c = ridge;
                p[x, y] = c;
            }
        }
        return p;
    }

    /// Soft overlapping circles of colour.
    static Pixels Bloom(int w, int h)
    {
        var p = new Pixels(w, h);
        (double X, double Y, double R, uint C)[] blobs =
        [
            (0.25, 0.3, 0.45, Pixels.Parse("#FF7A59")),
            (0.75, 0.35, 0.4, Pixels.Parse("#7C5CFF")),
            (0.5, 0.8, 0.5, Pixels.Parse("#2EC4B6")),
        ];
        uint bg = Pixels.Parse("#0E1116");
        double m = Math.Max(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                uint c = bg;
                foreach (var (bx, by, br, bc) in blobs)
                {
                    double dx = (x - bx * w) / m, dy = (y - by * h) / m;
                    double t = Math.Exp(-(dx * dx + dy * dy) / (br * br * 0.18));
                    c = Pixels.Mix(c, bc, t * 0.85);
                }
                p[x, y] = c;
            }
        return p;
    }
}
