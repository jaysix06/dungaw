using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using Dungaw.Transfers;

namespace Dungaw.Tests;

/// A server in memory: one file, ranges, an ETag, and as many faults as asked for.
sealed class FakeServer : HttpMessageHandler
{
    public byte[] Data;
    public string? ETag = "\"v1\"";
    public bool IgnoreRanges;
    /// Of each request, the chance it fails outright, or breaks off part way.
    public double FailChance, BreakChance;
    /// A pause on each read, so a download takes a while.
    public TimeSpan ReadDelay = TimeSpan.Zero;
    /// Every this many requests (0: never), one crawls (8 KiB a read, 100 ms
    /// apart), or goes silent for good after HangAfter bytes.
    public int CrawlEvery, HangEvery;
    public int HangAfter = 100 * 1024;
    public Uri Redirect = new("https://files.test/start");
    public Uri Final = new("https://cdn.test/file.bin");
    public int Requests;
    public readonly ConcurrentBag<string> RangesAsked = [];
    readonly Random _random;
    readonly object _lock = new();

    public FakeServer(int size, int seed = 1)
    {
        _random = new Random(seed);
        Data = new byte[size];
        _random.NextBytes(Data);
    }

    double Roll() { lock (_lock) return _random.NextDouble(); }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        int n = Interlocked.Increment(ref Requests);
        Assert.Equal(HttpVersion.Version11, request.Version);
        if (request.RequestUri == Redirect)
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = Final } });
        if (request.RequestUri != Final) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        if (Roll() < FailChance) throw new HttpRequestException("refused (fake)");

        var range = request.Headers.Range?.Ranges.SingleOrDefault();
        RangesAsked.Add(range?.ToString() ?? "-");
        bool honour = range is not null && !IgnoreRanges;
        if (honour && request.Headers.IfRange is { EntityTag: { } tag } && tag.Tag != ETag) honour = false;
        long from = honour ? range!.From ?? 0 : 0;
        long to = honour ? Math.Min(range!.To ?? Data.Length - 1, Data.Length - 1) : Data.Length - 1;
        bool crawl = CrawlEvery > 0 && n % CrawlEvery == 0, hang = HangEvery > 0 && n % HangEvery == 0;
        var body = new SlowStream(Data, (int)from, (int)(to - from + 1), crawl ? TimeSpan.FromMilliseconds(100) : ReadDelay,
            breakAfter: Roll() < BreakChance ? (int)((to - from + 1) * Roll()) : -1,
            chunk: crawl ? 8 * 1024 : 64 * 1024, hangAfter: hang ? HangAfter : -1);
        var response = new HttpResponseMessage(honour ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
        {
            Content = new StreamContent(body),
        };
        response.Content.Headers.ContentLength = to - from + 1;
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        if (honour) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, Data.Length);
        if (ETag is not null) response.Headers.ETag = new EntityTagHeaderValue(ETag);
        return Task.FromResult(response);
    }

    /// Serves a slice in small reads, maybe breaking off part way, or going
    /// silent until it's closed.
    sealed class SlowStream(byte[] data, int offset, int count, TimeSpan delay, int breakAfter, int chunk, int hangAfter) : Stream
    {
        int _at;
        readonly CancellationTokenSource _closed = new();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _closed.Cancel();
            base.Dispose(disposing);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (hangAfter >= 0 && _at >= hangAfter)
            {
                using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closed.Token);
                try { await Task.Delay(Timeout.Infinite, either.Token); }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new IOException("closed (fake)"); }
            }
            if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellationToken);
            if (breakAfter >= 0 && _at >= breakAfter) throw new IOException("connection reset (fake)");
            int n = Math.Min(Math.Min(buffer.Length, chunk), count - _at);
            if (hangAfter >= 0) n = Math.Min(n, Math.Max(1, hangAfter - _at));
            if (breakAfter >= 0) n = Math.Min(n, Math.Max(1, breakAfter - _at));
            if (n <= 0) return 0;
            data.AsMemory(offset + _at, n).CopyTo(buffer);
            _at += n;
            return n;
        }
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => count;
        public override long Position { get => _at; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

public sealed class SegmentedDownloadTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), "dungaw-tests", Guid.NewGuid().ToString("N"));

    public SegmentedDownloadTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    static TransferRequest RequestFor(FakeServer server, int connections = 8, TimeSpan? stallTimeout = null) => new()
    {
        Url = server.Redirect,
        Handler = server,
        Connections = connections,
        Referrer = "https://files.test/page",
        UserAgent = "test",
        BackoffUnit = TimeSpan.FromMilliseconds(5),
        StallTimeout = stallTimeout ?? TimeSpan.FromSeconds(10),
        ProgressEvery = TimeSpan.FromMilliseconds(20),
        CheckpointEvery = TimeSpan.FromMilliseconds(50),
        StallAfter = TimeSpan.FromMilliseconds(300),
        ShedGrace = TimeSpan.FromMilliseconds(300),
        LookUpEvery = TimeSpan.FromMilliseconds(50),
        IdleLook = TimeSpan.FromMilliseconds(20),
    };

    async Task<SegmentedDownload> StartedAsync(FakeServer server, string name = "file.bin", int connections = 8, TimeSpan? stallTimeout = null)
    {
        var result = await SegmentedDownload.ProbeAsync(RequestFor(server, connections, stallTimeout), server.Data.Length, null);
        Assert.Null(result.Refusal);
        return new SegmentedDownload(result.Probe!, Path.Combine(_folder, name));
    }

    [Fact]
    public async Task The_file_matches()
    {
        var server = new FakeServer(9 * 1024 * 1024 + 77);
        var job = await StartedAsync(server);
        Assert.Equal(TransferState.Completed, await job.Start().WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Equal(Path.Combine(_folder, "file.bin"), job.CompletedPath);
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
        Assert.False(File.Exists(job.PartPath));
        Assert.True(server.RangesAsked.Count > 1, "it should use more than one connection");
    }

    [Fact]
    public async Task The_finished_file_carries_the_mark_of_the_web()
    {
        var server = new FakeServer(600 * 1024);
        var job = await StartedAsync(server);
        await job.Start().WaitAsync(TimeSpan.FromSeconds(30));
        var mark = await File.ReadAllTextAsync(job.CompletedPath! + ":Zone.Identifier");
        Assert.Contains("ZoneId=3", mark);
        Assert.Contains("HostUrl=" + server.Final.AbsoluteUri, mark);
    }

    [Fact]
    public async Task A_taken_name_is_not_overwritten()
    {
        var server = new FakeServer(700 * 1024);
        var job = await StartedAsync(server, "taken.bin");
        await File.WriteAllTextAsync(Path.Combine(_folder, "taken.bin"), "mine");
        await job.Start().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(Path.Combine(_folder, "taken (1).bin"), job.CompletedPath);
        Assert.Equal("mine", await File.ReadAllTextAsync(Path.Combine(_folder, "taken.bin")));
    }

    /// Another program (a virus scanner, say) has the file open as it finishes, so it can't be renamed.
    static async Task<FileStream> HeldAsync(SegmentedDownload job, Task run)
    {
        while (!File.Exists(job.PartPath) || job.Received == 0) { Assert.False(run.IsCompleted); await Task.Delay(5); }
        return new FileStream(job.PartPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    }

    [Fact]
    public async Task A_finished_file_in_use_fails_with_a_reason_and_can_be_tried_again()
    {
        var server = new FakeServer(4 * 1024 * 1024, seed: 5) { ReadDelay = TimeSpan.FromMilliseconds(2) };
        var job = await StartedAsync(server);
        var run = job.Start();
        await using (await HeldAsync(job, run))
        {
            Assert.Equal(TransferState.Failed, await run.WaitAsync(TimeSpan.FromSeconds(60)));
            Assert.Equal(TransferState.Failed, job.State);
            Assert.NotNull(job.Problem);
        }
        Assert.Equal(TransferState.Completed, await job.Start().WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
    }

    [Fact]
    public async Task A_finished_file_in_use_for_a_moment_is_waited_for()
    {
        var server = new FakeServer(4 * 1024 * 1024, seed: 6) { ReadDelay = TimeSpan.FromMilliseconds(2) };
        var job = await StartedAsync(server);
        var run = job.Start();
        await using (await HeldAsync(job, run))
        {
            while (job.Received < job.Size) await Task.Delay(5);
            await Task.Delay(400);
        }
        Assert.Equal(TransferState.Completed, await run.WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
    }

    [Fact]
    public async Task A_flaky_server_still_gives_an_identical_file()
    {
        var server = new FakeServer(12 * 1024 * 1024 + 5, seed: 7) { FailChance = 0.15, BreakChance = 0.3 };
        // The probe itself must get through.
        server.FailChance = 0;
        var job = await StartedAsync(server);
        server.FailChance = 0.15;
        var state = await job.Start().WaitAsync(TimeSpan.FromSeconds(120));
        Assert.True(state == TransferState.Completed, job.Problem);
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
    }

    [Fact]
    public async Task Pause_and_resume_from_the_saved_state_gives_an_identical_file()
    {
        var server = new FakeServer(8 * 1024 * 1024 + 3, seed: 3) { ReadDelay = TimeSpan.FromMilliseconds(2) };
        var job = await StartedAsync(server);
        ResumeState? saved = null;
        job.Checkpoint += s => saved = s;
        var run = job.Start();
        while (job.Received < 2 * 1024 * 1024 && !run.IsCompleted) await Task.Delay(10);
        await job.PauseAsync();
        Assert.Equal(TransferState.Paused, job.State);
        Assert.NotNull(saved);
        Assert.True(saved!.Written > 0);
        Assert.True(File.Exists(saved.PartPath));

        // As after a restart: a new job from what was saved.
        server.ReadDelay = TimeSpan.Zero;
        var again = SegmentedDownload.FromState(saved, RequestFor(server));
        Assert.Equal(saved.Written, again.Received);
        Assert.Equal(TransferState.Completed, await again.Start().WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(again.CompletedPath!));
    }

    [Fact]
    public async Task Pause_and_carry_on_in_the_same_job()
    {
        var server = new FakeServer(6 * 1024 * 1024, seed: 4) { ReadDelay = TimeSpan.FromMilliseconds(2) };
        var job = await StartedAsync(server);
        var run = job.Start();
        while (job.Received < 1024 * 1024 && !run.IsCompleted) await Task.Delay(10);
        await job.PauseAsync();
        server.ReadDelay = TimeSpan.Zero;
        Assert.Equal(TransferState.Completed, await job.Start().WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
    }

    [Fact]
    public async Task An_etag_change_on_resume_reports_file_changed()
    {
        var server = new FakeServer(6 * 1024 * 1024, seed: 5) { ReadDelay = TimeSpan.FromMilliseconds(2) };
        var job = await StartedAsync(server);
        ResumeState? saved = null;
        job.Checkpoint += s => saved = s;
        var run = job.Start();
        while (job.Received < 1024 * 1024 && !run.IsCompleted) await Task.Delay(10);
        await job.PauseAsync();

        server.ETag = "\"v2\"";
        var again = SegmentedDownload.FromState(saved!, RequestFor(server));
        Assert.Equal(TransferState.Failed, await again.Start().WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.True(again.FileChanged);
        Assert.Equal("the file changed on the server", again.Problem);
        Assert.False(again.CanResume);
        Assert.False(File.Exists(saved!.PartPath));
    }

    [Fact]
    public async Task Without_validators_a_changed_tail_reports_file_changed()
    {
        var server = new FakeServer(6 * 1024 * 1024, seed: 6) { ETag = null, ReadDelay = TimeSpan.FromMilliseconds(2) };
        var job = await StartedAsync(server);
        ResumeState? saved = null;
        job.Checkpoint += s => saved = s;
        var run = job.Start();
        while (job.Received < 1024 * 1024 && !run.IsCompleted) await Task.Delay(10);
        await job.PauseAsync();

        new Random(99).NextBytes(server.Data);
        var again = SegmentedDownload.FromState(saved!, RequestFor(server));
        Assert.Equal(TransferState.Failed, await again.Start().WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.True(again.FileChanged);
    }

    [Fact]
    public async Task Cancel_deletes_the_part_file()
    {
        var server = new FakeServer(6 * 1024 * 1024) { ReadDelay = TimeSpan.FromMilliseconds(2) };
        var job = await StartedAsync(server);
        var run = job.Start();
        while (job.Received == 0 && !run.IsCompleted) await Task.Delay(10);
        await job.CancelAsync();
        Assert.Equal(TransferState.Canceled, job.State);
        Assert.False(File.Exists(job.PartPath));
        Assert.False(File.Exists(job.FinalPath));
    }

    [Fact]
    public async Task A_server_that_ignores_ranges_is_refused_at_the_probe()
    {
        var server = new FakeServer(1024 * 1024) { IgnoreRanges = true };
        var result = await SegmentedDownload.ProbeAsync(RequestFor(server), 0, null);
        Assert.Null(result.Probe);
        Assert.NotNull(result.Refusal);
    }

    [Fact]
    public async Task A_size_other_than_the_browser_saw_is_refused_at_the_probe()
    {
        var server = new FakeServer(1024 * 1024);
        var result = await SegmentedDownload.ProbeAsync(RequestFor(server), 999, null);
        Assert.Null(result.Probe);
    }

    [Fact]
    public async Task The_probe_follows_redirects_and_sends_the_cookies_of_each_host()
    {
        var server = new FakeServer(1024 * 1024);
        var asked = new ConcurrentBag<string>();
        var request = new TransferRequest
        {
            Url = server.Redirect,
            Handler = server,
            Cookies = uri => { asked.Add(uri.Host); return Task.FromResult<string?>("a=1"); },
        };
        var result = await SegmentedDownload.ProbeAsync(request, server.Data.Length, null);
        using var probe = result.Probe!;
        Assert.Equal(server.Final, probe.FinalUrl);
        Assert.Equal(server.Data.Length, probe.Size);
        Assert.Equal(["cdn.test", "files.test"], asked.Order());
    }

    [Fact]
    public async Task A_speed_limit_slows_it_down()
    {
        var server = new FakeServer(3 * 1024 * 1024);
        var limiter = new RateLimiter();
        limiter.SetLimit(1024 * 1024); // 1 MB/s with a 1 s burst: about 2 s for 3 MB
        var request = RequestFor(server);
        var result = await SegmentedDownload.ProbeAsync(new TransferRequest
        {
            Url = request.Url, Handler = server, Limiter = limiter, Connections = 4,
            ProgressEvery = request.ProgressEvery, CheckpointEvery = request.CheckpointEvery,
        }, 0, null);
        var job = new SegmentedDownload(result.Probe!, Path.Combine(_folder, "slow.bin"));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(TransferState.Completed, await job.Start().WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.True(watch.Elapsed > TimeSpan.FromSeconds(1.5), $"took {watch.Elapsed}");
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
    }

    static (long From, long? To) Parse(string range)
    {
        var parts = range.Split('-');
        return (long.Parse(parts[0]), parts[1].Length > 0 ? long.Parse(parts[1]) : null);
    }

    [Fact]
    public async Task No_request_asks_for_more_than_its_share()
    {
        var server = new FakeServer(8 * 1024 * 1024) { ReadDelay = TimeSpan.FromMilliseconds(1) };
        var job = await StartedAsync(server);
        Assert.Equal(TransferState.Completed, await job.Start().WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
        // The probe asks from 0 to the end; every other request at most an eighth.
        var asked = server.RangesAsked.Select(Parse).Where(r => r.To is not null).ToList();
        Assert.True(asked.Count >= 7, $"{asked.Count} requests");
        Assert.All(asked, r => Assert.True(r.To!.Value - r.From + 1 <= server.Data.Length / 8 + 4096, $"{r.From}-{r.To}"));
    }

    [Fact]
    public async Task A_small_file_gets_fewer_connections()
    {
        var server = new FakeServer(150 * 1024);
        var job = await StartedAsync(server);
        Assert.Equal(TransferState.Completed, await job.Start().WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
        // 150 KiB is three pieces of 64 KiB at most: the probe and two more.
        Assert.InRange(server.RangesAsked.Count, 1, 3);
    }

    [Fact]
    public async Task Hung_connections_are_taken_over_long_before_they_time_out()
    {
        var server = new FakeServer(6 * 1024 * 1024, seed: 8) { ReadDelay = TimeSpan.FromMilliseconds(1), HangEvery = 3 };
        var job = await StartedAsync(server, stallTimeout: TimeSpan.FromSeconds(30));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var state = await job.Start().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(state == TransferState.Completed, job.Problem);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"took {watch.Elapsed}");
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
    }

    [Fact]
    public async Task Crawling_connections_do_not_hold_the_end_up()
    {
        var server = new FakeServer(8 * 1024 * 1024, seed: 9) { ReadDelay = TimeSpan.FromMilliseconds(1), CrawlEvery = 3 };
        var job = await StartedAsync(server, stallTimeout: TimeSpan.FromSeconds(30));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var state = await job.Start().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(state == TransferState.Completed, job.Problem);
        // One crawling connection alone would take over 10 s for its eighth.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
    }

    [Fact]
    public async Task Hangs_crawls_and_breaks_together_still_give_an_identical_file()
    {
        var server = new FakeServer(10 * 1024 * 1024 + 11, seed: 10)
        {
            ReadDelay = TimeSpan.FromMilliseconds(1), HangEvery = 5, CrawlEvery = 4, BreakChance = 0.2,
        };
        var job = await StartedAsync(server, stallTimeout: TimeSpan.FromSeconds(30));
        var state = await job.Start().WaitAsync(TimeSpan.FromSeconds(90));
        Assert.True(state == TransferState.Completed, job.Problem);
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
    }

    [Fact]
    public async Task Progress_shows_the_pieces_and_they_cover_the_file()
    {
        var server = new FakeServer(4 * 1024 * 1024, seed: 11) { ReadDelay = TimeSpan.FromMilliseconds(2) };
        var job = await StartedAsync(server);
        var seen = new ConcurrentBag<IReadOnlyList<PieceView>>();
        job.Progress += p => { if (p.Pieces is { } pieces) seen.Add(pieces); };
        Assert.Equal(TransferState.Completed, await job.Start().WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.NotEmpty(seen);
        foreach (var pieces in seen)
        {
            long at = 0;
            foreach (var piece in pieces)
            {
                Assert.Equal(at, piece.Start);
                Assert.InRange(piece.Written, piece.Start, piece.End);
                at = piece.End;
            }
            Assert.Equal(server.Data.Length, at);
        }
        Assert.Contains(seen, pieces => pieces.Count(p => p.Working) > 1);
        Assert.All(job.Pieces(), p => Assert.Equal(p.End, p.Written));
    }
}
