using Dungaw.Wall;

namespace Dungaw.Tests;

public class GlassTests
{
    [Fact]
    public void Each_ground_has_its_kind()
    {
        Assert.Equal(GlassKind.Blur, Glass.KindFor("frosted"));
        Assert.Equal(GlassKind.Tint, Glass.KindFor("clear"));
        Assert.Equal(GlassKind.Opaque, Glass.KindFor("mica"));
        Assert.Equal(GlassKind.Opaque, Glass.KindFor("solid"));
    }

    [Theory]
    [InlineData("solid", false)]
    [InlineData("mica", true)]
    [InlineData("frosted", true)]
    [InlineData("clear", true)]
    public void Panels_and_flyouts_are_solid_on_solid_and_mica_on_the_rest(string ground, bool mica) =>
        Assert.Equal(mica, Glass.PanelsAreMica(ground));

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
