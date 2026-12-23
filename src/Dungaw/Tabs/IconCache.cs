using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace Dungaw.Tabs;

/// Site icons kept on disk, so tabs restored at launch show theirs without
/// loading anything. One small PNG per host.
public static class IconCache
{
    static readonly string Folder = Directory.CreateDirectory(AppInfo.PathFor("Icons")).FullName;

    static string PathFor(string host) =>
        Path.Combine(Folder, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(host)))[..16] + ".png");

    public static ImageSource? Load(string host)
    {
        if (host.Length == 0) return null;
        var path = PathFor(host);
        if (!File.Exists(path)) return null;
        return new BitmapImage(new Uri(path)) { DecodePixelWidth = 32 };
    }

    /// Shows stream as the tab's icon and keeps a copy for next time
    /// (not for private tabs, which leave nothing behind).
    public static async Task<ImageSource?> FromStreamAsync(IRandomAccessStream stream, string host, bool keep)
    {
        if (stream.Size == 0) return null;
        if (keep && host.Length > 0)
        {
            try
            {
                var bytes = new byte[stream.Size];
                using (var reader = new DataReader(stream.GetInputStreamAt(0)))
                {
                    await reader.LoadAsync((uint)stream.Size);
                    reader.ReadBytes(bytes);
                }
                await File.WriteAllBytesAsync(PathFor(host), bytes);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        stream.Seek(0);
        var image = new BitmapImage { DecodePixelWidth = 32 };
        await image.SetSourceAsync(stream);
        return image;
    }
}
