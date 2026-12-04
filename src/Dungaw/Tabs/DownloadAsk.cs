namespace Dungaw.Tabs;

/// A file to save, asked about in the download panel: from "Download using Dungaw"
/// (only its address known), or from a page's own download while Settings asks
/// where to save each one (the engine's name and size known too).
public sealed record DownloadAsk(Tab Tab, string Url, string? Referrer, string? UserAgent)
{
    /// Where the engine would save it; null from the menu.
    public string? EnginePath { get; init; }
    /// 0 while unknown.
    public long Size { get; init; }
    public string? MediaType { get; init; }
    public bool FromEngine => EnginePath is not null;
}
