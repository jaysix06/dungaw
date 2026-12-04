using Microsoft.UI.Dispatching;
using Microsoft.Web.WebView2.Core;
using Dungaw.Store;
using Dungaw.Transfers;

namespace Dungaw.Tabs;

/// Downloads Dungaw fetches itself, over several connections (Settings ›
/// Downloads › Faster downloads): taking them over from the page engine, and
/// pausing, resuming and saving them.
public sealed partial class Downloads
{
    readonly RateLimiter _limiter = new();
    Func<DownloadPrefs>? _prefs;
    DispatcherQueue? _dispatcher;
    Func<string, Uri, Task<string?>>? _cookies;

    /// prefs: Settings › Downloads as it is now. cookies: a profile's Cookie header
    /// for an address, asked on the window's thread.
    public void Initialize(Func<DownloadPrefs> prefs, DispatcherQueue dispatcher, Func<string, Uri, Task<string?>> cookies)
    {
        _prefs = prefs;
        _dispatcher = dispatcher;
        _cookies = cookies;
        ApplySettings();
    }

    /// The speed limit changed in Settings: downloads already running keep to the new one at once.
    public void ApplySettings()
    {
        if (_prefs is not null) _limiter.SetLimit(_prefs().LimitBytesPerSecond);
    }

    static bool IsOwn(DownloadItem item) => item.Job is not null || item.Resume is not null || item.Whole is not null;

    TransferRequest RequestFor(Uri url, bool isPrivate, string? profile, string? referrer, string? userAgent) => new()
    {
        Url = url,
        Referrer = referrer is { Length: > 0 } && referrer.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? referrer : null,
        UserAgent = userAgent,
        Cookies = CookiesIn(profile),
        Connections = _prefs?.Invoke().ConnectionsNow ?? 8,
        Limiter = _limiter,
        IsPrivate = isPrivate,
    };

    /// "Download using Dungaw": what the server says about the file, with the page's cookies.
    public Task<RemoteFile> InspectAsync(DownloadAsk ask, CancellationToken cancel = default)
    {
        if (!Uri.TryCreate(ask.Url, UriKind.Absolute, out var url)) throw new TransferProblem("that isn't an address Dungaw can fetch");
        return RemoteFile.InspectAsync(RequestFor(url, ask.Tab.IsPrivate, ask.Tab.ProfileName, ask.Referrer, ask.UserAgent), cancel);
    }

    /// "Download using Dungaw", once a place is chosen: fetched here, over several
    /// connections if the server gives ranges, else over one. Its row shows at once.
    public async Task<DownloadItem?> StartAsync(DownloadAsk ask, string path)
    {
        if (!Uri.TryCreate(ask.Url, UriKind.Absolute, out var url)) return null;
        var item = new DownloadItem
        {
            Url = ask.Url,
            Path = path,
            Started = DateTime.UtcNow,
            IsPrivate = ask.Tab.IsPrivate,
            Profile = ask.Tab.ProfileName,
            Total = ask.Size,
            Starting = true,
        };
        Items.Insert(0, item);
        ActivityChanged?.Invoke();
        var request = RequestFor(url, ask.Tab.IsPrivate, ask.Tab.ProfileName, ask.Referrer, ask.UserAgent);
        ProbeResult result;
        try { result = await SegmentedDownload.ProbeAsync(request, 0, null); }
        catch (Exception ex) { result = new ProbeResult(null, ex.Message); }
        if (result.Probe is { } probe)
        {
            var job = new SegmentedDownload(probe, path);
            item.Total = probe.Size;
            Attach(item, job);
            item.Pieces = job.Pieces();
            item.Starting = false;
            _ = job.Start();
            App.Debug($"download using Dungaw: {probe.Size:N0} bytes in ranges, from {probe.FinalUrl.Host}");
        }
        else
        {
            App.Debug($"download using Dungaw, one connection: {result.Refusal}");
            var whole = new WholeDownload(request, path);
            AttachWhole(item, whole);
            item.Starting = false;
            _ = whole.Start();
        }
        ActivityChanged?.Invoke();
        return item;
    }

    void AttachWhole(DownloadItem item, WholeDownload whole)
    {
        item.Whole = whole;
        whole.Progress += p => OnUi(() =>
        {
            if (p.Size > 0) item.Total = p.Size;
            item.Received = p.Received;
        });
        whole.StateChanged += _ => OnUi(() => OnWholeChanged(item, whole));
    }

