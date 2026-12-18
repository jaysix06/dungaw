using System.Text;
using Dungaw.Share;

namespace Dungaw.Tests;

public class QrCodeTests
{
    [Fact]
    public void CheckBytesMatchThePublishedExample()
    {
        // "HELLO WORLD" at 1-M, from Thonky's QR code tutorial: its 16 data codewords and 10 check bytes.
        byte[] data = [32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17];
        Assert.Equal([196, 35, 39, 119, 235, 215, 231, 226, 93, 23], QrCode.ReedSolomon(data, 10));
    }

    [Theory]
    [InlineData("https://example.com", 2)]
    [InlineData("a", 1)]
    public void SmallestVersionThatFits(string text, int version)
    {
        var code = QrCode.Encode(text)!;
        Assert.Equal(version, code.Version);
        Assert.Equal(17 + 4 * version, code.Size);
    }

    [Fact]
    public void LongerAddressesTakeLargerCodes()
    {
        var shorter = QrCode.Encode("https://example.com/" + new string('a', 40))!;
        var longer = QrCode.Encode("https://example.com/" + new string('a', 400))!;
        Assert.True(longer.Version > shorter.Version);
        Assert.True(longer.Version >= 10); // past where the length takes 16 bits
    }

    [Fact]
    public void TooMuchIsNothing()
    {
        Assert.NotNull(QrCode.Encode(new string('a', 2331)));
        Assert.Null(QrCode.Encode(new string('a', 2332)));
    }

    [Fact]
    public void FindersAndTimingInPlace()
    {
        var code = QrCode.Encode("https://dungaw.co")!;
        int n = code.Size;
        foreach (var (cx, cy) in new[] { (3, 3), (n - 4, 3), (3, n - 4) })
            for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                    Assert.Equal(Math.Max(Math.Abs(dx), Math.Abs(dy)) != 2, code[cx + dx, cy + dy]);
        for (int i = 8; i < n - 8; i++)
        {
            Assert.Equal(i % 2 == 0, code[i, 6]);
            Assert.Equal(i % 2 == 0, code[6, i]);
        }
        Assert.True(code[8, n - 8]); // the dark module
    }

    [Fact]
    public void FormatBitsSayLevelMAndTheMask()
    {
        var code = QrCode.Encode("https://dungaw.co/download")!;
        int bits = 0;
        for (int i = 0; i <= 5; i++) bits |= (code[8, i] ? 1 : 0) << i;
        bits |= (code[8, 7] ? 1 : 0) << 6;
        bits |= (code[8, 8] ? 1 : 0) << 7;
        bits |= (code[7, 8] ? 1 : 0) << 8;
        for (int i = 9; i < 15; i++) bits |= (code[14 - i, 8] ? 1 : 0) << i;
        int unmasked = bits ^ 0x5412;
        Assert.Equal(0, unmasked >> 13);            // level M
        Assert.Equal(code.Mask, (unmasked >> 10) & 7);
        Assert.Equal(QrCode.FormatBits(code.Mask), bits);
    }

    [Fact]
    public void KnownFormatAndVersionBits()
    {
        // From the standard's tables: M with mask 0, and version 7's block.
        Assert.Equal(0b101010000010010, QrCode.FormatBits(0));
        Assert.Equal(0x07C94, QrCode.VersionBits(7));
        Assert.Equal(0x28C69, QrCode.VersionBits(40));
    }

    [Theory]
    [InlineData(2, new[] { 6, 18 })]
    [InlineData(7, new[] { 6, 22, 38 })]
    [InlineData(32, new[] { 6, 34, 60, 86, 112, 138 })]
    public void AlignmentPatternsWhereTheStandardPutsThem(int version, int[] expected) =>
        Assert.Equal(expected, QrCode.AlignmentPositions(version));

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=42s")]
    [InlineData("https://ja.wikipedia.org/wiki/日本語")]
    [InlineData("https://example.com/a-much-longer-path/that/needs/several/blocks?with=a&query=string&and=more&to=fill&the=code&out=past&version=ten&so=interleaving&matters=too")]
    public void ReadsBackAsTheText(string text)
    {
        var code = QrCode.Encode(text)!;
        Assert.Equal(text, Decode(code));
    }

