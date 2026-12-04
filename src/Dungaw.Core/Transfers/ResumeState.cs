namespace Dungaw.Transfers;

/// What a download needs to carry on after Dungaw closes and opens again.
/// Never cookies or sign-ins: those are asked of the profile again.
public sealed class ResumeState
{
    /// The address the page asked for; walked again if the final one stops working.
    public string OriginalUrl { get; set; } = "";
    /// Where the redirects ended.
    public string FinalUrl { get; set; } = "";
    public string? Referrer { get; set; }
    public string? UserAgent { get; set; }
    /// The part file beside the destination; the destination is this without ".dungaw-part".
    public string PartPath { get; set; } = "";
    public long Size { get; set; }
    public string? ETag { get; set; }
    public DateTimeOffset? LastModified { get; set; }
    public List<SegmentState> Segments { get; set; } = [];

    public long Written => Segments.Sum(s => s.Written - s.Start);
}
