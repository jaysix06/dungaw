using Dungaw.Wall;

namespace Dungaw.Tests;

public class WallTests
{
    static Pixels Ramp(int w = 64, int h = 32)
    {
        // Left to right: dark to bright, a reddish hue.
        var p = new Pixels(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int v = x * 255 / (w - 1);
                p[x, y] = Pixels.Rgb(v, v / 2, v / 4);
            }
        return p;
    }

    [Fact]
    public void Full_value_keeps_hue_and_maxes_the_brightest_channel()
    {
        Assert.Equal(Pixels.Rgb(255, 153, 51), Effects.FullValue(Pixels.Rgb(85, 51, 17)));
        Assert.Equal(Pixels.Rgb(0, 0, 0), Effects.FullValue(Pixels.Rgb(0, 0, 0)));
    }

    [Fact]
    public void Zeron_dither_has_two_levels_per_dot()
    {
        var src = Ramp();
        var dst = Effects.Dither(src, 4);
        for (int cy = 0; cy < src.Height / 4; cy++)
            for (int cx = 0; cx < src.Width / 4; cx++)
            {
                uint sample = src[cx * 4 + 2, cy * 4 + 2];
                uint got = dst[cx * 4, cy * 4];
                var (r, g, b) = Pixels.Split(sample);
                uint low = Pixels.Rgb((int)Math.Round(r * 0.08), (int)Math.Round(g * 0.08), (int)Math.Round(b * 0.08));
                Assert.True(got == Effects.FullValue(sample) || got == low, $"dot {cx},{cy}");
                // The whole dot is one colour.
                Assert.Equal(got, dst[cx * 4 + 3, cy * 4 + 3]);
            }
    }

    [Fact]
    public void Dither_gets_denser_as_the_picture_gets_brighter()
    {
        var dst = Effects.Dither(Ramp(), 2);
        int Lit(int x0, int x1)
        {
            int n = 0;
            for (int y = 0; y < dst.Height; y++)
                for (int x = x0; x < x1; x++)
                    if (Pixels.Split(dst[x, y]).R > 128) n++;
            return n;
        }
        Assert.True(Lit(48, 64) > Lit(0, 16));
    }

    [Fact]
    public void Two_tone_styles_use_only_ink_and_paper()
    {
        var style = new WallStyle(Effect.Characters, 6, Colored: false, Ink: "#FFFFFF", Paper: "#000000");
        foreach (var effect in new[] { Effect.Characters, Effect.FloydSteinberg, Effect.Atkinson, Effect.Halftone })
        {
            var dst = Effects.Apply(Ramp(), style with { Effect = effect });
            Assert.All(dst.Data, c => Assert.True(c == 0xFFFFFFFF || c == 0xFF000000, $"{effect}: {c:X8}"));
        }
    }

    [Fact]
    public void Pixelated_blocks_are_uniform_and_every_effect_keeps_the_size()
    {
        var dst = Effects.Pixelate(Ramp(), 8);
        Assert.Equal(dst[0, 0], dst[7, 7]);
        foreach (var (effect, _) in Effects.All)
        {
            var p = Effects.Apply(Ramp(50, 30), new WallStyle(effect, 5));
            Assert.Equal((50, 30), (p.Width, p.Height));
        }
    }

    [Fact]
    public void Built_in_sources_are_pictures_and_colours()
    {
        // Each picture is bundled and credited, and those Dungaw had before find one of them.
        var walls = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Dungaw", "Assets", "Walls");
        foreach (var photo in Sources.Photos)
        {
            Assert.True(File.Exists(Path.Combine(walls, photo.Id + ".jpg")), photo.Id);
            Assert.Contains(photo.Id + ".jpg", File.ReadAllText(Path.Combine(walls, "CREDITS.md")));
        }
        Assert.Equal(Sources.Photos.Count, Directory.GetFiles(walls, "*.jpg").Length);
        foreach (var old in new[] { "aurora", "lake", "winter", "glacier", "waves", "beach", "lavender", "city", "hills", "sea", "bloom" })
            Assert.NotEqual(Sources.Photos[0], Sources.PhotoFor(old));
        Assert.Equal(Sources.Photos[0], Sources.PhotoFor("gone"));
        Assert.Equal(Pixels.Parse("#336699"), Sources.Solid("#336699", 2, 2)[1, 1]);
        var g = Sources.Gradient("#000000", "#FFFFFF", 1, 3);
        Assert.Equal(Pixels.Rgb(128, 128, 128), g[0, 1]);
    }

