namespace Dungaw.Shield;

/// The two kinds of worker that outlive or serve more than one page. (A page's
/// dedicated workers ask as the page itself, and are judged like it.)
public enum WorkerKind { Shared, Service }

/// A page open in a tab, as far as the workers it may be using go.
/// FrameHosts: the hosts of the frames seen in it. Opening: the address it is on
/// its way to, if any. Exempt: the lists make an exception for the whole page.
public readonly record struct WorkerPage(string Url, IReadOnlyCollection<string> FrameHosts,
    string? Opening = null, bool Exempt = false);

/// Whose request a worker's is. The engine offers a shared worker's requests to
/// every tab of the profile, one after another until one answers, so the tab that
/// hears of it says nothing about the site it's for: judged by that tab's page,
/// one site's own requests would be another's third-party traffic.
public static class WorkerRequests
{
    /// JudgeAs: the page address to match the request against, or null to let it
    /// through. CountFor: which of the pages it's counted on when blocked, or -1.
    public readonly record struct Decision(string? JudgeAs, int CountFor)
    {
        public static readonly Decision LetThrough = new(null, -1);
    }

    /// pages: the open pages of the worker's profile, the one whose tab was offered
    /// the request first. isOff: whether the blocker is off for a page's address.
    public static Decision Decide(WorkerKind kind, string url, string? origin, string? referer,
        IReadOnlyList<WorkerPage> pages, Func<string, bool> isOff)
    {
        // A page opened through its site's service worker: never blocked, as any page
        // itself. Its Referer is the site the link was on, not the worker's.
        if (kind == WorkerKind.Service)
            foreach (var page in pages)
                if (page.Opening is { } opening && SamePage(opening, url)) return Decision.LetThrough;

        if (OwnerOf(kind, origin, referer, pages.Count > 0 ? pages[0].Url : null) is not { } owner || isOff(owner))
            return Decision.LetThrough;

        // Off for a page is off for the frames in it, and for their workers.
        var host = Domains.HostOf(owner);
        int countFor = -1;
        for (int i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            if (Domains.HostOf(page.Url) != host && !page.FrameHosts.Contains(host)) continue;
            if (page.Exempt || isOff(page.Url)) return Decision.LetThrough;
            if (countFor < 0) countFor = i;
        }
        return new(owner, countFor);
    }

    /// An address on the worker's site, from what its request says, or null when that
    /// can't be told: a site may send neither header (Referrer-Policy: no-referrer).
    ///
    /// Then a shared worker could be any tab's. A service worker is the offered tab's:
    /// the engine offers its requests only to tabs with a page or frame it serves
    /// (measured with WebView2 159, though its documentation says every tab). That
    /// matters, because all a page asks for through its service worker comes this way:
    /// let through, such a site would have nothing blocked.
    static string? OwnerOf(WorkerKind kind, string? origin, string? referer, string? offeredPage)
    {
        // "null": a page or worker with no origin of its own (a sandbox, a data: address).
        if (!string.IsNullOrEmpty(origin) && origin != "null") return Web(origin);
        if (!string.IsNullOrEmpty(referer)) return Web(referer);
        return kind == WorkerKind.Service && offeredPage is not null ? Web(offeredPage) : null;
    }

    /// Not an extension's worker, whose requests aren't any page's.
    static string? Web(string url) => Domains.IsWeb(url) ? url : null;

    /// The same address, whatever its #fragment, which isn't sent.
    static bool SamePage(string a, string b) => WithoutFragment(a).SequenceEqual(WithoutFragment(b));

    static ReadOnlySpan<char> WithoutFragment(string url)
    {
        int hash = url.IndexOf('#');
        return hash < 0 ? url : url.AsSpan(0, hash);
    }
}
