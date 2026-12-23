using System.Buffers;
using System.Diagnostics;

namespace Dungaw.Transfers;

public enum TransferState { Ready, Running, Paused, Completed, Failed, Canceled }

/// How far it got; Pieces, for Dungaw's own fetch, shows each piece.
public readonly record struct TransferProgress(long Received, long Size, int Connections, IReadOnlyList<PieceView>? Pieces = null);

/// One piece as shown: bytes [Start, End), written up to Written, and whether a
/// connection is on it now.
public readonly record struct PieceView(long Start, long Written, long End, bool Working)
{
    /// From a saved state: nothing is working.
    public static IReadOnlyList<PieceView> From(IEnumerable<SegmentState> saved) =>
        saved.Select(s => new PieceView(s.Start, s.Written, s.End, false)).ToList();
}

/// The first request of a download, kept open: a 206 from byte 0 that says how
/// big the file is. A job takes it over as its first connection.
public sealed class Probe : IDisposable
{
    internal Requester Http { get; }
    internal HttpResponseMessage? Response { get; private set; }
    public TransferRequest Request { get; }
    public Uri FinalUrl { get; }
    public long Size { get; }
    public Validators Validators { get; }
    public string? MediaType { get; }
    /// How long the server took to answer it, redirects and all.
    internal TimeSpan FirstByte { get; }

    internal Probe(TransferRequest request, Requester http, HttpResponseMessage response, Uri finalUrl, long size, TimeSpan firstByte)
    {
        FirstByte = firstByte;
        Request = request;
        Http = http;
        Response = response;
        FinalUrl = finalUrl;
        Size = size;
        Validators = Validators.From(response);
        MediaType = response.Content.Headers.ContentType?.MediaType;
    }

    internal HttpResponseMessage? TakeResponse()
    {
        var response = Response;
        Response = null;
        return response;
    }

    bool _adopted;
    internal void Adopt() => _adopted = true;

    public void Dispose()
    {
        Response?.Dispose();
        Response = null;
        if (!_adopted) Http.Dispose();
    }
}

/// A probe, or why there's none.
public sealed record ProbeResult(Probe? Probe, string? Refusal);

/// One file fetched over several connections into a part file. It is shared out
/// in equal pieces, one a connection; a connection that comes free takes an open
/// piece, splits the largest one left, or takes over from a stalled one. Bytes go
/// to the disk in the background, so a slow disk doesn't hold the network up, and
/// the disk is flushed when enough is written rather than every few seconds.
/// Pauses, carries on after a restart from its ResumeState, and keeps to the
/// shared speed limit. Its events come from background threads.
public sealed class SegmentedDownload
{
    /// Received bytes are written in batches of up to this many.
    const int BatchSize = 256 * 1024;
    /// Not more connections than pieces of this size.
    const long InitialPiece = 64 * 1024;
    /// Bytes waiting for the disk, across connections, past which a connection
    /// waits for its writes before it reads more.
    const long HoldMax = 64L * 1024 * 1024;
    const int MostRetries = 5;
    const int TailBytes = 64;
    static readonly TimeSpan LongestBackoff = TimeSpan.FromSeconds(30);
    /// A batch is written at least this often, full or not.
    static readonly TimeSpan WriteAtLeastEvery = TimeSpan.FromSeconds(1);
    static readonly TimeSpan SpeedEvery = TimeSpan.FromMilliseconds(500);
    /// A connection shows its speed once it has received this much over this long.
    const long SpeedShownBytes = 256 * 1024;
    static readonly TimeSpan SpeedShownIn = TimeSpan.FromMilliseconds(100);
    /// After the disk held a connection up, nobody is found slow for this long:
    /// it was the disk.
    static readonly TimeSpan DiskBlameFor = TimeSpan.FromSeconds(5);
    /// Flushed at least this often while new bytes come, and even when the
    /// disk seems too slow for it, after this long.
    static readonly TimeSpan FlushAtLeastEvery = TimeSpan.FromSeconds(30);
    static readonly TimeSpan FlushAnywayAfter = TimeSpan.FromSeconds(60);
    /// A flush is put off while it would take longer than this.
    static readonly TimeSpan FlushFitsIn = TimeSpan.FromSeconds(5);
    const double FirstFlushRate = 150.0 * 1024 * 1024;
    static readonly TimeSpan LeastGrace = TimeSpan.FromMilliseconds(20);

    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static TimeSpan Now => Clock.Elapsed;

