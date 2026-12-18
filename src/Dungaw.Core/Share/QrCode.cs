using System.Text;

namespace Dungaw.Share;

/// A QR code for a page's address, for a phone to scan: the text as UTF-8 bytes,
/// error correction level M (about 15% of it can be lost and still read), in the
/// smallest of the 40 sizes it fits, with whichever of the 8 masks reads best.
/// Built to ISO/IEC 18004, after Project Nayuki's reference implementation.
public sealed class QrCode
{
    /// 1 to 40; the code is 17 + 4 × Version modules square.
    public int Version { get; }
    public int Size { get; }
    /// The mask chosen, 0 to 7.
    public int Mask { get; }

    readonly bool[,] _dark;

    /// Whether the module at column x, row y is dark.
    public bool this[int x, int y] => _dark[y, x];

    // Level M, per version (index 0 unused): check bytes in each block, and how many blocks.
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

    /// Level M's two format bits.
    const int LevelM = 0;

    QrCode(int version, int mask, bool[,] dark)
    {
        Version = version;
        Size = version * 4 + 17;
        Mask = mask;
        _dark = dark;
    }

    /// The code for text, or null when it's too long for even the largest (2331 bytes).
    public static QrCode? Encode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        int version = 1;
        for (; version <= 40; version++)
            if (BitsNeeded(bytes.Length, version) <= DataCodewords(version) * 8) break;
        if (version > 40) return null;

        var data = DataCodewordsFor(bytes, version);
        var all = AddChecksAndInterleave(data, version);
        var builder = new Builder(version);
        builder.DrawFunctionPatterns();
        builder.DrawCodewords(all);

