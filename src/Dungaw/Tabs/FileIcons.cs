using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace Dungaw.Tabs;

/// Windows' own pictures for files: a file's icon (an app's own, for an .exe), a
/// picture's thumbnail, and the icon of a kind of file before the file is there.
/// Read on the UI thread, where the images are made.
public static class FileIcons
{
    /// Big enough for a 36-point tile at twice the screen's scale.
    const uint PictureSize = 96, IconSize = 48;

    static readonly Dictionary<string, Task<ImageSource?>> ByType = new(StringComparer.OrdinalIgnoreCase);

    /// The file's own icon, or for a picture the picture itself; null if Windows has none.
    public static async Task<ImageSource?> OwnAsync(string path, bool picture)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var thumb = picture
                ? await file.GetThumbnailAsync(ThumbnailMode.PicturesView, PictureSize, ThumbnailOptions.ResizeThumbnail)
                : await file.GetThumbnailAsync(ThumbnailMode.SingleItem, IconSize);
            return await ImageOf(thumb);
        }
        catch (Exception) { return null; }
    }

    /// The icon Windows shows for any file with this extension (".exe", ".pdf"),
    /// for a download that isn't on disk yet; null for none, or no extension.
    public static Task<ImageSource?> ForTypeAsync(string extension)
    {
        var type = extension.TrimStart('.').ToLowerInvariant();
        if (type.Length is 0 or > 12 || !type.All(char.IsAsciiLetterOrDigit)) return Task.FromResult<ImageSource?>(null);
        if (!ByType.TryGetValue(type, out var icon)) ByType[type] = icon = ReadTypeAsync(type);
        return icon;
    }

    /// An empty file of that kind, kept in the temp folder, asked for its icon:
    /// Windows answers with the icon of whatever opens files of that kind.
    static async Task<ImageSource?> ReadTypeAsync(string type)
    {
        try
        {
            var folder = Path.Combine(Path.GetTempPath(), AppInfo.Name + "-icons");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "file." + type);
            if (!File.Exists(path)) await File.WriteAllBytesAsync(path, []);
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var thumb = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, IconSize, ThumbnailOptions.UseCurrentScale);
            return await ImageOf(thumb);
        }
        catch (Exception) { return null; }
    }

    static async Task<ImageSource?> ImageOf(StorageItemThumbnail? thumb)
    {
        if (thumb is null || thumb.Size == 0) return null;
        var image = new BitmapImage();
        await image.SetSourceAsync(thumb);
        return image;
    }
}