    readonly TransferRequest _request;
    readonly Requester _http;
    readonly object _lock = new();       // the planner, the run's flags and the speeds
    readonly SemaphoreSlim _refreshing = new(1, 1);
    readonly SegmentPlanner _planner;
    readonly Validators _validators;
    HttpResponseMessage? _first;
    Uri _finalUrl;
    PartFile? _part;
    bool _partMade;

    CancellationTokenSource? _cancel;
    Task<TransferState>? _run;
    bool _pausing, _canceling, _refreshed;
    TransferProblem? _fatal;
    string? _lastReason;
    int _live;

    // How the connections are doing (under _lock): the server's first-byte time,
    // the best speed one connection has shown, the best second of all of them,
    // when the disk last held one up, and when one was last dropped as slow.
    TimeSpan _firstByte;
    double _bestOne, _link;
    TimeSpan? _diskHeldAt, _shedAt;
    long _got;   // bytes received, for the best second
    long _held;  // bytes waiting for the disk

    // The disk: a flush in the background, and how fast flushes go.
    Task _flushing = Task.CompletedTask;
    double _flushRate = FirstFlushRate;
    long _flushedWritten;
    TimeSpan _flushedAt;

    public Uri OriginalUrl => _request.Url;
    public Uri FinalUrl => _finalUrl;
    public long Size => _planner.Size;
    /// Where it's going; CompletedPath says where it went (another name if this was taken).
    public string FinalPath { get; }
    public string PartPath => PartFile.PathFor(FinalPath);
    public string? CompletedPath { get; private set; }
    public bool IsPrivate => _request.IsPrivate;

    public TransferState State { get; private set; } = TransferState.Ready;
    /// Why it stopped, in a few plain words.
    public string? Problem { get; private set; }
    /// The file on the server isn't the one half downloaded: only starting again helps.
    public bool FileChanged { get; private set; }
    public bool CanResume => State is TransferState.Ready or TransferState.Paused or TransferState.Failed && !FileChanged;

    public event Action<TransferProgress>? Progress;
    /// What to save to carry on later; raised as the disk is flushed while it
    /// runs, and as it pauses or fails.
    public event Action<ResumeState>? Checkpoint;
    public event Action<SegmentedDownload>? StateChanged;

    /// Takes over a probe: its open reply becomes the first connection.
    public SegmentedDownload(Probe probe, string finalPath)
    {
        _request = probe.Request;
        _http = probe.Http;
        probe.Adopt();
        _first = probe.TakeResponse();
        _finalUrl = probe.FinalUrl;
        _validators = probe.Validators;
        _firstByte = probe.FirstByte;
        _planner = new SegmentPlanner(probe.Size, firstOwner: _first is null ? null : 0, Now);
        FinalPath = finalPath;
    }

    SegmentedDownload(TransferRequest request, ResumeState state)
    {
        _request = request;
        _http = new Requester(request);
        _finalUrl = Uri.TryCreate(state.FinalUrl, UriKind.Absolute, out var final) ? final : request.Url;
        _validators = new Validators(state.ETag, state.LastModified);
        _planner = SegmentPlanner.Resume(state.Segments, state.Size);
        FinalPath = PartFile.FinalPathOf(state.PartPath);
        _partMade = true;
    }

    /// A download saved earlier (Ready until Start). Throws ArgumentException if
    /// the saved pieces don't make up the file.
    public static SegmentedDownload FromState(ResumeState state, TransferRequest request) => new(request, state);

    public long Received { get { lock (_lock) return _planner.Written; } }

    /// Every piece and how far it got, for the piece map.
    public IReadOnlyList<PieceView> Pieces()
    {
        lock (_lock)
            return _planner.Segments.Select(s => new PieceView(s.Start, s.Written, s.End, s.Owner is not null && !s.IsDone)).ToList();
    }
    public int Connections => Volatile.Read(ref _live);

    public ResumeState Snapshot()
    {
        List<SegmentState> segments;
        lock (_lock) segments = _planner.Snapshot();
        return new ResumeState
        {
            OriginalUrl = OriginalUrl.AbsoluteUri,
            FinalUrl = _finalUrl.AbsoluteUri,
            Referrer = _request.Referrer,
            UserAgent = _request.UserAgent,
            PartPath = PartPath,
            Size = Size,
            ETag = _validators.ETag,
            LastModified = _validators.LastModified,
            Segments = segments,
        };
    }

