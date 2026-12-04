using System.Net.Http.Headers;

namespace Dungaw.Transfers;

/// What tells one version of a file from the next, as the server gave it: a
/// strong ETag, or a Last-Modified the server's clock had moved past. Sent back
/// as If-Range, so a file that changed comes whole (200) instead of in pieces
/// that don't fit.
public sealed record Validators(string? ETag, DateTimeOffset? LastModified)
{
    public static readonly Validators None = new(null, null);

    public bool Any => ETag is not null || LastModified is not null;

    public static Validators From(HttpResponseMessage response)
    {
        string? etag = response.Headers.ETag is { IsWeak: false } tag ? tag.Tag : null;
        DateTimeOffset? modified = null;
        // A Last-Modified only a moment before the reply could still change within
        // that second, so it's no proof of the version.
        if (response.Content.Headers.LastModified is { } lastModified
            && response.Headers.Date is { } date
            && date - lastModified >= TimeSpan.FromSeconds(1))
            modified = lastModified;
        return new Validators(etag, modified);
    }

    /// The If-Range to send, or null with nothing to go by.
    public RangeConditionHeaderValue? IfRange() =>
        ETag is not null ? new RangeConditionHeaderValue(new EntityTagHeaderValue(ETag))
        : LastModified is { } date ? new RangeConditionHeaderValue(date)
        : null;

    /// A reply is for another version of the file when it names a different one.
    public bool ChangedIn(HttpResponseMessage response)
    {
        if (ETag is not null && response.Headers.ETag is { } tag && (tag.IsWeak || tag.Tag != ETag)) return true;
        if (LastModified is { } mine && response.Content.Headers.LastModified is { } theirs && theirs != mine) return true;
        return false;
    }
}