    [Fact]
    public void Cover_crops_rather_than_squashes()
    {
        var wide = new Pixels(4, 1, [Pixels.Rgb(255, 0, 0), Pixels.Rgb(0, 255, 0), Pixels.Rgb(0, 0, 255), Pixels.Rgb(9, 9, 9)]);
        var square = wide.Cover(2, 2);
        // The middle of the wide picture fills the square.
        Assert.Equal(Pixels.Rgb(0, 255, 0), square[0, 0]);
        Assert.Equal(Pixels.Rgb(0, 0, 255), square[1, 1]);
    }

    static Pixels Columns(int w) =>
        new(w, 1, Enumerable.Range(0, w).Select(i => Pixels.Rgb(i * 10, 0, 0)).ToArray());

    [Fact]
    public void Framing_by_default_is_the_centred_cover()
    {
        var wide = Columns(8);
        var (scale, offX, offY) = Framing.Place(8, 1, 2, 2);
        Assert.Equal(2, scale);
        Assert.Equal(7, offX);
        Assert.Equal(0, offY);
        Assert.Equal(wide.Cover(2, 2).Data, wide.Cover(2, 2, 0.5, 0.5, 1).Data);
    }

    [Fact]
    public void Framing_moves_to_a_point_but_never_past_the_edge()
    {
        var wide = Columns(8);
        // All the way left: the frame starts at the picture's left edge.
        var left = wide.Cover(2, 2, 0, 0.5);
        Assert.Equal(Pixels.Rgb(0, 0, 0), left[0, 0]);
        // All the way right: it ends at the right edge.
        var right = wide.Cover(2, 2, 1, 0.5);
        Assert.Equal(Pixels.Rgb(70, 0, 0), right[1, 0]);
        // A focus past the edge comes back inside.
        var (scale, offX, offY) = Framing.Place(8, 1, 2, 2, 0, 0.5);
        var (fx, _) = Framing.Focus(8, 1, 2, 2, scale, offX, offY);
        Assert.Equal(1 / 16.0, fx, 6);
    }

    [Fact]
    public void Zooming_in_twice_shows_half_as_much()
    {
        var (one, _, _) = Framing.Place(100, 50, 40, 40);
        var (two, _, _) = Framing.Place(100, 50, 40, 40, zoom: 2);
        Assert.Equal(40 / one / 2, 40 / two, 6);
        // And no further than the most there is.
        var (most, _, _) = Framing.Place(100, 50, 40, 40, zoom: 99);
        Assert.Equal(one * Framing.MaxZoom, most, 6);
    }

    [Fact]
    public void The_wall_is_Scarlet_Tree_through_Atkinson_unless_chosen_otherwise()
    {
        var wall = new Dungaw.Store.Settings().Wall;
        Assert.Equal("scarlet-tree", wall.Photo?.Id);
        // Light dots on dark in either theme, so it's never a negative.
        var style = new WallStyle(Effect.Atkinson, 4, 1, Ink: "#E8E6DF", Paper: "#121214");
        Assert.Equal(style, wall.StyleFor(dark: true));
        Assert.Equal(style, wall.StyleFor(dark: false));
        Assert.Equal("#F4F1EA", wall.StyleFor(dark: false, Effect.Halftone).Paper);
    }

    [Fact]
    public void Framing_changes_the_cache_key_only_for_your_picture()
    {
        var prefs = new Dungaw.Store.WallPrefs { Source = "picture:C:\a.jpg" };
        var before = prefs.CacheKey(false);
        prefs.PictureX = 0.2;
        Assert.NotEqual(before, prefs.CacheKey(false));
        var photo = new Dungaw.Store.WallPrefs { Source = "color:#112233" };
        var key = photo.CacheKey(false);
        photo.PictureZoom = 2;
        Assert.Equal(key, photo.CacheKey(false));
    }
}