    // ------------------------------------------------------------ probe

    /// Asks for the file from byte 0. A probe comes back only for a 206 that starts
    /// at 0 and gives the size, a size matching what the browser saw (when it
    /// saw one), and not a web page where a file was expected.
    public static async Task<ProbeResult> ProbeAsync(TransferRequest request, long expectedSize, string? expectedMediaType,
        CancellationToken cancel = default)
    {
        var http = new Requester(request);
        HttpResponseMessage? response = null;
        bool kept = false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(request.ProbeTimeout);
        long asked = Stopwatch.GetTimestamp();
        try
        {
            (response, var finalUrl) = await http.FollowAsync(request.Url, 0, null, timeout.Token).ConfigureAwait(false);
            var refusal = Refusal(response, expectedSize, expectedMediaType);
            if (refusal is not null) return new ProbeResult(null, refusal);
            long size = response.Content.Headers.ContentRange!.Length!.Value;
            kept = true;
            return new ProbeResult(new Probe(request, http, response, finalUrl, size, Stopwatch.GetElapsedTime(asked)), null);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException
                                      or RetryableException or TransferProblem or InvalidOperationException)
        {
            return new ProbeResult(null, e is OperationCanceledException ? "no answer in time" : e.Message);
        }
        finally
        {
            if (!kept) { response?.Dispose(); http.Dispose(); }
        }
    }

    static string? Refusal(HttpResponseMessage response, long expectedSize, string? expectedMediaType)
    {
        if ((int)response.StatusCode != 206) return $"no ranges ({(int)response.StatusCode})";
        if (response.Content.Headers.ContentRange is not { From: 0, Length: > 0 } range) return "no usable Content-Range";
        if (expectedSize > 0 && range.Length != expectedSize) return $"size {range.Length} isn't the {expectedSize} expected";
        bool page = response.Content.Headers.ContentType?.MediaType is "text/html" or "application/xhtml+xml";
        if (page && expectedMediaType is not ("text/html" or "application/xhtml+xml")) return "a web page, not a file";
        return null;
    }


    // ------------------------------------------------------------ control

    /// Starts, or carries on after a pause or a failure. The task ends when this
    /// run stops, with how it stopped.
    public Task<TransferState> Start()
    {
        lock (_lock)
        {
            if (State == TransferState.Running) return _run!;
            if (!CanResume) return Task.FromResult(State);
            _fatal = null;
            _pausing = _canceling = _refreshed = false;
            _lastReason = null;
            Problem = null;
            _cancel = new CancellationTokenSource();
            var first = _first;
            _first = null;
            var token = _cancel.Token;
            State = TransferState.Running;
            _run = Task.Run(() => RunAsync(first, token));
        }
        StateChanged?.Invoke(this);
        return _run;
    }

    /// Saves where it got to, then stops.
    public async Task PauseAsync()
    {
        Task? run;
        lock (_lock)
        {
            if (State != TransferState.Running) return;
            _pausing = true;
            _cancel!.Cancel();
            run = _run;
        }
        if (run is not null) await run.ConfigureAwait(false);
    }

    /// Stops and deletes the part file.
    public async Task CancelAsync()
    {
        Task? run = null;
        bool now = false;
        lock (_lock)
        {
            if (State == TransferState.Running) { _canceling = true; _cancel!.Cancel(); run = _run; }
            else if (State is not (TransferState.Completed or TransferState.Canceled)) now = true;
        }
        if (run is not null) { await run.ConfigureAwait(false); return; }
        if (!now) return;
        _first?.Dispose();
        _first = null;
        DropPart();
        _http.Dispose();
        SetState(TransferState.Canceled);
    }

    void SetState(TransferState state)
    {
        lock (_lock) State = state;
        StateChanged?.Invoke(this);
    }

    void Fail(TransferProblem problem)
    {
        lock (_lock)
        {
            _fatal ??= problem;
            _cancel?.Cancel();
        }
    }

    // ------------------------------------------------------------ run

