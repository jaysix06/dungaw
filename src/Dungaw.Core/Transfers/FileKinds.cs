namespace Dungaw.Transfers;

/// What a file is, by its extension, for the folder it's saved in.
public enum FileKind { General, Compressed, Documents, Music, Pictures, Programs, Video }

public static class FileKinds
{
    static readonly Dictionary<string, FileKind> ByExtension = Build();

    static Dictionary<string, FileKind> Build()
    {
        var map = new Dictionary<string, FileKind>(StringComparer.OrdinalIgnoreCase);
        void Add(FileKind kind, params string[] extensions) { foreach (var e in extensions) map["." + e] = kind; }
        Add(FileKind.Compressed, "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "zst", "cab", "iso", "img");
        Add(FileKind.Documents, "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "ods", "odp", "rtf", "txt",
            "csv", "md", "epub", "mobi");
        Add(FileKind.Music, "mp3", "m4a", "aac", "flac", "wav", "ogg", "oga", "opus", "wma", "aiff");
        Add(FileKind.Pictures, "jpg", "jpeg", "png", "gif", "webp", "avif", "bmp", "svg", "heic", "heif", "tif", "tiff", "ico");
        Add(FileKind.Programs, "exe", "msi", "msix", "msixbundle", "appx", "appxbundle", "bat", "cmd", "ps1", "apk", "dmg", "deb", "rpm");
        Add(FileKind.Video, "mp4", "m4v", "mkv", "webm", "mov", "avi", "wmv", "flv", "mpg", "mpeg", "3gp", "ts");
        return map;
    }

    public static FileKind Of(string fileName) =>
        ByExtension.TryGetValue(Path.GetExtension(fileName), out var kind) ? kind : FileKind.General;

    /// As in "Always save compressed files here".
    public static string Plural(FileKind kind) => kind switch
    {
        FileKind.Compressed => "compressed files",
        FileKind.Documents => "documents",
        FileKind.Music => "music",
        FileKind.Pictures => "pictures",
        FileKind.Programs => "programs",
        FileKind.Video => "videos",
        _ => "other files",
    };

    /// "ZIP file", or "File" with no extension.
    public static string Describe(string fileName) =>
        Path.GetExtension(fileName) is { Length: > 1 } e ? e[1..].ToUpperInvariant() + " file" : "File";
}
