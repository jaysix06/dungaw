using System.Net.Http.Headers;

namespace Dungaw.Transfers;

public static class FileNames
{
    /// The path itself if nothing is there, else "name (1).ext", "name (2).ext"…
    public static string Unique(string path, Func<string, bool>? exists = null)
    {
        exists ??= p => File.Exists(p) || Directory.Exists(p);
        if (!exists(path)) return path;
        var folder = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (int i = 1; ; i++)
        {
            var candidate = Path.Combine(folder, $"{name} ({i}){extension}");
            if (!exists(candidate)) return candidate;
        }
    }

    const int Longest = 180;

    static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = ".jpg", ["image/png"] = ".png", ["image/gif"] = ".gif", ["image/webp"] = ".webp",
        ["image/avif"] = ".avif", ["image/svg+xml"] = ".svg", ["image/bmp"] = ".bmp", ["image/x-icon"] = ".ico",
        ["video/mp4"] = ".mp4", ["video/webm"] = ".webm", ["video/quicktime"] = ".mov", ["video/x-matroska"] = ".mkv",
        ["audio/mpeg"] = ".mp3", ["audio/mp4"] = ".m4a", ["audio/ogg"] = ".ogg", ["audio/wav"] = ".wav", ["audio/flac"] = ".flac",
        ["application/pdf"] = ".pdf", ["application/zip"] = ".zip", ["application/x-7z-compressed"] = ".7z",
        ["application/vnd.rar"] = ".rar", ["application/x-rar-compressed"] = ".rar", ["application/gzip"] = ".gz",
        ["application/x-msdownload"] = ".exe", ["application/x-msi"] = ".msi", ["text/plain"] = ".txt",
        ["text/csv"] = ".csv", ["text/html"] = ".html", ["application/json"] = ".json",
    };

    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// A name to save a download under: what the server says (Content-Disposition),
    /// else the address's last part, else "download"; with an extension from its
    /// type when it has none, and nothing Windows won't take in a file name.
    public static string Suggest(Uri url, ContentDispositionHeaderValue? disposition, string? mediaType)
    {
        string? name = Unquote(disposition?.FileNameStar) ?? Unquote(disposition?.FileName);
        if (string.IsNullOrWhiteSpace(name) && url.Segments.Length > 0)
        {
            var last = url.Segments[^1].TrimEnd('/');
            try { name = Uri.UnescapeDataString(last); } catch (UriFormatException) { name = last; }
        }
        name = Clean(name ?? "");
        if (name.Length == 0) name = "download";
        if (Path.GetExtension(name).Length == 0 && mediaType is not null && Extensions.TryGetValue(mediaType, out var ext))
            name += ext;
        return name;
    }

    static string? Unquote(string? s) => s is null ? null : s.Trim().Trim('"').Trim();

    /// Only what a Windows file name may hold.
    public static string Clean(string name)
    {
        // A path in the header: only its last part.
        name = name.Replace('\\', '/');
        if (name.LastIndexOf('/') is var slash and >= 0) name = name[(slash + 1)..];
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => c < 32 || invalid.Contains(c) || c is '<' or '>' or ':' or '"' or '|' or '?' or '*' ? '_' : c).ToArray();
        name = new string(chars).Trim().TrimEnd('.', ' ');
        if (Reserved.Contains(Path.GetFileNameWithoutExtension(name))) name = "_" + name;
        if (name.Length > Longest)
        {
            var extension = Path.GetExtension(name);
            if (extension.Length > 16) extension = "";
            name = name[..(Longest - extension.Length)].TrimEnd('.', ' ') + extension;
        }
        return name;
    }
}