    async Task<TransferState> RunAsync(HttpResponseMessage? first, CancellationToken cancel)
    {
        using var stopTicking = new CancellationTokenSource();
        Task ticking = Task.CompletedTask;
        try
        {
            if (_part is null)
            {
                bool resuming = _partMade;
                _part = resuming ? PartFile.Reopen(PartPath, Size, Size - Received) : PartFile.Create(PartPath, Size);
                _partMade = true;
                if (resuming && !_validators.Any) await CheckTailAsync(cancel).ConfigureAwait(false);
            }
            // A small file gets fewer connections: each at least a piece's worth.
            long left = Size - Received;
            int count = (int)Math.Max(1, Math.Min(Math.Max(1, _request.Connections), (left + InitialPiece - 1) / InitialPiece));
            lock (_lock)
            {
                _planner.StallAfter = _request.ShedSlow ? _request.StallAfter : TimeSpan.MaxValue;
                _planner.Grace = GraceFor(_firstByte);
                _planner.Spread(count);
            }
            _flushedWritten = Received;
            _flushedAt = Now;
            ticking = TickAsync(stopTicking.Token);
            var workers = new Task[count];
            for (int i = 0; i < count; i++)
            {
                int id = i;
                var response = i == 0 ? first : null;
                workers[i] = Task.Run(() => WorkAsync(id, response, cancel));
            }
            first = null;
            await Task.WhenAll(workers).ConfigureAwait(false);
        }
        catch (TransferProblem p) { Fail(p); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception e) when (e is HttpRequestException or IOException or RetryableException or OperationCanceledException)
        {
            Fail(new TransferProblem("the connection was lost"));
        }
        finally
        {
            first?.Dispose();
            stopTicking.Cancel();
            try { await ticking.ConfigureAwait(false); } catch (OperationCanceledException) { }
            await _flushing.ConfigureAwait(false);
        }
        return Conclude();
    }

    TransferState Conclude()
    {
        bool canceling, pausing;
        TransferProblem? fatal;
        lock (_lock)
        {
            _planner.ReleaseAll();
            canceling = _canceling;
            pausing = _pausing;
            fatal = _fatal;
        }
        Progress?.Invoke(new TransferProgress(Received, Size, 0, Pieces()));

        if (canceling)
        {
            DropPart();
            _http.Dispose();
            SetState(TransferState.Canceled);
        }
        else if (fatal is not null) Stop(fatal);
        else if (pausing)
        {
            if (!SaveAndClose()) return State;
            SetState(TransferState.Paused);
        }
        else if (IsDone())
        {
            try
            {
                // Every byte is saved as here first: if the file can't take its name now,
                // trying again has only that left to do.
                SaveCheckpoint();
                // Finish lets go of the file whether or not it works.
                var part = _part!;
                _part = null;
                CompletedPath = part.Finish(FinalPath, _request.IsPrivate ? null : _finalUrl.AbsoluteUri,
                    _request.IsPrivate ? null : _request.Referrer);
                _http.Dispose();
                SetState(TransferState.Completed);
            }
            catch (TransferProblem p) { Stop(p); }
        }
        else Stop(new TransferProblem(_lastReason ?? "the connection was lost"));
        return State;
    }

    bool IsDone() { lock (_lock) return _planner.IsDone; }

    /// Failed: kept to carry on later, unless the file changed on the server.
    void Stop(TransferProblem problem)
    {
        Problem = problem.Message;
        FileChanged = problem.FileChanged;
        if (problem.FileChanged) DropPart();
        else SaveAndClose();
        SetState(TransferState.Failed);
    }

    /// Saves the resume state and lets the part file go; false if even that failed.
    bool SaveAndClose()
    {
        if (_part is null) return true;
        try
        {
            SaveCheckpoint();
            return true;
        }
        catch (TransferProblem p)
        {
            Problem = p.Message;
            SetState(TransferState.Failed);
            return false;
        }
        finally
        {
            _part?.Dispose();
            _part = null;
        }
    }