    void OnWholeChanged(DownloadItem item, WholeDownload whole)
    {
        var state = whole.State;
        item.Problem = state == TransferState.Failed ? whole.Problem : null;
        if (state == TransferState.Completed && whole.CompletedPath is { } path)
        {
            item.Path = path;
            item.Notify(nameof(DownloadItem.FileName));
            if (whole.Size > 0) item.Total = whole.Size;
            item.Received = item.Total;
        }
        item.State = state switch
        {
            TransferState.Running => DownloadState.InProgress,
            TransferState.Completed => DownloadState.Completed,
            TransferState.Canceled => DownloadState.Canceled,
            _ => DownloadState.Interrupted,
        };
        if (state == TransferState.Completed) item.LoadIconAsync();
        if (state != TransferState.Running) Save();
        if (state == TransferState.Completed) Finished?.Invoke(item);
        ActivityChanged?.Invoke();
    }

    /// Whether to ask the server before letting the page engine have it.
    public bool MayTakeOver(CoreWebView2DownloadOperation op) =>
        _prefs is not null && TakeoverRules.MayTry(_prefs(), op.Uri, Math.Max(0, op.TotalBytesToReceive));

    /// From a page's DownloadStarting, with its deferral held: asks the server for
    /// the file in ranges, and if it agrees, cancels the engine's download and
    /// fetches it here. Its row shows at once, "Starting…", while the server is
    /// asked. Not taken: the engine has it, and carries on in that row (Track).
    public async Task<(bool Taken, DownloadItem? Shown)> TryTakeOverAsync(CoreWebView2DownloadStartingEventArgs e,
        bool isPrivate, string profile, string? referrer, string? userAgent)
    {
        if (_prefs is null || !Uri.TryCreate(e.DownloadOperation.Uri, UriKind.Absolute, out var url)) return (false, null);
        var op = e.DownloadOperation;
        var prefs = _prefs();
        var item = new DownloadItem
        {
            Url = op.Uri,
            Path = e.ResultFilePath,
            Started = DateTime.UtcNow,
            IsPrivate = isPrivate,
            Profile = profile,
            Total = Math.Max(0, op.TotalBytesToReceive),
            Starting = true,
        };
        Items.Insert(0, item);
        ActivityChanged?.Invoke();
        var request = new TransferRequest
        {
            Url = url,
            Referrer = referrer is { Length: > 0 } && referrer.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? referrer : null,
            UserAgent = userAgent,
            Cookies = CookiesIn(profile),
            Connections = prefs.ConnectionsNow,
            Limiter = _limiter,
            IsPrivate = isPrivate,
        };
        ProbeResult result;
        // Whatever goes wrong, the row is handed back for the engine to carry on in.
        try { result = await SegmentedDownload.ProbeAsync(request, Math.Max(0, op.TotalBytesToReceive), op.MimeType); }
        catch (Exception ex) { result = new ProbeResult(null, ex.Message); }
        if (result.Probe is not { } probe)
        {
            App.Debug($"download left to the engine: {result.Refusal}");
            return (false, item);
        }
        if (!TakeoverRules.MayKeep(prefs, probe.Size))
        {
            probe.Dispose();
            return (false, item);
        }
        e.Cancel = true;
        var job = new SegmentedDownload(probe, e.ResultFilePath);
        item.Total = probe.Size;
        Attach(item, job);
        item.Pieces = job.Pieces();
        item.Starting = false;
        _ = job.Start();
        ActivityChanged?.Invoke();
        App.Debug($"download taken over: {probe.Size:N0} bytes, {prefs.ConnectionsNow} connections, from {probe.FinalUrl.Host}");
        return (true, item);
    }

    /// A saved download of Dungaw's own whose part file is still there comes back paused.
    static DownloadItem? LoadedItem(DownloadRecord r)
    {
        if (r.Resume is not { } resume || r.State is DownloadState.Completed or DownloadState.Canceled) return null;
        if (!PartFile.IsIntact(resume.PartPath, resume.Size)) return null;
        return new DownloadItem
        {
            Url = r.Url, Path = r.Path, Started = r.Started, Profile = r.Profile, Resume = resume,
            Total = resume.Size, Received = resume.Written,
            State = DownloadState.Paused,
            Pieces = PieceView.From(resume.Segments),
        };
    }