    // ------------------------------------------------------------ a small reader, for the tests

    static readonly int[] EccPerBlock =
    [
        -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26,
        26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
    ];
    static readonly int[] Blocks =
    [
        -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16,
        17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49,
    ];

    /// Unmasks, reads the bytes in placement order, undoes the interleaving, checks
    /// each block's syndromes are zero, and reads byte mode.
    static string Decode(QrCode code)
    {
        int n = code.Size, version = code.Version;
        var function = FunctionModules(version);
        var bits = new List<bool>();
        for (int right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < n; vert++)
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    int y = ((right + 1) & 2) == 0 ? n - 1 - vert : vert;
                    if (function[y, x]) continue;
                    bits.Add(code[x, y] ^ MaskAt(code.Mask, x, y));
                }
        }
        var raw = new byte[bits.Count / 8];
        for (int i = 0; i < raw.Length * 8; i++) if (bits[i]) raw[i >> 3] |= (byte)(1 << (7 - (i & 7)));

        int blocks = Blocks[version], ecc = EccPerBlock[version];
        int shortBlocks = blocks - raw.Length % blocks, shortLength = raw.Length / blocks;
        var parts = Enumerable.Range(0, blocks).Select(i => new List<byte>()).ToArray();
        int k = 0;
        for (int i = 0; i < shortLength + 1; i++)
            for (int j = 0; j < blocks; j++)
                if (i != shortLength - ecc || j >= shortBlocks) parts[j].Add(raw[k++]);
        var data = new List<byte>();
        foreach (var part in parts)
        {
            // Every syndrome zero: the block and its check bytes agree.
            for (int s = 0; s < ecc; s++) Assert.Equal(0, Evaluate(part, Power(s)));
            // A short block's gap sits before its check bytes, so the data is the start.
            data.AddRange(part.Take(part.Count - ecc));
        }

        int at = 0;
        int Read(int count)
        {
            int v = 0;
            for (int i = 0; i < count; i++, at++) v = v << 1 | ((data[at >> 3] >> (7 - (at & 7))) & 1);
            return v;
        }
        Assert.Equal(0b0100, Read(4));
        int length = Read(version <= 9 ? 8 : 16);
        var text = new byte[length];
        for (int i = 0; i < length; i++) text[i] = (byte)Read(8);
        return Encoding.UTF8.GetString(text);
    }

    static bool MaskAt(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0,
        6 => (x * y % 2 + x * y % 3) % 2 == 0,
        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    /// Which modules the fixed patterns take, worked out here on their own.
    static bool[,] FunctionModules(int version)
    {
        int n = version * 4 + 17;
        var f = new bool[n, n];
        void Box(int x0, int y0, int w, int h)
        {
            for (int y = Math.Max(0, y0); y < Math.Min(n, y0 + h); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(n, x0 + w); x++) f[y, x] = true;
        }
        Box(0, 0, 9, 9);          // finder, separator, format
        Box(n - 8, 0, 8, 9);
        Box(0, n - 8, 9, 8);
        Box(6, 0, 1, n);          // timing
        Box(0, 6, n, 1);
        var align = QrCode.AlignmentPositions(version);
        foreach (var ay in align)
            foreach (var ax in align)
                if (!(ax == 6 && ay == 6 || ax == 6 && ay == n - 7 || ax == n - 7 && ay == 6)) Box(ax - 2, ay - 2, 5, 5);
        if (version >= 7)
        {
            Box(n - 11, 0, 3, 6);
            Box(0, n - 11, 6, 3);
        }
        return f;
    }

    static int Multiply(int x, int y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return z;
    }

    static int Power(int e)
    {
        int v = 1;
        for (int i = 0; i < e; i++) v = Multiply(v, 2);
        return v;
    }

    /// The block as a polynomial (first byte highest), at x.
    static int Evaluate(List<byte> poly, int x)
    {
        int v = 0;
        foreach (var c in poly) v = Multiply(v, x) ^ c;
        return v;
    }
}
