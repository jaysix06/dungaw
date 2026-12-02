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
}

/// One download, live while it runs, then a record.
public sealed class DownloadItem : Observable
{
    internal CoreWebView2DownloadOperation? Operation { get; set; }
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
    public long Total { get => _total; set { if (Set(ref _total, value)) Notify(nameof(Status), nameof(Progress), nameof(HasTotal)); } }

    DownloadState _state;
    public DownloadState State
    {
        get => _state;
        set
        {
            if (!Set(ref _state, value)) return;
            if (value != DownloadState.InProgress) { _speed = 0; _sampleAt = null; }
            Notify(nameof(Status), nameof(IsActive), nameof(IsRunning), nameof(IsPaused), nameof(IsDone), nameof(CanOpen),
                nameof(CanRetry), nameof(CanCancel), nameof(PauseGlyph), nameof(PauseTip));
        }
    }

    /// Not finished yet: running or paused.
    public bool IsActive => State is DownloadState.InProgress or DownloadState.Paused;
    public bool IsRunning => State == DownloadState.InProgress;
    public bool IsPaused => State == DownloadState.Paused;
    public bool IsDone => !IsActive;
    public string PauseGlyph => IsPaused ? "" : ""; // play : pause
    public string PauseTip => IsPaused ? "Resume" : "Pause";
    public bool CanCancel => IsActive;
    public bool CanOpen => State == DownloadState.Completed && File.Exists(Path);
    public bool CanRetry => State is DownloadState.Interrupted or DownloadState.Canceled;
    public bool HasTotal => Total > 0;
    public double Progress => Total > 0 ? Math.Min(100, Received * 100.0 / Total) : 0;

    public string Status => State switch
    {
        DownloadState.InProgress => (Total > 0 ? $"{Size(Received)} of {Size(Total)}" : Size(Received) + " so far")
                                    + Pace(),
        DownloadState.Paused => "Paused · " + (Total > 0 ? $"{Size(Received)} of {Size(Total)}" : Size(Received)),
        DownloadState.Completed => (Total > 0 ? Size(Total) + " · " : "") + Site +
                                   (File.Exists(Path) ? " · " + Words.Ago(Started, DateTime.UtcNow) : " · deleted"),
        DownloadState.Canceled => "Cancelled · " + Site,
        _ => "Stopped before finishing · " + Site,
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
    string Pace()
    {
        if (_speed < 1) return "";
        var text = " · " + Size((long)_speed) + "/s";
        if (Total > Received)
        {
            var left = TimeSpan.FromSeconds((Total - Received) / _speed);
            text += " · " + (left.TotalSeconds < 60 ? $"{Math.Max(1, (int)left.TotalSeconds)} s left"
                : left.TotalMinutes < 60 ? $"{(int)left.TotalMinutes} min left"
                : $"{(int)left.TotalHours} h {left.Minutes} min left");
        }
        return text;
    }

    /// What kind of file it is, for its tile when Windows has no icon for it.
    public string KindGlyph => System.IO.Path.GetExtension(Path).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".svg" or ".avif" or ".heic" => "",
        ".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" => "",
        ".mp3" or ".wav" or ".flac" or ".m4a" or ".ogg" or ".opus" => "",
        ".zip" or ".7z" or ".rar" or ".tar" or ".gz" => "",
        _ => "",
    };

    Microsoft.UI.Xaml.Media.ImageSource? _icon;
    /// Windows' own icon for the file, once read (LoadIconAsync).
    public Microsoft.UI.Xaml.Media.ImageSource? FileIcon
    {
        get => _icon;
        private set { if (Set(ref _icon, value)) Notify(nameof(HasFileIcon), nameof(ShowKindGlyph)); }
    }
    public bool HasFileIcon => _icon is not null;
    public bool ShowKindGlyph => _icon is null;
    bool _iconAsked;

