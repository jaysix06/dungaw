using Dungaw.Transfers;
using Velopack.Sources;

namespace Dungaw.Updates;

/// Fetches an update's package over several connections, as Settings › Downloads
/// › Faster downloads fetches a file: GitHub sends each connection only so fast
/// (a 5 MB update took two minutes over one, 13 seconds over eight). Asking
/// GitHub what's new, and any server that won't send a file in ranges, stay with
/// Velopack's own downloader. Velopack checks the package's hash afterwards, as
/// it does for its own.
sealed class FastUpdateDownloader : IFileDownloader
{
    const int Connections = 8;
    readonly HttpClientFileDownloader _plain = new();

    public async Task DownloadFile(string url, string targetFile, Action<int> progress,
        IDictionary<string, string>? headers = null, double timeout = 30, CancellationToken cancelToken = default)
    {
        // Asked with a sign-in or headers of its own (a private feed): Velopack's way.
        // Accept (it asks for octet-stream) and User-Agent don't change the file.
        bool plainAsk = headers is null || headers.Keys.All(k =>
            k.Equals("Accept", StringComparison.OrdinalIgnoreCase) || k.Equals("User-Agent", StringComparison.OrdinalIgnoreCase));
        if (!plainAsk || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            await _plain.DownloadFile(url, targetFile, progress, headers, timeout, cancelToken);
            return;
        }
        if (await TryRangesAsync(uri, targetFile, progress, cancelToken)) return;
        await _plain.DownloadFile(url, targetFile, progress, headers, timeout, cancelToken);
    }

    /// Over several connections; false when the server won't send ranges, or it
    /// failed part way (then started again over one).
    static async Task<bool> TryRangesAsync(Uri url, string targetFile, Action<int> progress, CancellationToken cancel)
    {
        var request = new TransferRequest
        {
            Url = url,
            UserAgent = $"{AppInfo.Name}/{AppInfo.Version}",
            Connections = Connections,
            // Nothing about where it came from is written beside the package.
            IsPrivate = true,
        };
        var probe = (await SegmentedDownload.ProbeAsync(request, 0, null, cancel)).Probe;
        if (probe is null) return false;

        // Velopack's target is overwritten, never given another name beside it.
        File.Delete(targetFile);
        var job = new SegmentedDownload(probe, targetFile);
        long size = Math.Max(1, probe.Size);
        int shown = -1;
        job.Progress += p =>
        {
            int percent = (int)Math.Clamp(p.Received * 100 / size, 0, 100);
            if (percent == shown) return;
            shown = percent;
            progress(percent);
        };
        TransferState state;
        using (cancel.Register(() => _ = job.CancelAsync()))
            state = await job.Start().ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        if (state != TransferState.Completed || job.CompletedPath is not { } done)
        {
            App.Debug($"update download over ranges stopped ({job.Problem}); once more over one connection");
            _ = job.CancelAsync();
            return false;
        }
        if (!string.Equals(done, targetFile, StringComparison.OrdinalIgnoreCase)) File.Move(done, targetFile, overwrite: true);
        // The package isn't run from where it lands, only unpacked: no Mark of the Web on it.
        try { File.Delete(targetFile + ":Zone.Identifier"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { }
        progress(100);
        return true;
    }

    public Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers = null, double timeout = 30) =>
        _plain.DownloadBytes(url, headers, timeout);

    public Task<string> DownloadString(string url, IDictionary<string, string>? headers = null, double timeout = 30) =>
        _plain.DownloadString(url, headers, timeout);
}
