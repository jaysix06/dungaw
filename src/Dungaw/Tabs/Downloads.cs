using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Dungaw.Store;

namespace Dungaw.Tabs;

public enum DownloadState { InProgress, Completed, Interrupted, Canceled, Paused }  // Canceled: the saved name, kept as is.

/// What's kept about a finished download in downloads.json.
public sealed class DownloadRecord
{
    public string Url { get; set; } = "";
    public string Path { get; set; } = "";
    public long Total { get; set; }
    public DateTime Started { get; set; }
    public DownloadState State { get; set; }
    /// The profile it was fetched in, for its cookies when it carries on.
    public string? Profile { get; set; }
    /// A download Dungaw fetches itself: where it got to, to carry on after a restart.
    public Dungaw.Transfers.ResumeState? Resume { get; set; }
}

/// One download, live while it runs, then a record.
public sealed partial class DownloadItem : Observable
{
    internal CoreWebView2DownloadOperation? Operation { get; set; }
    /// Set when Dungaw fetches it itself (FastDownloads.cs); Operation is then null.
    internal Dungaw.Transfers.SegmentedDownload? Job { get; set; }
    /// Set when Dungaw fetches it itself over one connection (a server without
    /// ranges): it can't pause, and doesn't carry on after a restart.
    internal Dungaw.Transfers.WholeDownload? Whole { get; set; }
    /// Where Dungaw's own fetch got to, saved to carry on after a restart.
    internal Dungaw.Transfers.ResumeState? Resume { get; set; }
    /// The profile it was fetched in, for its cookies.
    public string? Profile { get; init; }
    public string Url { get; init; } = "";
    public string Path { get; set; } = "";
    public DateTime Started { get; init; }
    public bool IsPrivate { get; init; }

    public string FileName => System.IO.Path.GetFileName(Path);

    long _received, _total;
    public long Received
    {
        get => _received;
        set
        {
            if (!Set(ref _received, value)) return;
            Sample(value);
            Notify(nameof(Status), nameof(Progress));
        }
    }
    public long Total
    {
        get => _total;
        set { if (Set(ref _total, value)) Notify(nameof(Status), nameof(Progress), nameof(HasTotal), nameof(IsIndeterminate), nameof(HasPieces), nameof(ShowsBar)); }
    }

    DownloadState _state;
    public DownloadState State
    {
        get => _state;
        set
        {
            bool wasActive = IsActive;
            if (!Set(ref _state, value)) return;
            if (value != DownloadState.InProgress) { _speed = 0; _sampleAt = null; }
            // Just finished here (not a record read back as it was): its own icon,
            // or the picture it is, in place of its kind's.
            if (wasActive && value == DownloadState.Completed && (Operation ?? Job ?? (object?)Whole) is not null)
                LoadIconAsync();
            Notify(nameof(Status), nameof(IsActive), nameof(IsRunning), nameof(IsPaused), nameof(IsDone), nameof(CanOpen),
                nameof(CanRetry), nameof(CanCancel), nameof(CanPause), nameof(PauseGlyph), nameof(PauseTip),
                nameof(ShowsBar), nameof(IsIndeterminate), nameof(HasPieces));
        }
    }

    /// Not finished yet: running or paused.
    public bool IsActive => State is DownloadState.InProgress or DownloadState.Paused;
    public bool IsRunning => State == DownloadState.InProgress;
    public bool IsPaused => State == DownloadState.Paused;
    public bool IsDone => !IsActive;
    public string PauseGlyph => IsPaused ? "" : ""; // play : pause
    public string PauseTip => IsPaused ? "Resume" : "Pause";
    public bool CanCancel => IsActive && !Starting;
    public bool CanPause => IsActive && !Starting && Whole is null;
    public bool CanOpen => State == DownloadState.Completed && IsThere;

    bool _there = true, _looking;
    long _lookedAt = long.MinValue / 2;

    /// Whether the file is still where it was saved. Asked while the list is drawn,
    /// so a file on a network drive is looked for off the UI thread: a drive that has
    /// gone takes seconds to say so. It counts as there until that's known.
    bool IsThere
    {
        get
        {
            if (!IsOnNetwork(Path)) return File.Exists(Path);
            LookForFile();
            return _there;
        }
    }

    async void LookForFile()
    {
        if (_looking || Environment.TickCount64 - _lookedAt < 5000) return;
        _looking = true;
        var path = Path;
        bool there = await Task.Run(() => File.Exists(path));
        _looking = false;
        _lookedAt = Environment.TickCount64;
        if (there == _there || App.WindowGone) return;
        _there = there;
        Notify(nameof(Status), nameof(CanOpen));
    }

