namespace Dungaw.Transfers;

/// One piece of a download: bytes [Start, End). Bytes up to Written are on disk,
/// bytes up to Claimed are on their way there, and the rest are still to fetch.
/// Owner is the connection working on it, or null for nobody.
public sealed class Segment
{
    public long Start { get; internal set; }
    public long Claimed { get; internal set; }
    public long Written { get; internal set; }
    public long End { get; internal set; }
    public int? Owner { get; internal set; }
    /// Its connection has received bytes for it since it got it: it can no longer
    /// be handed whole to another.
    public bool Receiving { get; internal set; }

    // When its connection last claimed bytes (or got it), the longest pause between
    // two claims so far, and how much it has claimed since its first: its pace.
    internal TimeSpan HeardAt;
    internal TimeSpan LongestGap;
    internal TimeSpan? FirstAt;
    internal long Got;

    public bool IsDone => Written >= End;
    /// Bytes nobody has claimed yet.
    public long Left => End - Claimed;

    public override string ToString() => $"[{Start}, {End}) written {Written}, claimed {Claimed}, owner {Owner?.ToString() ?? "-"}";
}

/// A piece as kept in the resume state.
public sealed record SegmentState(long Start, long Written, long End);

/// What a claim got: where to write and how many bytes (fewer than asked, or none,
/// once a split has moved the piece's end), or Lost when the piece was handed to
/// another connection.
public readonly record struct ClaimResult(long At, int Count, bool Lost);

/// Decides which bytes each connection fetches. Pure: no I/O, no lock (the engine
/// holds one around every call), and the time is passed in.
///
/// A download is first shared out in equal pieces, one a connection, so no first
/// request asks for more than it keeps. A connection that comes free gets a piece
/// it owns, else one nobody owns (the one after what it just finished first), else
/// the upper half of the piece with the most left, unless its connection will be
/// done with it before a new request could help. With nothing worth splitting, it
/// takes over what a stalled connection hasn't received.
///
/// Before writing, a connection claims what it received (Claim), and once written
/// commits it (Commit); a split never cuts into claimed bytes, so no byte is
/// written twice. A connection must commit everything it claimed before it asks
/// for work again, abandons its piece, or leaves.
public sealed class SegmentPlanner
{
    /// Neither half of a split may be smaller than this.
    public const long SmallestPiece = 64 * 1024;
    public const long Alignment = 4096;
    /// Silent this many times its longest pause so far, a connection is stalled: a
    /// slow but steady one never is.
    const int StallGaps = 4;
    /// A piece shows its connection's speed once it has received this much over this long.
    const long Shown = 64 * 1024;
    static readonly TimeSpan ShownIn = TimeSpan.FromMilliseconds(250);

    readonly List<Segment> _segments = [];
    TimeSpan? _lastClaim, _reconnectedAt;
    /// What one connection of this download keeps, bytes a second: what a piece that
    /// hasn't shown its own speed yet is judged by.
    double? _pace;

    public long Size { get; }
    public IReadOnlyList<Segment> Segments => _segments;

    /// The shortest silence that makes a connection stalled; never by default.
    public TimeSpan StallAfter { get; set; } = TimeSpan.MaxValue;
    /// About two of the server's first-byte times: a request on its way that long
    /// isn't stalled, and a piece its connection finishes within two of these isn't
    /// worth splitting.
    public TimeSpan Grace { get; set; } = TimeSpan.Zero;

    public SegmentPlanner(long size, int? firstOwner = null, TimeSpan now = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        Size = size;
        if (size == 0) return;
        var first = new Segment { Start = 0, End = size };
        _segments.Add(first);
        if (firstOwner is { } owner) Give(first, owner, now);
    }

    SegmentPlanner(long size, IEnumerable<Segment> segments)
    {
        Size = size;
        _segments.AddRange(segments);
    }