    Func<Uri, Task<string?>> CookiesIn(string? profile) => uri =>
    {
        if (profile is null || _cookies is not { } cookies || _dispatcher is not { } dispatcher) return Task.FromResult<string?>(null);
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!dispatcher.TryEnqueue(async () =>
            {
                try { answer.TrySetResult(await cookies(profile, uri)); }
                catch (Exception) { answer.TrySetResult(null); }
            }))
            answer.TrySetResult(null);
        return answer.Task;
    };

    void Attach(DownloadItem item, SegmentedDownload job)
    {
        item.Job = job;
        job.Progress += p => OnUi(() =>
        {
            item.Received = p.Received;
            item.Connections = item.IsRunning ? p.Connections : 0;
            item.Pieces = p.Pieces;
        });
        job.Checkpoint += state => OnUi(() =>
        {
            item.Resume = state;
            if (!item.IsPrivate) Save();
        });
        job.StateChanged += _ => OnUi(() => OnJobChanged(item, job));
    }

    void OnUi(Action action)
    {
        // Gone only as the window closes; Shutdown saves what's left by then.
        if (_dispatcher is null) action();
        else _dispatcher.TryEnqueue(() => action());
    }

    void OnJobChanged(DownloadItem item, SegmentedDownload job)
    {
        if (item.Job != job) return;
        var state = job.State;
        item.Problem = state == TransferState.Failed ? job.Problem : null;
        if (state != TransferState.Running) item.Connections = 0;
        if (state == TransferState.Completed && job.CompletedPath is { } path)
        {
            item.Path = path;
            item.Notify(nameof(DownloadItem.FileName));
            item.Received = item.Total;
        }
        if (state is TransferState.Completed or TransferState.Canceled || job.FileChanged)
        {
            item.Resume = null;
            item.Pieces = null;
        }
        item.State = state switch
        {
            TransferState.Running => DownloadState.InProgress,
            TransferState.Ready or TransferState.Paused => DownloadState.Paused,
            TransferState.Completed => DownloadState.Completed,
            TransferState.Canceled => DownloadState.Canceled,
            _ => DownloadState.Interrupted,
        };
        if (state == TransferState.Completed) item.LoadIconAsync();
        if (state != TransferState.Running) Save();
        if (state == TransferState.Completed) Finished?.Invoke(item);
        ActivityChanged?.Invoke();
    }

    /// The job for a download saved last time, made when it's first carried on.
    SegmentedDownload? JobFor(DownloadItem item)
    {
        if (item.Job is { } job) return job;
        if (item.Resume is not { } resume || _prefs is null
            || !Uri.TryCreate(resume.OriginalUrl, UriKind.Absolute, out var url)) return null;
        try
        {
            job = SegmentedDownload.FromState(resume, new TransferRequest
            {
                Url = url,
                Referrer = resume.Referrer,
                UserAgent = resume.UserAgent,
                Cookies = CookiesIn(item.Profile),
                Connections = _prefs().ConnectionsNow,
                Limiter = _limiter,
                IsPrivate = item.IsPrivate,
            });
        }
        catch (ArgumentException) { item.Resume = null; return null; }
        Attach(item, job);
        return job;
    }

    void ToggleOwn(DownloadItem item)
    {
        if (item.Whole is not null) return; // one connection: no pause
        if (item.State == DownloadState.InProgress)
        {
            item.State = DownloadState.Paused;
            if (item.Job is { } running) _ = running.PauseAsync();
        }
        else if (item.State == DownloadState.Paused && JobFor(item) is { CanResume: true } job)
        {
            item.State = DownloadState.InProgress;
            _ = job.Start();
        }
    }

    void CancelOwn(DownloadItem item)
    {
        if (item.Whole is { } whole) { _ = whole.CancelAsync(); return; }
        if (item.Job is { } job) { _ = job.CancelAsync(); return; }
        // Paused since last time, with no job yet: only its part file to remove.
        if (item.Resume is { } resume)
            try { File.Delete(resume.PartPath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        item.Resume = null;
        item.State = DownloadState.Canceled;
        Save();
        ActivityChanged?.Invoke();
    }

    bool TryResumeOwn(DownloadItem item)
    {
        // One connection: it starts again from the beginning.
        if (item.Whole is { State: TransferState.Failed } whole)
        {
            item.Problem = null;
            item.Received = 0;
            item.State = DownloadState.InProgress;
            _ = whole.Start();
            return true;
        }
        if (item.Whole is not null) return false;
        if (item.State == DownloadState.Canceled || JobFor(item) is not { CanResume: true } job) return false;
        item.Problem = null;
        item.State = DownloadState.InProgress;
        _ = job.Start();
        return true;
    }

    /// As Dungaw closes: every download of its own is paused and saved, to carry
    /// on next time; a private one is cancelled and its part file deleted.
    public void Shutdown()
    {
        var stopping = new List<Task>();
        var running = Items.Where(i => i.Job is { State: TransferState.Running }).ToList();
        foreach (var item in running)
            stopping.Add(item.IsPrivate ? item.Job!.CancelAsync() : item.Job!.PauseAsync());
        foreach (var item in Items.Where(i => i.IsPrivate && i.Job is { State: TransferState.Paused or TransferState.Failed or TransferState.Ready }))
            stopping.Add(item.Job!.CancelAsync());
        // One connection can't carry on later: it stops, and its part file goes.
        foreach (var item in Items.Where(i => i.Whole is { State: TransferState.Running }))
            stopping.Add(item.Whole!.CancelAsync());
        // A connection waiting on this thread for cookies can't finish while it
        // waits here, so not for long.
        try { Task.WhenAll(stopping).Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { }
        foreach (var item in running.Where(i => !i.IsPrivate))
        {
            item.Resume = item.Job!.Snapshot();
            item.State = DownloadState.Paused;
        }
        Save();
    }
}
