using System.Buffers;
using System.Diagnostics;

namespace Dungaw.Transfers;

/// A file fetched over one connection, start to end, for a server that won't
/// give it in ranges. It can't pause: stopped part way, it starts again from 0.
/// Its events come from a background thread.
public sealed class WholeDownload(TransferRequest request, string finalPath)
{
    const int BufferSize = 64 * 1024;

    readonly object _lock = new();
    CancellationTokenSource? _cancel;
    Task<TransferState>? _run;

    public string FinalPath { get; } = finalPath;
    public string PartPath => PartFile.PathFor(FinalPath);
    public string? CompletedPath { get; private set; }
    public bool IsPrivate => request.IsPrivate;
    public TransferState State { get; private set; } = TransferState.Ready;
    public string? Problem { get; private set; }
    /// 0 while the server hasn't said.
    public long Size { get; private set; }
    public long Received => Interlocked.Read(ref _received);
    long _received;

    public event Action<TransferProgress>? Progress;
    public event Action<WholeDownload>? StateChanged;

    public Task<TransferState> Start()
    {
        lock (_lock)
        {
            if (State == TransferState.Running) return _run!;
            if (State is TransferState.Completed or TransferState.Canceled) return Task.FromResult(State);
            Problem = null;
            Interlocked.Exchange(ref _received, 0);
            _cancel = new CancellationTokenSource();
            State = TransferState.Running;
            var token = _cancel.Token;
            _run = Task.Run(() => RunAsync(token));
        }
        StateChanged?.Invoke(this);
        return _run;
    }

    /// Stops and deletes what was written.
    public async Task CancelAsync()
    {
        Task? run = null;
        lock (_lock)
        {
            if (State == TransferState.Running) { _cancel!.Cancel(); run = _run; }
            else if (State is TransferState.Ready or TransferState.Failed) State = TransferState.Canceled;
            else return;
        }
        if (run is not null) { await run.ConfigureAwait(false); return; }
        StateChanged?.Invoke(this);
    }

    async Task<TransferState> RunAsync(CancellationToken cancel)
    {
        TransferState ended;
        try
        {
            ended = await FetchAsync(cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            DeletePart();
            ended = TransferState.Canceled;
        }
        catch (Exception e)
        {
            DeletePart();
            Problem = e switch
            {
                TransferProblem p => p.Message,
                IOException io => PartFile.Explain(io, PartPath).Message,
                UnauthorizedAccessException => "Dungaw can't write to " + Path.GetDirectoryName(FinalPath),
                _ => "the connection broke off",
            };
            ended = TransferState.Failed;
        }
        lock (_lock) State = ended;
        StateChanged?.Invoke(this);
        return ended;
    }

    async Task<TransferState> FetchAsync(CancellationToken cancel)
    {
        using var http = new Requester(request);
        var (response, finalUrl) = await http.FollowAsync(request.Url, 0, null, cancel).ConfigureAwait(false);
        using (response)
        {
            if (!response.IsSuccessStatusCode) throw new TransferProblem($"the server refused it ({(int)response.StatusCode})");
            var headers = response.Content.Headers;
            // A 206 from byte 0 is the whole file too.
            Size = (int)response.StatusCode == 206 && headers.ContentRange is { From: 0, Length: > 0 } range
                ? range.Length!.Value
                : headers.ContentLength ?? 0;
            if (Path.GetDirectoryName(FinalPath) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            try
            {
                await using (var file = new FileStream(PartPath, FileMode.Create, FileAccess.Write, FileShare.Read, BufferSize, useAsync: true))
                await using (var body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
                {
                    using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    long shownAt = Stopwatch.GetTimestamp();
                    while (true)
                    {
                        stall.CancelAfter(request.StallTimeout);
                        int read;
                        try { read = await body.ReadAsync(buffer.AsMemory(0, BufferSize), stall.Token).ConfigureAwait(false); }
                        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                        {
                            throw new TransferProblem("the server stopped sending");
                        }
                        if (read == 0) break;
                        await file.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                        Interlocked.Add(ref _received, read);
                        if (request.Limiter is { } limiter) await limiter.WaitAsync(read, cancel).ConfigureAwait(false);
                        if (Stopwatch.GetElapsedTime(shownAt) >= request.ProgressEvery)
                        {
                            shownAt = Stopwatch.GetTimestamp();
                            Progress?.Invoke(new TransferProgress(Received, Size, 1));
                        }
                    }
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
            if (Size > 0 && Received != Size) throw new TransferProblem("the connection broke off");
            if (Size == 0) Size = Received;
            var target = FileNames.Unique(FinalPath);
            PartFile.Rename(PartPath, target);
            PartFile.MarkFromInternet(target, request.IsPrivate ? null : finalUrl.AbsoluteUri, request.IsPrivate ? null : request.Referrer);
            CompletedPath = target;
            Progress?.Invoke(new TransferProgress(Received, Size, 0));
            return TransferState.Completed;
        }
    }

    void DeletePart()
    {
        try { File.Delete(PartPath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