    /// Pieces saved earlier; they must cover [0, size) exactly, in order, with no
    /// gap or overlap.
    public static SegmentPlanner Resume(IReadOnlyList<SegmentState> saved, long size)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        long at = 0;
        foreach (var s in saved)
        {
            if (s.Start != at || s.End <= s.Start || s.Written < s.Start || s.Written > s.End)
                throw new ArgumentException($"The saved pieces don't cover the file: {s} at {at}.", nameof(saved));
            at = s.End;
        }
        if (at != size) throw new ArgumentException($"The saved pieces end at {at}, not {size}.", nameof(saved));
        return new SegmentPlanner(size, saved.Select(s => new Segment { Start = s.Start, Claimed = s.Written, Written = s.Written, End = s.End }));
    }

    public bool IsDone => _segments.All(s => s.IsDone);
    public long Written => _segments.Sum(s => s.Written - s.Start);
    /// Connections with a piece to work on.
    public int ActiveWorkers => _segments.Where(s => s.Owner is not null && !s.IsDone).Select(s => s.Owner).Distinct().Count();
    /// Connections that have received bytes for their piece (not just connecting).
    public int ReceivingWorkers => _segments.Count(s => s.Owner is not null && s.Receiving && !s.IsDone);

    static long AlignDown(long value) => value / Alignment * Alignment;

    void Give(Segment s, int worker, TimeSpan now)
    {
        if (s.Owner != worker) s.Claimed = s.Written;
        s.Owner = worker;
        s.Receiving = false;
        s.HeardAt = now;
        s.LongestGap = TimeSpan.Zero;
        s.FirstAt = null;
        s.Got = 0;
    }

    /// Shares what nobody has claimed among this many connections before they ask:
    /// each open piece is cut in parts in proportion to what is left of it, so the
    /// parts come out about equal (and no smaller than SmallestPiece). Halving as
    /// each connection joined had the second ask for half the file, the third a
    /// quarter…, far more than each kept, and a CDN fetches what is asked. A piece
    /// keeps its owner (the probe) for its first part. Does nothing once more than
    /// one connection is at work.
    public void Spread(int connections)
    {
        if (ActiveWorkers > 1) return;
        var parts = _segments.Select(s => s.Left > 0 ? 1 : 0).ToArray();
        int given = parts.Sum();
        while (given > 0 && given < connections)
        {
            int best = -1;
            long bestPart = 0;
            for (int i = 0; i < _segments.Count; i++)
            {
                if (parts[i] == 0) continue;
                long part = _segments[i].Left / (parts[i] + 1);
                if (part > bestPart) { best = i; bestPart = part; }
            }
            if (best < 0 || bestPart < SmallestPiece) break;
            parts[best]++;
            given++;
        }
        for (int i = _segments.Count - 1; i >= 0; i--)
        {
            if (parts[i] <= 1) continue;
            var s = _segments[i];
            long from = s.Claimed, left = s.Left, previous = from;
            var cuts = new List<long>();
            for (int j = 1; j < parts[i]; j++)
            {
                long raw = from + left / parts[i] * j;
                long aligned = AlignDown(raw);
                long cut = aligned > previous ? aligned : raw;
                cuts.Add(cut);
                previous = cut;
            }
            long end = s.End;
            s.End = cuts[0];
            for (int j = 0; j < cuts.Count; j++)
            {
                long partEnd = j + 1 < cuts.Count ? cuts[j + 1] : end;
                _segments.Insert(i + 1 + j, new Segment { Start = cuts[j], Claimed = cuts[j], Written = cuts[j], End = partEnd });
            }
        }
    }

    /// Work for a free connection, or null when there's nothing worth taking.
    /// after: where the piece it just finished ended, if it did.
    public Segment? Next(int worker, long? after, TimeSpan now)
    {
        foreach (var s in _segments)
            if (s.Owner == worker && s.Left > 0) { Give(s, worker, now); return s; }

        Segment? open = null;
        foreach (var s in _segments)
        {
            if (s.Owner is not null || s.Left <= 0) continue;
            if (s.Start == after) { open = s; break; }
            open ??= s;
        }
        if (open is not null) { Give(open, worker, now); return open; }

        Segment? largest = null;
        foreach (var s in _segments)
            if (s.Left > 0 && WorthSplitting(s, now) && (largest is null || s.Left > largest.Left)) largest = s;
        if (largest is null) return null;
        long half = largest.Left / 2;
        if (half < SmallestPiece) return null;
        long at = largest.Claimed + half;
        long aligned = AlignDown(at);
        if (aligned >= largest.Claimed + SmallestPiece) at = aligned;

        var upper = new Segment { Start = at, Claimed = at, Written = at, End = largest.End };
        largest.End = at;
        _segments.Insert(_segments.IndexOf(largest) + 1, upper);
        Give(upper, worker, now);
        return upper;
    }

    /// Whether splitting can make a piece end sooner: at the speed its connection has
    /// shown, it still needs at least two grace periods. The new half starts a
    /// first-byte time late, so a piece finished sooner gains nothing but a request
    /// (at a download's end, splits down to the smallest piece used to make dozens).
    bool WorthSplitting(Segment s, TimeSpan now)
    {
        double? speed = SpeedOf(s, now) ?? _pace;
        if (speed is not > 0) return true;
        return TimeSpan.FromSeconds(s.Left / speed.Value) >= Grace * 2;
    }

    static double? SpeedOf(Segment s, TimeSpan now)
    {
        if (s.FirstAt is not { } first || s.Got < Shown) return null;
        var took = now - first;
        return took >= ShownIn ? s.Got / took.TotalSeconds : null;
    }

    /// Claims up to count bytes at the piece's Claimed, to write there.
    public ClaimResult Claim(Segment segment, int worker, int count, TimeSpan now)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (segment.Owner != worker) return new ClaimResult(segment.Claimed, 0, Lost: true);
        int allowed = (int)Math.Min(count, Math.Max(0, segment.Left));
        long at = segment.Claimed;
        segment.Claimed += allowed;
        if (allowed > 0)
        {
            // The pauses between bytes, not the wait for the first.
            if (segment.Receiving && now - segment.HeardAt > segment.LongestGap) segment.LongestGap = now - segment.HeardAt;
            segment.FirstAt ??= now;
            segment.Got += allowed;
            segment.HeardAt = now;
            segment.Receiving = true;
            _lastClaim = now;
        }
        return new ClaimResult(at, allowed, Lost: false);
    }

    /// Bytes claimed earlier are now on disk. A piece written to its end is let go,
    /// and its connection's speed joins the download's pace.
    public void Commit(Segment segment, int count)
    {
        if (segment.Written + count > segment.Claimed)
            throw new InvalidOperationException("Committing bytes that were never claimed.");
        segment.Written += count;
        if (!segment.IsDone || segment.Owner is null) return;
        if (segment.FirstAt is { } first && segment.Got >= Shown)
        {
            var took = segment.HeardAt - first;
            if (took >= TimeSpan.FromMilliseconds(50))
            {
                double speed = segment.Got / took.TotalSeconds;
                _pace = _pace is { } pace ? pace * 0.7 + speed * 0.3 : speed;
            }
        }
        segment.Owner = null;
        segment.Receiving = false;
    }

    /// When a piece's connection went quiet, and the silence that makes it stalled;
    /// null while it isn't.
    (TimeSpan Heard, TimeSpan Limit)? Quiet(Segment s, TimeSpan now)
    {
        if (s.Owner is null || s.IsDone || StallAfter == TimeSpan.MaxValue) return null;
        // Never sooner than two grace periods: a request on its way isn't stalled.
        var normal = s.LongestGap * StallGaps;
        if (normal < Grace * 2) normal = Grace * 2;
        var limit = StallAfter > normal ? StallAfter : normal;
        return now - s.HeardAt >= limit ? (s.HeardAt, limit) : null;
    }

    /// Whether a connection should reconnect now: it is silent while another
    /// received well after it went quiet, so the line works and only its path
    /// doesn't. When they all go quiet (the line dropped) none does; and only one
    /// reconnects each half stall time (behind a line that slows down, many go
    /// quiet at once).
    public bool Stalled(int worker, TimeSpan now)
    {
        var s = _segments.FirstOrDefault(s => s.Owner == worker && !s.IsDone);
        if (s is null || Quiet(s, now) is not { } quiet) return false;
        bool othersReceived = _lastClaim is { } last && last >= quiet.Heard + quiet.Limit / 4;
        bool turn = _reconnectedAt is not { } then || now - then >= quiet.Limit / 2;
        if (!othersReceived || !turn) return false;
        _reconnectedAt = now;
        return true;
    }

    /// A free connection, with nothing worth splitting, takes over what a stalled
    /// one hasn't received (the most, if several have): its whole piece if nothing
    /// came for it yet (whose own claims are then Lost), else everything past what
    /// it claimed. Without it a download's end waits for the stalled one to wake up
    /// or time out.
    public Segment? TakeStalled(int worker, TimeSpan now)
    {
        Segment? stalled = null;
        foreach (var s in _segments)
            if (s.Owner != worker && s.Left > 0 && Quiet(s, now) is not null && (stalled is null || s.Left > stalled.Left))
                stalled = s;
        if (stalled is null) return null;
        if (!stalled.Receiving)
        {
            Give(stalled, worker, now);
            return stalled;
        }
        var rest = new Segment { Start = stalled.Claimed, Claimed = stalled.Claimed, Written = stalled.Claimed, End = stalled.End };
        stalled.End = stalled.Claimed;
        // All it kept is already written: let it go, as Commit would.
        if (stalled.IsDone) { stalled.Owner = null; stalled.Receiving = false; }
        _segments.Insert(_segments.IndexOf(stalled) + 1, rest);
        Give(rest, worker, now);
        return rest;
    }

    /// A connection failed or reconnects: what it claimed but didn't write is to
    /// fetch again. It keeps its piece and gets it back from Next.
    public void Abandon(int worker)
    {
        foreach (var s in _segments)
            if (s.Owner == worker) { s.Claimed = s.Written; s.Receiving = false; }
    }

    /// A connection leaves: its piece goes to whoever is free.
    public void Release(int worker)
    {
        foreach (var s in _segments)
            if (s.Owner == worker) { s.Owner = null; s.Receiving = false; s.Claimed = s.Written; }
    }

    /// Every connection stopped (a pause): nobody owns anything.
    public void ReleaseAll()
    {
        foreach (var s in _segments) { s.Owner = null; s.Receiving = false; s.Claimed = s.Written; }
    }

    /// What's written, to save: a finished piece is folded into the one after it.
    public List<SegmentState> Snapshot()
    {
        var result = new List<SegmentState>();
        long? foldedStart = null;
        for (int i = 0; i < _segments.Count; i++)
        {
            var s = _segments[i];
            long start = foldedStart ?? s.Start;
            if (s.IsDone && i < _segments.Count - 1) { foldedStart = start; continue; }
            foldedStart = null;
            result.Add(new SegmentState(start, s.Written, s.End));
        }
        return result;
    }
}