    /// Reads the file's icon from Windows, once it's finished and on disk.
    public async void LoadIconAsync()
    {
        if (_iconAsked || State != DownloadState.Completed || !File.Exists(Path)) return;
        _iconAsked = true;
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(Path);
            using var thumb = await file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.SingleItem, 32);
            if (thumb is null) return;
            var image = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
            await image.SetSourceAsync(thumb);
            FileIcon = image;
        }
        catch (Exception) { /* no icon: the glyph stays */ }
    }

    static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.0} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.00} GB",
    };

    public DownloadRecord ToRecord() =>
        new() { Url = Url, Path = Path, Total = Total, Started = Started, State = State };

}

/// Every download, newest first: Dungaw's own list in place of Edge's pop-up.
public sealed class Downloads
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
        foreach (var r in JsonStore.Load<List<DownloadRecord>>(FilePath).Take(Kept))
            Items.Add(new DownloadItem
            {
                Url = r.Url, Path = r.Path, Started = r.Started,
                Total = r.Total, Received = r.Total,
                State = r.State is DownloadState.InProgress or DownloadState.Paused ? DownloadState.Interrupted : r.State,
            });
    }

    void Save()
    {
        try { JsonStore.Save(FilePath, Items.Where(i => !i.IsPrivate).Take(Kept).Select(i => i.ToRecord()).ToList()); }
        catch (IOException) { }
    }

    /// From a page's DownloadStarting: keep it here instead of Edge's pop-up.
    public void Track(CoreWebView2DownloadStartingEventArgs e, bool isPrivate)
    {
        e.Handled = true;
        var op = e.DownloadOperation;
        var item = new DownloadItem
        {
            Operation = op,
            Url = op.Uri,
            Path = e.ResultFilePath,
            Started = DateTime.UtcNow,
            IsPrivate = isPrivate,
            // 0 or less when the server doesn't say how big it is.
            Total = Math.Max(0, op.TotalBytesToReceive),
        };
        Items.Insert(0, item);
        op.BytesReceivedChanged += (_, _) => item.Received = op.BytesReceived;
        op.StateChanged += (_, _) => OnStateChanged(item, op);
        ActivityChanged?.Invoke();
    }

    void OnStateChanged(DownloadItem item, CoreWebView2DownloadOperation op)
    {
        item.Path = op.ResultFilePath;
        item.Notify(nameof(DownloadItem.FileName));
        if (op.TotalBytesToReceive > 0) item.Total = op.TotalBytesToReceive;
        item.Received = op.BytesReceived;
        item.State = op.State switch
        {
            CoreWebView2DownloadState.Completed => DownloadState.Completed,
            CoreWebView2DownloadState.InProgress => DownloadState.InProgress,
            _ when item.State == DownloadState.Paused && IsPaused(op) => DownloadState.Paused,
            _ => op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled
                ? DownloadState.Canceled : DownloadState.Interrupted,
        };
        if (item.State == DownloadState.Completed) item.LoadIconAsync();
        if (!item.IsActive)
        {
            Save();
            if (item.State == DownloadState.Completed) Finished?.Invoke(item);
        }
        ActivityChanged?.Invoke();
    }

    public static void Cancel(DownloadItem item) => item.Operation?.Cancel();

    /// A pause the engine can resume from (it reports a paused download as interrupted).
    public static bool IsPaused(CoreWebView2DownloadOperation op) =>
        op.State == CoreWebView2DownloadState.Interrupted && op.CanResume
        && op.InterruptReason is CoreWebView2DownloadInterruptReason.UserPaused or CoreWebView2DownloadInterruptReason.UserCanceled;

    /// Pauses a running download, or carries on with a paused one.
    public static void TogglePause(DownloadItem item)
    {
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
    public static bool TryResume(DownloadItem item)
    {
        if (item.Operation is not { CanResume: true } op) return false;
        op.Resume();
        return true;
    }

    public static void Open(DownloadItem item)
    {
        if (File.Exists(item.Path)) Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true });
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
