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
}