    static bool IsOnNetwork(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        try { return path.Length > 2 && path[1] == ':' && new DriveInfo(path[..1]).DriveType == DriveType.Network; }
        catch (Exception e) when (e is ArgumentException or IOException) { return false; }
    }
    public bool CanRetry => State is DownloadState.Interrupted or DownloadState.Canceled;
    public bool HasTotal => Total > 0;

    bool _starting;
    /// Shown the moment it was clicked, while Dungaw asks the server whether it
    /// can fetch the file itself; the engine or Dungaw then carries on in this row.
    public bool Starting
    {
        get => _starting;
        set
        {
            if (Set(ref _starting, value))
                Notify(nameof(Status), nameof(IsIndeterminate), nameof(CanCancel), nameof(CanPause), nameof(ShowsBar));
        }
    }

    IReadOnlyList<Dungaw.Transfers.PieceView>? _pieces;
    /// Dungaw's own fetch: each connection's piece and how far it got, for the piece map.
    public IReadOnlyList<Dungaw.Transfers.PieceView>? Pieces
    {
        get => _pieces;
        set
        {
            bool had = HasPieces;
            _pieces = value;
            Notify(nameof(Pieces));
            if (had != HasPieces) Notify(nameof(HasPieces), nameof(ShowsBar));
        }
    }
    /// The piece map shows instead of the plain bar.
    public bool HasPieces => _pieces is { Count: > 0 } && Total > 0;
    public bool ShowsBar => IsActive && !HasPieces;
    public bool IsIndeterminate => IsRunning && (Starting || !HasTotal);

    int _connections;
    /// Connections open for it right now (Dungaw's own fetch only).
    public int Connections { get => _connections; set { if (Set(ref _connections, value)) Notify(nameof(Status)); } }

    string? _problem;
    /// Why it stopped, in a few plain words ("not enough space on D:").
    public string? Problem { get => _problem; set { if (Set(ref _problem, value)) Notify(nameof(Status)); } }
    public double Progress => Total > 0 ? Math.Min(100, Received * 100.0 / Total) : 0;

    public string Status => State switch
    {
        DownloadState.InProgress when Starting => "Starting…",
        DownloadState.InProgress => (Total > 0 ? $"{Size(Received)} of {Size(Total)}" : Size(Received) + " so far")
                                    + Pace() + (Connections > 0 ? " · " + Words.Count(Connections, "connection") : ""),
        DownloadState.Paused => "Paused · " + (Total > 0 ? $"{Size(Received)} of {Size(Total)}" : Size(Received)),
        DownloadState.Completed => (Total > 0 ? Size(Total) + " · " : "") + Site +
                                   (IsThere ? " · " + Words.Ago(Started, DateTime.UtcNow) : " · deleted"),
        DownloadState.Canceled => "Cancelled · " + Site,
        _ => (Problem is { Length: > 0 } p ? char.ToUpperInvariant(p[0]) + p[1..] : "Stopped before finishing") + " · " + Site,
    };

    string Site => Domains.WithoutWww(Domains.HostOf(Url));

    // How fast it's coming: bytes a second, smoothed so the number doesn't jitter.
    double _speed;
    DateTime? _sampleAt;
    long _sampleBytes;

    void Sample(long bytes)
    {
        var now = DateTime.UtcNow;
        if (_sampleAt is not { } then) { _sampleAt = now; _sampleBytes = bytes; return; }
        double seconds = (now - then).TotalSeconds;
        if (seconds < 0.5) return;
        double rate = Math.Max(0, bytes - _sampleBytes) / seconds;
        _speed = _speed <= 0 ? rate : _speed * 0.7 + rate * 0.3;
        _sampleAt = now;
        _sampleBytes = bytes;
    }

    /// " · 3.2 MB/s · 20 s left", once there's a speed to tell.
    string Pace() => (SpeedText(), LeftText()) switch
    {
        ({ Length: > 0 } speed, { Length: > 0 } left) => $" · {speed} · {left}",
        ({ Length: > 0 } speed, _) => " · " + speed,
        _ => "",
    };

    string SpeedText() => _speed < 1 ? "" : Size((long)_speed) + "/s";

    string LeftText()
    {
        if (_speed < 1 || Total <= Received) return "";
        var left = TimeSpan.FromSeconds((Total - Received) / _speed);
        return left.TotalSeconds < 60 ? $"{Math.Max(1, (int)left.TotalSeconds)} s left"
            : left.TotalMinutes < 60 ? $"{(int)left.TotalMinutes} min left"
            : $"{(int)left.TotalHours} h {left.Minutes} min left";
    }

