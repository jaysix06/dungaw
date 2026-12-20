// Draws the app icon from its two masters in tools/icon: dungaw.svg for 32 px and up,
// dungaw-small.svg (heavier bars, no glints) for 16-24 px. Writes Dungaw.ico with every
// size Windows asks for, Dungaw.png at 256 px, and the website's copies of it (256, 32 and 16 px).
// dungaw-light.svg, the icon flipped for light mode inside the app, becomes Dungaw-light.png.
//   dotnet run tools/make-icon.cs
#:package Svg.Skia@5.2.5

using System.Runtime.InteropServices;
using SkiaSharp;
using Svg.Skia;

var tools = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Path.Combine(Directory.GetCurrentDirectory(), "tools");
var root = Path.GetFullPath(Path.Combine(tools, ".."));
var assets = Path.Combine(root, "src", "Dungaw", "Assets");

using var big = Load(Path.Combine(tools, "icon", "dungaw.svg"));
using var small = Load(Path.Combine(tools, "icon", "dungaw-small.svg"));

using (var light = Load(Path.Combine(tools, "icon", "dungaw-light.svg")))
using (var bmp = Render(light, 256))
using (var png = bmp.Encode(SKEncodedImageFormat.Png, 100))
    File.WriteAllBytes(Path.Combine(assets, "Dungaw-light.png"), png.ToArray());

int[] sizes = [16, 20, 24, 32, 40, 48, 64, 256];
var images = new List<byte[]>();
foreach (var size in sizes)
{
    using var bmp = Render(size <= 24 ? small : big, size);
    if (size >= 256)
    {
        using var png = bmp.Encode(SKEncodedImageFormat.Png, 100);
        var bytes = png.ToArray();
        File.WriteAllBytes(Path.Combine(assets, "Dungaw.png"), bytes);
        File.WriteAllBytes(Path.Combine(root, "site", "assets", "icon.png"), bytes);
        images.Add(bytes);
    }
    else
    {
        images.Add(ToIcoBitmap(bmp));
        // The website's tab icons, so a browser tab shows the small cut rather than a shrunk 256 px one.
        if (size is 16 or 32)
        {
            using var png = bmp.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(root, "site", "assets", $"icon-{size}.png"), png.ToArray());
        }
    }
}

// ICO: a header, one 16-byte entry per size, then each image.
using (var file = File.Create(Path.Combine(assets, "Dungaw.ico")))
using (var w = new BinaryWriter(file))
{
    w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
    var offset = 6 + 16 * sizes.Length;
    for (var i = 0; i < sizes.Length; i++)
    {
        var dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
        w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
        w.Write((ushort)1); w.Write((ushort)32);
        w.Write((uint)images[i].Length); w.Write((uint)offset);
        offset += images[i].Length;
    }
    foreach (var image in images) w.Write(image);
}
Console.WriteLine($"Wrote Dungaw.ico ({string.Join(", ", sizes)} px), Dungaw.png, Dungaw-light.png and site/assets/icon.png, icon-16.png and icon-32.png");

static SKSvg Load(string path)
{
    var svg = new SKSvg();
    if (svg.Load(path) is null) throw new InvalidOperationException($"Couldn't read {path}");
    return svg;
}

static SKBitmap Render(SKSvg svg, int size)
{
    var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
    using var canvas = new SKCanvas(bmp);
    canvas.Clear(SKColors.Transparent);
    canvas.Scale(size / 256f);   // the masters are drawn on a 256 x 256 canvas
    canvas.DrawPicture(svg.Picture!);
    return bmp;
}

// The small sizes as classic 32-bit bitmaps (what every Windows API reads),
// 256 px as PNG (what keeps the file small).
static byte[] ToIcoBitmap(SKBitmap bmp)
{
    var n = bmp.Width;
    var pixels = new byte[n * n * 4];
    var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
    try { bmp.PeekPixels().ReadPixels(new SKImageInfo(n, n, SKColorType.Bgra8888, SKAlphaType.Unpremul), handle.AddrOfPinnedObject(), n * 4); }
    finally { handle.Free(); }

    var maskRow = (n + 31) / 32 * 4;
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms);
    w.Write(40u); w.Write(n); w.Write(n * 2);
    w.Write((ushort)1); w.Write((ushort)32); w.Write(0u);
    w.Write((uint)(n * n * 4 + maskRow * n));
    w.Write(0); w.Write(0); w.Write(0u); w.Write(0u);
    for (var row = n - 1; row >= 0; row--) w.Write(pixels, row * n * 4, n * 4);   // bottom-up
    w.Write(new byte[maskRow * n]);                                                // AND mask: alpha does the work
    w.Flush();
    return ms.ToArray();
}
