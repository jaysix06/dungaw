using Dungaw.Wall;

namespace Dungaw.Tests;

public class GlassTests
{
    [Fact]
    public void Saturate_one_with_no_lift_changes_nothing()
    {
        var m = Glass.Matrix(1, 1, 0);
        var (r, g, b) = Glass.Apply(m, 0.2, 0.5, 0.9);
        Assert.Equal(0.2, r, 3);
        Assert.Equal(0.5, g, 3);
        Assert.Equal(0.9, b, 3);
    }

    [Fact]
    public void Saturate_keeps_greys_grey()
    {
        var m = Glass.Matrix(1.5, 1, 0);
        var (r, g, b) = Glass.Apply(m, 0.4, 0.4, 0.4);
        Assert.Equal(0.4, r, 3);
        Assert.Equal(0.4, g, 3);
        Assert.Equal(0.4, b, 3);
    }

    [Fact]
    public void Saturate_pushes_a_colour_further_from_grey()
    {
        var m = Glass.Matrix(1.5, 1, 0);
        var (r, _, b) = Glass.Apply(m, 0.3, 0.5, 0.8);
        Assert.True(b > 0.8);
        Assert.True(r < 0.3);
    }

    [Fact]
    public void Light_lift_keeps_black_off_black_and_white_white()
    {
        var (scale, offset) = Glass.Lift(dark: false);
        var m = Glass.Matrix(Glass.Saturation(false), scale, offset);
        Assert.Equal(0.5, Glass.Apply(m, 0, 0, 0).R, 3);
        Assert.Equal(1, Glass.Apply(m, 1, 1, 1).G, 3);
    }

    [Fact]
    public void Matrix_leaves_alpha_alone()
    {
        var m = Glass.Matrix(1.5, 0.65, 0.35);
        Assert.Equal(1f, m[15]);
        Assert.Equal(0f, m[19]);
        Assert.Equal(0f, m[3]);
    }

    [Fact]
    public void Each_ground_has_its_kind()
    {
        Assert.Equal(GlassKind.Blur, Glass.KindFor("frosted"));
        Assert.Equal(GlassKind.Tint, Glass.KindFor("clear"));
        Assert.Equal(GlassKind.Opaque, Glass.KindFor("mica"));
        Assert.Equal(GlassKind.Opaque, Glass.KindFor("solid"));
    }

    [Fact]
    public void Frosted_light_is_the_card_at_42_percent_and_the_slider_moves_it_a_little()
    {
        Assert.Equal(0.42, Glass.SheetAlpha(GlassKind.Blur, false, 0.5), 3);
        Assert.Equal(0.52, Glass.SheetAlpha(GlassKind.Blur, false, 0), 3);
        Assert.Equal(0.32, Glass.SheetAlpha(GlassKind.Blur, false, 1), 3);
        Assert.Equal(0.32, Glass.SheetAlpha(GlassKind.Blur, false, 7), 3);
        Assert.Equal(1, Glass.SheetAlpha(GlassKind.Opaque, true, 0.5));
        Assert.True(Glass.SheetAlpha(GlassKind.Tint, false, 0.5) < Glass.SheetAlpha(GlassKind.Blur, false, 0.5));
        Assert.True(Glass.BlurFor(GlassKind.Tint) < Glass.BlurFor(GlassKind.Blur));
        Assert.Equal(14, Glass.BlurFor(GlassKind.Blur));
    }

    [Fact]
    public void With_alpha_keeps_the_colour()
    {
        Assert.Equal(0x6BFFFFFFu, Glass.WithAlpha(0xFFFFFFFFu, 0.42));
        Assert.Equal(0x001E1E22u, Glass.WithAlpha(0xFF1E1E22u, -1));
    }

    [Fact]
    public void The_field_up_top_glows_more_with_the_keyboard_in_it()
    {
        foreach (var dark in new[] { false, true })
        {
            var rest = Glass.BarGlow(dark, focused: false);
            var typing = Glass.BarGlow(dark, focused: true);
            Assert.True(typing.Colour >> 24 > rest.Colour >> 24);
            Assert.True(typing.Soft >= rest.Soft);
        }
    }

    [Fact]
    public void The_field_up_top_is_lighter_than_a_field_in_the_side()
    {
        foreach (var kind in new[] { GlassKind.Opaque, GlassKind.Blur })
            Assert.True(Glass.BarField(kind, false, false) >> 24 > Glass.Field(kind, false).AtRest >> 24);
    }
}

public class PngTests
{
    [Fact]
    public void A_png_of_the_speckle_has_its_header_and_its_pixels()
    {
        var pixels = Png.Speckle(4);
        var png = Png.Encode(4, 4, pixels);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png[..8]);
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal(4, png[19]); // width
        Assert.Equal(4, png[23]); // height
        Assert.Equal(6, png[25]); // RGBA
        // The end chunk's checksum is always the same.
        Assert.Equal(new byte[] { 0xAE, 0x42, 0x60, 0x82 }, png[^4..]);
        // The pixels come back out.
        int at = 33;
        int length = png[at] << 24 | png[at + 1] << 16 | png[at + 2] << 8 | png[at + 3];
        Assert.Equal("IDAT", System.Text.Encoding.ASCII.GetString(png, at + 4, 4));
        using var z = new System.IO.Compression.ZLibStream(new MemoryStream(png, at + 8, length), System.IO.Compression.CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        var rows = raw.ToArray();
        Assert.Equal(4 * (4 * 4 + 1), rows.Length);
        Assert.Equal(pixels[..16], rows[1..17]);
    }

    [Fact]
    public void The_speckle_is_always_the_same_and_grey()
    {
        var a = Png.Speckle(8);
        Assert.Equal(a, Png.Speckle(8));
        for (int i = 0; i < a.Length; i += 4) Assert.True(a[i] == a[i + 1] && a[i] == a[i + 2] && (a[i] is 0 or 255));
    }
}