    /// The short line the sidebar's card shows: "38% · 10.4 MB/s · 7 min left".
    public string Brief => State switch
    {
        DownloadState.InProgress when Starting => "Starting…",
        DownloadState.InProgress => string.Join(" · ", new[] { Done(), SpeedText(), LeftText() }.Where(t => t.Length > 0)),
        DownloadState.Paused => "Paused · " + Done(),
        DownloadState.Completed => "Downloaded · " + Size(Total > 0 ? Total : Received),
        DownloadState.Canceled => "Cancelled",
        _ => Problem is { Length: > 0 } p ? char.ToUpperInvariant(p[0]) + p[1..] : "Stopped before finishing",
    };

    // How much is done: a percentage (never 100 before it is), or the bytes when the size isn't known.
    string Done() => Total > 0 ? $"{Math.Floor(Progress):0}%" : Size(Received);

    /// What kind of file it is, for its tile when Windows has no icon for it.
    public string KindGlyph => System.IO.Path.GetExtension(Path).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".svg" or ".avif" or ".heic" => "",
        ".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" => "",
        ".mp3" or ".wav" or ".flac" or ".m4a" or ".ogg" or ".opus" => "",
        ".zip" or ".7z" or ".rar" or ".tar" or ".gz" => "",
        _ => "",
    };

    static readonly HashSet<string> PictureTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".avif", ".heic", ".jfif", ".tif", ".tiff", ".ico",
    };

    /// A picture: once it's on disk, its tile shows the picture itself.
    public bool IsPicture => PictureTypes.Contains(System.IO.Path.GetExtension(Path));

    Microsoft.UI.Xaml.Media.ImageSource? _icon;
    bool _iconIsPicture, _ownIcon, _ownAsked, _typeAsked;

    /// Windows' picture for the file, once read (LoadIconAsync): while it's on its
    /// way, the icon of its kind; then its own icon, or the picture it is.
    public Microsoft.UI.Xaml.Media.ImageSource? FileIcon
    {
        get => _icon;
        private set { if (Set(ref _icon, value)) Notify(nameof(HasFileIcon), nameof(ShowKindGlyph), nameof(ShowsPicture), nameof(ShowsIcon)); }
    }
    public bool HasFileIcon => _icon is not null;
    public bool ShowKindGlyph => _icon is null;
    /// The tile shows the picture itself, filling it.
    public bool ShowsPicture => _icon is not null && _iconIsPicture;
    /// The tile shows an icon, smaller, in its middle.
    public bool ShowsIcon => _icon is not null && !_iconIsPicture;

    /// Reads Windows' picture for the file: its kind's icon while it's on its way,
    /// its own icon (or the picture itself) once it's finished and on disk.
    public async void LoadIconAsync()
    {
        if (State == DownloadState.Completed && IsThere)
        {
            if (_ownIcon || _ownAsked) return;
            _ownAsked = true;
            bool picture = IsPicture;
            if (await FileIcons.OwnAsync(Path, picture) is { } own)
            {
                _ownIcon = true;
                _iconIsPicture = picture;
                FileIcon = own;
                return;
            }
        }
        if (_icon is not null || _typeAsked) return;
        _typeAsked = true;
        if (await FileIcons.ForTypeAsync(System.IO.Path.GetExtension(Path)) is { } type && !_ownIcon)
        {
            _iconIsPicture = false;
            FileIcon = type;
        }
    }

    internal static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.0} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.00} GB",
    };

    public DownloadRecord ToRecord() =>
        new() { Url = Url, Path = Path, Total = Total, Started = Started, State = State, Profile = Profile,
                Resume = State is DownloadState.Completed or DownloadState.Canceled ? null : Resume };

}

/// Every download, newest first: Dungaw's own list in place of Edge's pop-up.
public sealed partial class Downloads
{
    public const int Kept = 100;
    static readonly string FilePath = AppInfo.PathFor("downloads.json");

    public ObservableCollection<DownloadItem> Items { get; } = [];

    /// Raised when a download starts, finishes or stops, for the sidebar's indicator.
    public event Action? ActivityChanged;
    /// A finished download, to say so.
    public event Action<DownloadItem>? Finished;

    public int ActiveCount => Items.Count(i => i.IsActive);
    /// Downloading right now (not paused).
    public int RunningCount => Items.Count(i => i.IsRunning);