    void DropPart()
    {
        if (_part is not null) { _part.Delete(); _part = null; }
        else try { File.Delete(PartPath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// The pieces first, then the disk, then the save: what's saved is never
    /// more than what's on the disk.
    void SaveCheckpoint()
    {
        var state = Snapshot();
        var began = Now;
        _part?.Flush();
        var took = Now - began;
        long fresh = state.Written - _flushedWritten;
        // Small flushes say little about the disk's speed.
        if (fresh >= 1024 * 1024 && took > TimeSpan.FromMilliseconds(1))
            _flushRate = _flushRate * 0.7 + fresh / took.TotalSeconds * 0.3;
        _flushedWritten = state.Written;
        _flushedAt = Now;
        Checkpoint?.Invoke(state);
    }

    /// A sixteenth of the file between flushes, from 1 to 64 MiB.
    long FlushBytes => Math.Clamp(Size / 16, 1024 * 1024, 64 * 1024 * 1024);

    /// Whether to flush now: enough was written (or some, a while ago), and the
    /// disk will be done with it soon, or it was put off long enough. A flush
    /// every couple of seconds held a whole fast download up on a slow disk.
    bool FlushDue(TimeSpan now)
    {
        long fresh = Received - _flushedWritten;
        if (fresh <= 0) return false;
        var since = now - _flushedAt;
        if (fresh < FlushBytes && since < FlushAtLeastEvery) return false;
        return fresh / _flushRate <= FlushFitsIn.TotalSeconds || since >= FlushAnywayAfter;
    }

    async Task TickAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(_request.ProgressEvery);
        var looked = Now;
        var window = Now;
        long windowGot = Interlocked.Read(ref _got);
        while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false))
        {
            Progress?.Invoke(new TransferProgress(Received, Size, Connections, Pieces()));
            var now = Now;

            // The best second of all connections together, a disk that held one up aside.
            if (now - window >= TimeSpan.FromSeconds(1))
            {
                long got = Interlocked.Read(ref _got);
                double rate = (got - windowGot) / (now - window).TotalSeconds;
                lock (_lock)
                    if (_diskHeldAt is not { } held || held < window) _link = Math.Max(_link, rate);
                window = now;
                windowGot = got;
            }

            if (now - looked < _request.CheckpointEvery || !_flushing.IsCompleted) continue;
            looked = now;
            if (!FlushDue(now)) continue;
            _flushing = Task.Run(() =>
            {
                try { SaveCheckpoint(); }
                catch (TransferProblem p) { Fail(p); }
            });
        }
    }

    // ------------------------------------------------------------ connections

    static TimeSpan GraceFor(TimeSpan firstByte) => firstByte * 2 > LeastGrace ? firstByte * 2 : LeastGrace;

    /// Slowness is minded unless a speed limit makes every connection slow and
    /// keeps some waiting.
    bool MindsSlowness => _request.ShedSlow && _request.Limiter?.Limit is null;

    /// A request was answered after this long: the grace periods follow.
    void Answered(TimeSpan took)
    {
        lock (_lock)
        {
            _firstByte = _firstByte == TimeSpan.Zero ? took : _firstByte * 0.7 + took * 0.3;
            _planner.Grace = GraceFor(_firstByte);
        }
    }

    enum Outcome { Finished, Lost, Reconnect }