        // Each mask tried; the one with the lowest penalty kept.
        int best = 0, bestScore = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            builder.ApplyMask(mask);
            builder.DrawFormatBits(mask);
            int score = builder.Penalty();
            if (score < bestScore) { best = mask; bestScore = score; }
            builder.ApplyMask(mask); // XOR again: undone
        }
        builder.ApplyMask(best);
        builder.DrawFormatBits(best);
        return new QrCode(version, best, builder.Dark);
    }

    static int CountBits(int version) => version <= 9 ? 8 : 16;

    static int BitsNeeded(int length, int version) =>
        length >= 1 << CountBits(version) ? int.MaxValue : 4 + CountBits(version) + length * 8;

    /// Modules left for data and check bytes, once the fixed patterns are drawn.
    static int RawDataModules(int version)
    {
        int result = (16 * version + 128) * version + 64;
        if (version >= 2)
        {
            int align = version / 7 + 2;
            result -= (25 * align - 10) * align - 55;
            if (version >= 7) result -= 36;
        }
        return result;
    }

    public static int DataCodewords(int version) => RawDataModules(version) / 8 - EccPerBlock[version] * Blocks[version];

    /// Byte mode: 0100, the length, the bytes, a terminator, then padding to fill.
    static byte[] DataCodewordsFor(byte[] bytes, int version)
    {
        var bits = new List<bool>();
        void Append(int value, int count)
        {
            for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }
        Append(0b0100, 4);
        Append(bytes.Length, CountBits(version));
        foreach (var b in bytes) Append(b, 8);
        int capacity = DataCodewords(version) * 8;
        Append(0, Math.Min(4, capacity - bits.Count));
        Append(0, (8 - bits.Count % 8) % 8);
        for (int pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11) Append(pad, 8);

        var result = new byte[bits.Count / 8];
        for (int i = 0; i < bits.Count; i++)
            if (bits[i]) result[i >> 3] |= (byte)(1 << (7 - (i & 7)));
        return result;
    }

    /// Split into blocks, each followed by its check bytes, then interleaved: the
    /// first byte of each block, the second of each, and so on.
    static byte[] AddChecksAndInterleave(byte[] data, int version)
    {
        int blocks = Blocks[version], eccLength = EccPerBlock[version];
        int raw = RawDataModules(version) / 8;
        int shortBlocks = blocks - raw % blocks;
        int shortLength = raw / blocks;

        var divisor = ReedSolomonDivisor(eccLength);
        var all = new byte[blocks][];
        for (int i = 0, k = 0; i < blocks; i++)
        {
            int length = shortLength - eccLength + (i < shortBlocks ? 0 : 1);
            var part = data.AsSpan(k, length).ToArray();
            k += length;
            var block = new byte[shortLength + 1];
            part.CopyTo(block, 0);
            ReedSolomonRemainder(part, divisor).CopyTo(block, block.Length - eccLength);
            all[i] = block;
        }

        var result = new List<byte>(raw);
        for (int i = 0; i < all[0].Length; i++)
            for (int j = 0; j < all.Length; j++)
                // A short block has no byte here: it was left as a gap above.
                if (i != shortLength - eccLength || j >= shortBlocks) result.Add(all[j][i]);
        return [.. result];
    }

    /// The check bytes for data: the remainder of dividing it by the generator
    /// polynomial of that many check bytes, over GF(2⁸) with x⁸+x⁴+x³+x²+1.
    public static byte[] ReedSolomon(byte[] data, int checkBytes) =>
        ReedSolomonRemainder(data, ReedSolomonDivisor(checkBytes));

    static byte[] ReedSolomonDivisor(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;
        int root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < result.Length; j++)
            {
                result[j] = Multiply(result[j], root);
                if (j + 1 < result.Length) result[j] ^= result[j + 1];
            }
            root = Multiply(root, 0x02);
        }
        return result;
    }

    static byte[] ReedSolomonRemainder(byte[] data, byte[] divisor)
    {
        var result = new byte[divisor.Length];
        foreach (var b in data)
        {
            int factor = b ^ result[0];
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (int i = 0; i < result.Length; i++) result[i] ^= Multiply(divisor[i], factor);
        }
        return result;
    }

    static byte Multiply(int x, int y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    /// The fifteen format bits for a mask at level M (BCH-coded, then masked).
    public static int FormatBits(int mask)
    {
        int data = LevelM << 3 | mask;
        int rem = data;
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        return (data << 10 | rem) ^ 0x5412;
    }

    /// The eighteen version bits (versions 7 and up).
    public static int VersionBits(int version)
    {
        int rem = version;
        for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
        return version << 12 | rem;
    }

    /// The centres of the alignment patterns along each axis.
    public static int[] AlignmentPositions(int version)
    {
        if (version == 1) return [];
        int count = version / 7 + 2;
        int step = (version * 8 + count * 3 + 5) / (count * 4 - 4) * 2;
        var result = new int[count];
        result[0] = 6;
        for (int i = count - 1, at = version * 4 + 17 - 7; i >= 1; i--, at -= step) result[i] = at;
        return result;
    }

    sealed class Builder(int version)
    {
        readonly int _size = version * 4 + 17;
        public readonly bool[,] Dark = new bool[version * 4 + 17, version * 4 + 17];
        readonly bool[,] _fixed = new bool[version * 4 + 17, version * 4 + 17];

        void Set(int x, int y, bool dark)
        {
            Dark[y, x] = dark;
            _fixed[y, x] = true;
        }

        public void DrawFunctionPatterns()
        {
            for (int i = 0; i < _size; i++)
            {
                Set(6, i, i % 2 == 0);
                Set(i, 6, i % 2 == 0);
            }
            Finder(3, 3);
            Finder(_size - 4, 3);
            Finder(3, _size - 4);

            var align = AlignmentPositions(version);
            int last = align.Length - 1;
            for (int i = 0; i < align.Length; i++)
                for (int j = 0; j < align.Length; j++)
                    if (!(i == 0 && j == 0 || i == 0 && j == last || i == last && j == 0))
                        Alignment(align[i], align[j]);

            DrawFormatBits(0); // reserved now, drawn for real once the mask is chosen
            if (version >= 7)
            {
                int bits = VersionBits(version);
                for (int i = 0; i < 18; i++)
                {
                    bool dark = ((bits >> i) & 1) != 0;
                    int a = _size - 11 + i % 3, b = i / 3;
                    Set(a, b, dark);
                    Set(b, a, dark);
                }
            }
        }

        /// A finder (the three big squares) with the light ring round it.
        void Finder(int x, int y)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    int xx = x + dx, yy = y + dy;
                    if (xx >= 0 && xx < _size && yy >= 0 && yy < _size) Set(xx, yy, dist != 2 && dist != 4);
                }
        }

        void Alignment(int x, int y)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    Set(x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        public void DrawFormatBits(int mask)
        {
            int bits = FormatBits(mask);
            bool Bit(int i) => ((bits >> i) & 1) != 0;
            // Beside the top left finder.
            for (int i = 0; i <= 5; i++) Set(8, i, Bit(i));
            Set(8, 7, Bit(6));
            Set(8, 8, Bit(7));
            Set(7, 8, Bit(8));
            for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(i));
            // Again, split between the other two.
            for (int i = 0; i < 8; i++) Set(_size - 1 - i, 8, Bit(i));
            for (int i = 8; i < 15; i++) Set(8, _size - 15 + i, Bit(i));
            Set(8, _size - 8, true); // always dark
        }

        /// The bytes, two columns at a time from the right, up then down, round the fixed patterns.
        public void DrawCodewords(byte[] data)
        {
            int i = 0;
            for (int right = _size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < _size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? _size - 1 - vert : vert;
                        if (_fixed[y, x] || i >= data.Length * 8) continue;
                        Dark[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
            }
        }

        /// Flips the data modules where the mask's pattern says; doing it twice undoes it.
        public void ApplyMask(int mask)
        {
            for (int y = 0; y < _size; y++)
                for (int x = 0; x < _size; x++)
                {
                    if (_fixed[y, x]) continue;
                    bool flip = mask switch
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
                    if (flip) Dark[y, x] = !Dark[y, x];
                }
        }

        /// How hard the code is to read, by the standard's four rules: long runs of
        /// one colour, 2×2 blocks, finder-like patterns, and too much of one colour.
        public int Penalty()
        {
            int score = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int a = 0; a < _size; a++)
                {
                    int run = 1;
                    for (int b = 1; b < _size; b++)
                    {
                        if (At(pass, a, b) == At(pass, a, b - 1)) run++;
                        else { if (run >= 5) score += run - 2; run = 1; }
                    }
                    if (run >= 5) score += run - 2;

                    for (int b = 0; b + 11 <= _size; b++)
                        if (FinderLike(pass, a, b)) score += 40;
                }

            for (int y = 0; y + 1 < _size; y++)
                for (int x = 0; x + 1 < _size; x++)
                {
                    bool c = Dark[y, x];
                    if (c == Dark[y, x + 1] && c == Dark[y + 1, x] && c == Dark[y + 1, x + 1]) score += 3;
                }

            int dark = 0;
            foreach (var m in Dark) if (m) dark++;
            int total = _size * _size;
            int k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
            score += Math.Max(0, k) * 10;
            return score;
        }

        bool At(int pass, int a, int b) => pass == 0 ? Dark[a, b] : Dark[b, a];

        static readonly bool[] FinderOne = [true, false, true, true, true, false, true, false, false, false, false];
        static readonly bool[] FinderTwo = [false, false, false, false, true, false, true, true, true, false, true];

        bool FinderLike(int pass, int a, int b)
        {
            bool one = true, two = true;
            for (int i = 0; i < 11 && (one || two); i++)
            {
                bool m = At(pass, a, b + i);
                one &= m == FinderOne[i];
                two &= m == FinderTwo[i];
            }
            return one || two;
        }
    }
}