    public void Load()
    {
        foreach (var r in JsonStore.Load(FilePath, DownloadsJson.Default.ListDownloadRecord).Take(Kept))
            Items.Add(LoadedItem(r) ?? new DownloadItem
            {
                Url = r.Url, Path = r.Path, Started = r.Started, Profile = r.Profile,
                Total = r.Total, Received = r.Total,
                State = r.State is DownloadState.InProgress or DownloadState.Paused ? DownloadState.Interrupted : r.State,
            });
    }

    internal void Save()
    {
        try { JsonStore.Save(FilePath, Items.Where(i => !i.IsPrivate).Take(Kept).Select(i => i.ToRecord()).ToList(), DownloadsJson.Default.ListDownloadRecord); }
        // Held by a virus scanner, say: the next save has it all.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// From a page's DownloadStarting: keep it here instead of Edge's pop-up.
    /// shown: the row already up for it while Dungaw asked the server, which the
    /// engine's download now carries on in.
    public void Track(CoreWebView2DownloadStartingEventArgs e, bool isPrivate, DownloadItem? shown = null)
    {
        e.Handled = true;
        var op = e.DownloadOperation;
        var item = shown ?? new DownloadItem
        {
            Url = op.Uri,
            Started = DateTime.UtcNow,
            IsPrivate = isPrivate,
        };
        item.Operation = op;
        item.Path = e.ResultFilePath;
        // 0 or less when the server doesn't say how big it is.
        item.Total = Math.Max(0, op.TotalBytesToReceive);
        item.Starting = false;
        if (shown is null) Items.Insert(0, item);
        op.BytesReceivedChanged += (_, _) =>
        {
            item.Received = op.BytesReceived;
            if (item.Total > 0 && item.Received >= item.Total && _watchingEnd.Add(item)) _ = WatchEndAsync(item, op);
        };
        op.StateChanged += (_, _) => OnStateChanged(item, op);
        ActivityChanged?.Invoke();
    }

    /// Engine downloads with every byte in, watched for their end (WatchEndAsync).
    readonly HashSet<DownloadItem> _watchingEnd = [];

    /// The engine has every byte, yet sometimes never says it finished: an .exe
    /// sat in the folder under its own name while its row stayed at 100%. So once
    /// every byte is in, its state is read again each second, and a file already
    /// under its own name, at its full size, counts as finished. (The engine
    /// writes to a .crdownload and gives the file its name only at the end.)
    async Task WatchEndAsync(DownloadItem item, CoreWebView2DownloadOperation op)
    {
        try
        {
            for (int second = 1; second <= 600; second++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
                if (!item.IsActive || item.Operation != op) return;
                CoreWebView2DownloadState state;
                string path;
                long received;
                try { (state, path, received) = (op.State, op.ResultFilePath, op.BytesReceived); }
                catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ObjectDisposedException
                                              or InvalidOperationException) { return; }
                // It ended, and the event for it never came.
                if (state != CoreWebView2DownloadState.InProgress) { OnStateChanged(item, op); return; }
                // Started over from nothing: watched again once every byte is back.
                if (received < item.Total) return;
                if (item.State == DownloadState.InProgress && second >= 2 && IsWholeFile(path, item.Total, item.Started))
                {
                    App.Debug($"download finished on disk without the engine saying so: {System.IO.Path.GetFileName(path)}");
                    OnStateChanged(item, op, onDisk: true);
                    return;
                }
            }
        }
        finally { _watchingEnd.Remove(item); }
    }

