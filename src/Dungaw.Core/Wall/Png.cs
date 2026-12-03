using System.IO.Compression;

namespace Dungaw.Wall;

/// The grain's speckle, and a PNG of it: the window lays the tile itself; the
/// glass loads it as a picture, which wants a file's bytes.
public static class Png
{
    /// Light specks and dark, each faint, so it reads on light glass and dark:
    /// straight (not premultiplied) red, green, blue, alpha, row by row. Always the same tile.
    public static byte[] Speckle(int size)
    {
        var pixels = new byte[size * size * 4];
        var random = new Random(1729);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte alpha = (byte)random.Next(0, 256);
            byte shade = random.Next(2) == 0 ? (byte)0 : (byte)255;
            pixels[i] = pixels[i + 1] = pixels[i + 2] = shade;
            pixels[i + 3] = alpha;
        }
        return pixels;
    }

    /// An 8-bit RGBA PNG of the pixels (straight alpha, row by row).
    public static byte[] Encode(int width, int height, byte[] rgba)
    {
        if (rgba.Length != width * height * 4) throw new ArgumentException("Pixel count doesn't match the size.");
        using var file = new MemoryStream();
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        var header = new byte[13];
        BigEndian(header, 0, (uint)width);
        BigEndian(header, 4, (uint)height);
        header[8] = 8; // bits per channel
        header[9] = 6; // red, green, blue and alpha
        Chunk(file, "IHDR", header);

        // Each row starts with its filter: none.
        var raw = new byte[height * (width * 4 + 1)];
        for (int y = 0; y < height; y++)
            Array.Copy(rgba, y * width * 4, raw, y * (width * 4 + 1) + 1, width * 4);
        using (var packed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(raw);
            Chunk(file, "IDAT", packed.ToArray());
        }
        Chunk(file, "IEND", []);
        return file.ToArray();
    }

    static void Chunk(Stream file, string type, byte[] data)
    {
        var length = new byte[4];
        BigEndian(length, 0, (uint)data.Length);
        file.Write(length);
        var named = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) named[i] = (byte)type[i];
        data.CopyTo(named, 4);
        file.Write(named);
        var crc = new byte[4];
        BigEndian(crc, 0, Crc(named));
        file.Write(crc);
    }

    static void BigEndian(byte[] to, int at, uint value)
    {
        to[at] = (byte)(value >> 24); to[at + 1] = (byte)(value >> 16);
        to[at + 2] = (byte)(value >> 8); to[at + 3] = (byte)value;
    }

    static readonly uint[] CrcTable = MakeCrcTable();

    static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    public static uint Crc(byte[] bytes)
    {
        uint c = 0xFFFFFFFFu;
        foreach (var b in bytes) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
