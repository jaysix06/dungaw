using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Web.WebView2.Core;
using Dungaw.Store;

namespace Dungaw.Tabs;

public enum DownloadState { InProgress, Completed, Interrupted, Canceled }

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
public sealed class DownloadItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    internal CoreWebView2DownloadOperation? Operation { get; set; }
    public string Url { get; init; } = "";
    public string Path { get; set; } = "";
    public DateTime Started { get; init; }
    public bool IsPrivate { get; init; }

    public string FileName => System.IO.Path.GetFileName(Path);

    long _received, _total;
    public long Received { get => _received; set { if (Set(ref _received, value)) Notify(nameof(Status), nameof(Progress)); } }
    public long Total { get => _total; set { if (Set(ref _total, value)) Notify(nameof(Status), nameof(Progress), nameof(HasTotal)); } }

    DownloadState _state;
    public DownloadState State
    {
        get => _state;
        set
        {
            if (Set(ref _state, value))
                Notify(nameof(Status), nameof(IsActive), nameof(CanOpen), nameof(CanRetry), nameof(CanCancel));
        }
    }

    public bool IsActive => State == DownloadState.InProgress;
    public bool CanCancel => IsActive;
    public bool CanOpen => State == DownloadState.Completed && File.Exists(Path);
    public bool CanRetry => State is DownloadState.Interrupted or DownloadState.Canceled;
    public bool HasTotal => Total > 0;
    public double Progress => Total > 0 ? Math.Min(100, Received * 100.0 / Total) : 0;

    public string Status => State switch
    {
        DownloadState.InProgress => Total > 0
            ? $"{Size(Received)} of {Size(Total)}"
            : Size(Received) + " so far",
        DownloadState.Completed => (Total > 0 ? Size(Total) + " · " : "") + Domains.HostOf(Url) +
                                   (File.Exists(Path) ? "" : " · deleted"),
        DownloadState.Canceled => "Canceled",
        _ => "Stopped before finishing",
    };

    static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.0} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.00} GB",
    };

    public DownloadRecord ToRecord() =>
        new() { Url = Url, Path = Path, Total = Total, Started = Started, State = State };

    bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    internal void Notify(params string[] names)
    {
        foreach (var n in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }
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

    public void Load()
    {
        foreach (var r in JsonStore.Load<List<DownloadRecord>>(FilePath).Take(Kept))
            Items.Add(new DownloadItem
            {
                Url = r.Url, Path = r.Path, Started = r.Started,
                Total = r.Total, Received = r.Total,
                State = r.State == DownloadState.InProgress ? DownloadState.Interrupted : r.State,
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
            _ => op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled
                ? DownloadState.Canceled : DownloadState.Interrupted,
        };
        if (!item.IsActive)
        {
            Save();
            if (item.State == DownloadState.Completed) Finished?.Invoke(item);
        }
        ActivityChanged?.Invoke();
    }

    public static void Cancel(DownloadItem item) => item.Operation?.Cancel();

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
        else if (System.IO.Path.GetDirectoryName(item.Path) is { } dir && Directory.Exists(dir))
            Process.Start("explorer.exe", $"\"{dir}\"");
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