    /// The finished file itself: under its own name, at its full size, written
    /// since the download began.
    static bool IsWholeFile(string path, long total, DateTime startedUtc)
    {
        try
        {
            if (path.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase)) return false;
            var file = new FileInfo(path);
            return file.Exists && file.Length == total && file.LastWriteTimeUtc >= startedUtc.AddMinutes(-1);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// onDisk: the engine never said, but the finished file is there.
    void OnStateChanged(DownloadItem item, CoreWebView2DownloadOperation op, bool onDisk = false)
    {
        var was = item.State;
        item.Path = op.ResultFilePath;
        item.Notify(nameof(DownloadItem.FileName));
        if (op.TotalBytesToReceive > 0) item.Total = op.TotalBytesToReceive;
        item.Received = onDisk ? item.Total : op.BytesReceived;
        item.State = onDisk ? DownloadState.Completed : op.State switch
        {
            CoreWebView2DownloadState.Completed => DownloadState.Completed,
            CoreWebView2DownloadState.InProgress => DownloadState.InProgress,
            _ when item.State == DownloadState.Paused && IsPaused(op) => DownloadState.Paused,
            _ => op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled
                ? DownloadState.Canceled : DownloadState.Interrupted,
        };
        // Already counted as finished, and the engine says so after all: told once.
        if (item.State == was && !item.IsActive) return;
        if (item.State == DownloadState.Completed) item.LoadIconAsync();
        if (!item.IsActive)
        {
            Save();
            if (item.State == DownloadState.Completed) Finished?.Invoke(item);
        }
        ActivityChanged?.Invoke();
    }

    /// The page engine stopped, and what it was downloading with it, without a word
    /// about them: they'd say they were still coming for good.
    public void EngineStopped()
    {
        var lost = Items.Where(i => i.IsActive && i.Operation is not null && !IsOwn(i)).ToList();
        foreach (var item in lost)
        {
            item.Operation = null;
            item.State = DownloadState.Interrupted;
        }
        if (lost.Count == 0) return;
        Save();
        ActivityChanged?.Invoke();
    }

    public void Cancel(DownloadItem item)
    {
        if (IsOwn(item)) { CancelOwn(item); return; }
        try { item.Operation?.Cancel(); }
        catch (System.Runtime.InteropServices.COMException)
        {
            // The engine won't cancel one it already gave up on (its connection died,
            // 0x8007139F): it's stopped either way, so it's shown and kept as stopped.
            if (!item.IsActive) return;
            item.State = DownloadState.Canceled;
            Save();
            ActivityChanged?.Invoke();
        }
    }

    /// A pause the engine can resume from (it reports a paused download as interrupted).
    public static bool IsPaused(CoreWebView2DownloadOperation op) =>
        op.State == CoreWebView2DownloadState.Interrupted && op.CanResume
        && op.InterruptReason is CoreWebView2DownloadInterruptReason.UserPaused or CoreWebView2DownloadInterruptReason.UserCanceled;

    /// Pauses a running download, or carries on with a paused one.
    public void TogglePause(DownloadItem item)
    {
        if (IsOwn(item)) { ToggleOwn(item); return; }
        if (item.Operation is not { } op) return;
        try
        {
            if (item.State == DownloadState.InProgress) { item.State = DownloadState.Paused; op.Pause(); }
            else if (item.State == DownloadState.Paused && op.CanResume) { op.Resume(); item.State = DownloadState.InProgress; }
        }
        catch (Exception) { /* finished or gone meanwhile: its StateChanged says so */ }
    }

    /// Moves the file to the Recycle Bin and takes it off the list.
    public void DeleteFile(DownloadItem item)
    {
        if (item.IsActive) return;
        try
        {
            if (File.Exists(item.Path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(item.Path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception) { return; }
        Remove(item);
    }

    /// Resumes where it stopped if the server allows it; false means start again.
    public bool TryResume(DownloadItem item)
    {
        if (IsOwn(item)) return TryResumeOwn(item);
        if (item.Operation is not { CanResume: true } op) return false;
        // Refused after all: started again instead.
        try { op.Resume(); }
        catch (Exception) { return false; }
        return true;
    }

    public static void Open(DownloadItem item)
    {
        if (!File.Exists(item.Path)) return;
        try { Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true }); }
        // No program for this kind of file, or "No" to Windows' question about running it.
        catch (System.ComponentModel.Win32Exception e) { App.Debug("download not opened: " + e.Message); }
    }

    /// A finished download dragged out of Dungaw: the file itself, for another app
    /// to take as File Explorer would hand it over (a chat attaches it, a folder
    /// copies it). Copied, never moved, so the download stays where it is. False
    /// when there's no file to give (not finished, or gone since).
    public static async Task<bool> OfferFileAsync(DownloadItem item, Windows.ApplicationModel.DataTransfer.DataPackage data)
    {
        if (!item.CanOpen) return false;
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(item.Path);
            // A plain List: WinRT can't pass on the compiler's own one-item list ([file]).
            data.SetStorageItems(new List<Windows.Storage.IStorageItem> { file }, readOnly: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
        data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
        data.Properties.Title = item.FileName;
        return true;
    }

    public static void ShowInFolder(DownloadItem item)
    {
        if (File.Exists(item.Path)) Process.Start("explorer.exe", $"/select,\"{item.Path}\"");
        else if (System.IO.Path.GetDirectoryName(item.Path) is { } dir) ShowFolder(dir);
    }

    /// Opens a folder in File Explorer, if it's there.
    public static void ShowFolder(string folder)
    {
        if (Directory.Exists(folder)) Process.Start("explorer.exe", $"\"{folder}\"");
    }

    public void Remove(DownloadItem item)
    {
        if (item.IsActive) return;
        Items.Remove(item);
        Save();
    }

    public void ClearFinished()
    {
        foreach (var i in Items.Where(i => !i.IsActive).ToList()) Items.Remove(i);
        Save();
    }
}
