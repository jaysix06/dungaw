using System.Reflection;

// In Dungaw.Tabs, beside Pages: a Dungaw.Pages namespace would hide that class's name.
namespace Dungaw.Tabs;

/// The scripts Dungaw runs in pages (picker, reader, floating video), built into
/// the app from Pages/Scripts and read once.
public static class PageScripts
{
    static readonly Dictionary<string, string> Cache = [];

    public static string Get(string fileName)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(fileName, out var text)) return text;
            var assembly = typeof(PageScripts).Assembly;
            var name = assembly.GetManifestResourceNames()
                .Single(n => n.EndsWith("." + fileName, StringComparison.Ordinal));
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            return Cache[fileName] = reader.ReadToEnd();
        }
    }
}
