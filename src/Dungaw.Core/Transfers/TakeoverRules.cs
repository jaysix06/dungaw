using Dungaw.Store;

namespace Dungaw.Transfers;

/// Whether Dungaw fetches a download itself or leaves it to the page engine.
public static class TakeoverRules
{
    /// Before asking the server anything: Faster downloads on, a web address, and
    /// (with "Files over N MB") a size that isn't known to be N MB or less.
    public static bool MayTry(DownloadPrefs prefs, string url, long knownSize)
    {
        if (!prefs.Faster) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return false;
        if (prefs.OnlyOver && knownSize > 0 && knownSize <= prefs.OverBytes) return false;
        return true;
    }

    /// Once the server has said how big it is.
    public static bool MayKeep(DownloadPrefs prefs, long size) =>
        size > 0 && (!prefs.OnlyOver || size > prefs.OverBytes);
}
