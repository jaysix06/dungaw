using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Dungaw.Tabs;

namespace Dungaw;

/// Small helpers for x:Bind.
public static class Ui
{
    public static bool Not(bool value) => !value;
}

/// Ctrl+J: downloads.
public sealed partial class DownloadsPanel : UserControl
{
    Downloads? _downloads;

    /// A download couldn't resume: start it again from its address.
    public event Action<string>? RestartRequested;
    public event Action? Dismissed;

    public DownloadsPanel()
    {
        InitializeComponent();
    }

    public void Open(Downloads downloads)
    {
        _downloads = downloads;
        Query.Text = "";
        Refresh();
        Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() => Query.Focus(FocusState.Programmatic));
    }

    void OnQueryChanged(object sender, TextChangedEventArgs e) => Refresh();

    void Refresh()
    {
        if (_downloads is null) return;
        var q = Query.Text.Trim();
        // The live collection when not searching, so progress keeps moving.
        Results.ItemsSource = q.Length == 0
            ? _downloads.Items
            : _downloads.Items.Where(i => i.FileName.Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || i.Url.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        int n = _downloads.Items.Count, active = _downloads.ActiveCount;
        bool none = q.Length > 0 ? ((ICollection<DownloadItem>)Results.ItemsSource).Count == 0 : n == 0;
        PanelKeys.ShowEmpty(Results, EmptyText, none, n == 0 ? "No downloads yet" : "No downloads match");
        CountText.Text = n == 0 ? ""
            : active > 0 ? $"{active:N0} downloading, {n:N0} in all"
            : Words.Count(n, "download");
    }

    static DownloadItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as DownloadItem;

    void OnOpenClick(object sender, RoutedEventArgs e) { if (ItemOf(sender) is { } i) Downloads.Open(i); }
    void OnShowClick(object sender, RoutedEventArgs e) { if (ItemOf(sender) is { } i) Downloads.ShowInFolder(i); }
    void OnCancelClick(object sender, RoutedEventArgs e) { if (ItemOf(sender) is { } i) Downloads.Cancel(i); }

    void OnRetryClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } i) return;
        if (!Downloads.TryResume(i)) RestartRequested?.Invoke(i.Url);
    }

    void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } i) { _downloads?.Remove(i); Refresh(); }
    }

    void OnClearClick(object sender, RoutedEventArgs e) { _downloads?.ClearFinished(); Refresh(); }

    void OnFolderClick(object sender, RoutedEventArgs e) =>
        Downloads.ShowFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));

    void OnKeyDown(object sender, KeyRoutedEventArgs e) => PanelKeys.Handle(e, Results, () => Dismissed?.Invoke());
}