    async Task WorkAsync(int id, HttpResponseMessage? first, CancellationToken cancel)
    {
        int failures = 0;
        long? after = null;
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                Segment? segment;
                long from, end;
                bool done;
                lock (_lock)
                {
                    var now = Now;
                    segment = _planner.Next(id, after, now) ?? (MindsSlowness ? _planner.TakeStalled(id, now) : null);
                    from = segment?.Claimed ?? 0;
                    end = segment?.End ?? 0;
                    done = _planner.IsDone;
                }
                after = null;
                if (segment is null)
                {
                    if (done) break;
                    // Nothing to take yet: a connection may stall or leave.
                    try { await Task.Delay(_request.IdleLook, cancel).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                    continue;
                }

                var response = first;
                first = null;
                var url = _finalUrl;
                bool counted = false;
                try
                {
                    if (response is null)
                    {
                        var asked = Now;
                        response = await _http.SendAsync(url, from, end - 1, _validators.IfRange(), cancel).ConfigureAwait(false);
                        Answered(Now - asked);
                        Accept(response, from);
                    }
                    Interlocked.Increment(ref _live);
                    counted = true;
                    switch (await ReceiveAsync(id, segment, response, () => failures = 0, cancel).ConfigureAwait(false))
                    {
                        case Outcome.Finished:
                            lock (_lock) after = segment.End;
                            break;
                        case Outcome.Reconnect:
                            lock (_lock) _planner.Abandon(id);
                            break;
                    }
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { break; }
                catch (TransferProblem p) { Fail(p); break; }
                catch (Exception e) when (e is RetryableException or HttpRequestException or IOException or OperationCanceledException)
                {
                    lock (_lock) _planner.Abandon(id);
                    var retryable = e as RetryableException;
                    var reason = retryable?.Message ?? "the connection was lost";
                    lock (_lock) _lastReason = reason;
                    bool othersWorking = Volatile.Read(ref _live) - (counted ? 1 : 0) > 0;

                    // A server with a cap on connections turns the extra ones away.
                    if (retryable?.Status is 403 or 429 && othersWorking) break;
                    if (retryable?.DeadLink == true)
                    {
                        if (await RefreshAsync(url, cancel).ConfigureAwait(false)) continue;
                        if (othersWorking) break;
                        Fail(new TransferProblem("the link no longer works"));
                        break;
                    }
                    if (++failures > MostRetries)
                    {
                        if (othersWorking) break;
                        Fail(new TransferProblem(reason));
                        break;
                    }
                    try { await Task.Delay(Backoff(failures, retryable?.RetryAfter), cancel).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                }
                finally
                {
                    response?.Dispose();
                    if (counted) Interlocked.Decrement(ref _live);
                }
            }
        }
        finally
        {
            first?.Dispose();
            // A connection leaves; its piece goes to whoever is free.
            lock (_lock) _planner.Release(id);
        }
    }

    /// The first retry at once, then 1, 2, 4… steps up to 30 s; the server's
    /// Retry-After wins.
    TimeSpan Backoff(int failures, TimeSpan? retryAfter)
    {
        if (retryAfter is { } asked) return asked < TimeSpan.FromMinutes(5) ? asked : TimeSpan.FromMinutes(5);
        if (failures <= 1) return TimeSpan.Zero;
        var wait = _request.BackoffUnit * Math.Pow(2, failures - 2);
        return wait < LongestBackoff ? wait : LongestBackoff;
    }

    /// What a range request must come back as: a 206 for the same file, starting
    /// where asked.
    void Accept(HttpResponseMessage response, long from)
    {
        int status = (int)response.StatusCode;
        if (status == 206)
        {
            if (response.Content.Headers.ContentRange is not { From: { } start } range)
                throw new RetryableException("the server sent no range");
            if (range.Length is { } length && length != Size || _validators.ChangedIn(response))
                throw new TransferProblem("the file changed on the server", fileChanged: true);
            if (start != from) throw new RetryableException("the server sent the wrong piece");
            return;
        }
        // The whole file instead of a piece: If-Range failed, or ranges stopped.
        if (status is 200 or 416) throw new TransferProblem("the file changed on the server", fileChanged: true);
        if (status is 401 or 403 or 404 or 410 or 408 or 425 or 429 or >= 500)
            throw new RetryableException(status is 429 or >= 500 ? $"the server is busy ({status})" : $"the server refused ({status})",
                status, Requester.RetryAfter(response));
        throw new TransferProblem($"the server refused ({status})");
    }

    /// Walks the redirects again from the original address, once a run: a signed
    /// link that ran out gets a fresh one. True when there's a working address.
    async Task<bool> RefreshAsync(Uri failed, CancellationToken cancel)
    {
        try { await _refreshing.WaitAsync(cancel).ConfigureAwait(false); }
        catch (OperationCanceledException) { return false; }
        try
        {
            if (_finalUrl != failed) return true; // another connection already did
            if (_refreshed) return false;
            _refreshed = true;
            var (response, url) = await _http.FollowAsync(OriginalUrl, 0, 0, cancel).ConfigureAwait(false);
            using (response)
            {
                if ((int)response.StatusCode != 206 || response.Content.Headers.ContentRange?.Length != Size
                    || _validators.ChangedIn(response)) return false;
            }
            _finalUrl = url;
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException
                                      or RetryableException or TransferProblem) { return false; }
        finally { _refreshing.Release(); }
    }

    /// Reads one reply into its piece. Every read is paid for (a limit slows the
    /// server too), then claimed, then handed to the writer; between reads, every
    /// LookUpEvery, the connection sees whether it stalled, is far slower than
    /// it should be, or has nothing left to fetch.
    async Task<Outcome> ReceiveAsync(int id, Segment segment, HttpResponseMessage response, Action progressed, CancellationToken cancel)
    {
        var writer = new Writer(this, segment, progressed);
        Task<int>? read = null;
        try
        {
            var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            var began = Now;
            var heard = began;
            var measured = began;
            TimeSpan? firstAt = null;
            long got = 0;
            var tick = Task.Delay(_request.LookUpEvery, cancel);
            while (true)
            {
                read ??= stream.ReadAsync(writer.Space, cancel).AsTask();
                if (!read.IsCompleted) await Task.WhenAny(read, tick).ConfigureAwait(false);
                var now = Now;

                if (tick.IsCompleted)
                {
                    cancel.ThrowIfCancellationRequested();
                    tick = Task.Delay(_request.LookUpEvery, cancel);
                    writer.SendIfDue(now);
                    lock (_lock)
                    {
                        // Taken over, or split down to what's claimed: nothing more to fetch here.
                        if (segment.Owner != id) return Outcome.Lost;
                        if (segment.Left <= 0) return Outcome.Finished;
                    }
                    if (MindsSlowness)
                    {
                        bool stalled;
                        lock (_lock) stalled = _planner.Stalled(id, now);
                        if (stalled) return Outcome.Reconnect;
                        if (firstAt is { } since && now - began >= _request.ShedGrace
                            && Slow(segment, got / (now - since).TotalSeconds, now)) return Outcome.Reconnect;
                    }
                    if (now - heard >= _request.StallTimeout) throw new RetryableException("the connection stalled");
                }
                if (!read.IsCompleted) continue;

                int n = await read.ConfigureAwait(false);
                read = null;
                heard = now;
                if (n == 0)
                {
                    lock (_lock) if (segment.Claimed >= segment.End) return Outcome.Finished;
                    throw new RetryableException("the connection closed early");
                }
                if (_request.Limiter is { } limiter) await limiter.WaitAsync(n, cancel).ConfigureAwait(false);
                ClaimResult claim;
                lock (_lock) claim = _planner.Claim(segment, id, n, Now);
                if (claim.Lost)
                {
                    _request.Limiter?.Refund(n);
                    return Outcome.Lost;
                }
                _request.Limiter?.Refund(n - claim.Count);
                if (claim.Count > 0)
                {
                    firstAt ??= now;
                    got += claim.Count;
                    Interlocked.Add(ref _got, claim.Count);
                    await writer.ReceivedAsync(claim.At, claim.Count, Now).ConfigureAwait(false);
                }
                // A split moved the piece's end: the rest is another connection's.
                if (claim.Count < n) return Outcome.Finished;
                lock (_lock) if (segment.Left <= 0) return Outcome.Finished;

                if (firstAt is { } first && now - measured >= SpeedEvery)
                {
                    measured = now;
                    var took = now - first;
                    if (got >= SpeedShownBytes && took >= SpeedShownIn)
                        lock (_lock) _bestOne = Math.Max(_bestOne, got / took.TotalSeconds);
                }
            }
        }
        finally
        {
            // A read still out is writing into the writer's buffer: closing the
            // reply ends it, and the buffer goes back only after.
            if (read is { IsCompleted: false })
            {
                response.Dispose();
                try { await read.ConfigureAwait(false); } catch (Exception) { }
            }
            else if (read is { IsFaulted: true }) _ = read.Exception;
            // Everything claimed is written before the planner hears of anything else.
            await writer.DrainAsync().ConfigureAwait(false);
        }
    }

    /// Whether a connection is so slow it should reconnect, for perhaps a better
    /// path: four times slower than its fair share of the best second (never more
    /// than the best one connection has done), and not about to finish anyway.
    /// One at a time, and not while the disk is what's slow.
    bool Slow(Segment segment, double speed, TimeSpan now)
    {
        lock (_lock)
        {
            if (_diskHeldAt is { } held && now - held < DiskBlameFor) return false;
            int receiving = _planner.ReceivingWorkers;
            if (receiving < 2 || _bestOne <= 0 || speed <= 0) return false;
            double bar = Math.Min(_bestOne, Math.Max(_link, _bestOne) / receiving);
            if (speed * 4 >= bar) return false;
            if (segment.Left / speed <= _request.ShedGrace.TotalSeconds) return false;
            if (_shedAt is { } last && now - last < _request.ShedGrace) return false;
            _shedAt = now;
            return true;
        }
    }

    void DiskHeld(TimeSpan now)
    {
        lock (_lock) _diskHeldAt = now;
    }

    /// Writes a batch once the ones before it are written, then commits it.
    async Task WriteAfter(Task previous, Segment segment, byte[] buffer, int offset, int count, long at, Action progressed)
    {
        try
        {
            await previous.ConfigureAwait(false);
            await _part!.WriteAsync(at, buffer.AsMemory(offset, count), CancellationToken.None).ConfigureAwait(false);
            lock (_lock) _planner.Commit(segment, count);
            progressed();
        }
        finally { Interlocked.Add(ref _held, -count); }
    }

    static async Task ReturnAfter(Task previous, byte[] buffer)
    {
        try { await previous.ConfigureAwait(false); }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    /// Gathers one reply's bytes in pooled buffers and writes them in the
    /// background, in order, so reading goes on while the disk works. Holds the
    /// reader up only when too much waits for the disk.
    sealed class Writer(SegmentedDownload job, Segment segment, Action progressed)
    {
        byte[]? _buffer = ArrayPool<byte>.Shared.Rent(BatchSize);
        int _filled, _sent;
        long _at;          // where the byte at _sent goes in the file
        TimeSpan _since;   // when the oldest unsent byte came
        Task _chain = Task.CompletedTask;

        /// Where the next read goes.
        public Memory<byte> Space => _buffer.AsMemory(_filled, BatchSize - _filled);

        /// count bytes were read into Space and claimed at at.
        public async ValueTask ReceivedAsync(long at, int count, TimeSpan now)
        {
            if (_chain.IsFaulted) await _chain.ConfigureAwait(false);
            if (_filled == _sent) { _at = at; _since = now; }
            else Debug.Assert(at == _at + (_filled - _sent), "claims of one reply follow each other");
            _filled += count;
            if (_filled >= BatchSize)
            {
                Send();
                _chain = ReturnAfter(_chain, _buffer!);
                _buffer = ArrayPool<byte>.Shared.Rent(BatchSize);
                _filled = _sent = 0;
            }
            else SendIfDue(now);
            if (Interlocked.Read(ref job._held) > HoldMax)
            {
                job.DiskHeld(now);
                await _chain.ConfigureAwait(false);
            }
        }

        public void SendIfDue(TimeSpan now)
        {
            if (_filled > _sent && now - _since >= WriteAtLeastEvery) Send();
        }

        void Send()
        {
            int offset = _sent, count = _filled - _sent;
            long at = _at;
            _sent = _filled;
            _at += count;
            Interlocked.Add(ref job._held, count);
            _chain = job.WriteAfter(_chain, segment, _buffer!, offset, count, at, progressed);
        }

        /// Writes what's left and waits for every write; throws if one failed.
        public async Task DrainAsync()
        {
            if (_buffer is null) return;
            if (_filled > _sent) Send();
            _chain = ReturnAfter(_chain, _buffer);
            _buffer = null;
            await _chain.ConfigureAwait(false);
        }
    }

    /// With nothing to tell versions apart, the last bytes written are fetched
    /// again and compared with the disk before carrying on.
    async Task CheckTailAsync(CancellationToken cancel)
    {
        Segment? segment;
        lock (_lock) segment = _planner.Segments.Where(s => s.Written - s.Start >= TailBytes).MaxBy(s => s.Written);
        if (segment is null) return;
        long from = segment.Written - TailBytes;
        for (int attempt = 0; ; attempt++)
        {
            var url = _finalUrl;
            using var response = await _http.SendAsync(url, from, segment.Written - 1, null, cancel).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (status is 401 or 403 or 404 or 410 && attempt == 0 && await RefreshAsync(url, cancel).ConfigureAwait(false)) continue;
            if (status is 200 or 416) throw new TransferProblem("the file changed on the server", fileChanged: true);
            if (status != 206) throw new TransferProblem($"the server refused ({status})");
            if (response.Content.Headers.ContentRange is not { From: { } start } range || start != from
                || range.Length is { } length && length != Size)
                throw new TransferProblem("the file changed on the server", fileChanged: true);
            var theirs = new byte[TailBytes];
            await using (var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
                await stream.ReadExactlyAsync(theirs, cancel).ConfigureAwait(false);
            var mine = new byte[TailBytes];
            int got = 0;
            while (got < TailBytes)
            {
                int n = await _part!.ReadAsync(from + got, mine.AsMemory(got), cancel).ConfigureAwait(false);
                if (n == 0) break;
                got += n;
            }
            if (!theirs.AsSpan().SequenceEqual(mine)) throw new TransferProblem("the file changed on the server", fileChanged: true);
            return;
        }
    }
}
