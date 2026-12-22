using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Dungaw.Look;
using Dungaw.Tabs;

namespace Dungaw;

/// Small helpers for x:Bind.
public static class Ui
{
    public static bool Not(bool value) => !value;
}

/// One day of downloads, under its heading.
public sealed partial class DownloadDay(string name, IEnumerable<DownloadItem> items) : ObservableCollection<DownloadItem>(items)
{
    public string Name { get; } = name;
}

/// Ctrl+J: downloads by day. The items are the live ones, so progress keeps moving.
public sealed partial class DownloadsPanel : UserControl
{
    Downloads? _downloads;
    readonly ObservableCollection<DownloadDay> _days = [];

    /// A download couldn't resume: start it again from its address.
    public event Action<string>? RestartRequested;
    public event Action? Dismissed;

    public DownloadsPanel()
    {
        InitializeComponent();
        Selection.BoldSelected(Results);
        Look.Mica.Headings(Results);
        Days.Source = _days;
        Results.ItemsSource = Days.View;
    }

    public void Open(Downloads downloads)
    {
        if (_downloads != downloads)
        {
            if (_downloads is not null) _downloads.Items.CollectionChanged -= OnItemsChanged;
            _downloads = downloads;
            _downloads.Items.CollectionChanged += OnItemsChanged;
        }
        Query.Text = "";
        Refresh();
        Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() => Query.Focus(FocusState.Programmatic));
    }

    // A download starting or leaving the list, while the panel is up.
    void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (Visibility == Visibility.Visible) DispatcherQueue.TryEnqueue(Refresh);
    }

    void OnQueryChanged(object sender, TextChangedEventArgs e) => Refresh();

    void Refresh()
    {
        if (_downloads is null) return;
        var q = Query.Text.Trim();
        var shown = _downloads.Items.Where(i => q.Length == 0
            || i.FileName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || i.Url.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        var today = DateTime.Now.Date;
        _days.Clear();
        foreach (var day in shown.GroupBy(i => i.Started.ToLocalTime().Date))
            _days.Add(new DownloadDay(Words.Day(day.Key, today), day));
        ShowCount(shown.Count == 0, q.Length > 0);
    }

    void ShowCount(bool none, bool searching)
    {
        if (_downloads is null) return;
        int n = _downloads.Items.Count, active = _downloads.ActiveCount;
        PanelKeys.ShowEmpty(Results, EmptyText, none, n == 0 || !searching ? "No downloads yet" : "No downloads match");
        CountText.Text = n == 0 ? ""
            : active > 0 ? $"{active:N0} in progress, {n:N0} in all"
            : Words.Count(n, "download");
    }

    void OnRowChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.ItemContainer is not SelectorItem item || item.ContentTemplateRoot is not { } root) return;
        if (HoverReveal.Find<StackPanel>(root, "reveal") is { } buttons) HoverReveal.Attach(item, buttons);
        if (args.Item is DownloadItem download) download.LoadIconAsync();
        Motion.Rest(root);
    }

    static DownloadItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as DownloadItem;

    // A finished download opens with a click on its row.
    void OnResultClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is DownloadItem { CanOpen: true } item) Downloads.Open(item);
    }

    void OnShowClick(object sender, RoutedEventArgs e) { if (ItemOf(sender) is { } i) Downloads.ShowInFolder(i); }
    void OnCancelClick(object sender, RoutedEventArgs e) { if (ItemOf(sender) is { } i) _downloads?.Cancel(i); }
    void OnPauseClick(object sender, RoutedEventArgs e) { if (ItemOf(sender) is { } i) _downloads?.TogglePause(i); }
    void OnRetryClick(object sender, RoutedEventArgs e) { if (ItemOf(sender) is { } i) Retry(i); }
    void OnRemoveClick(object sender, RoutedEventArgs e) { if (ItemOf(sender) is { } i) Remove(i); }

    void Retry(DownloadItem item)
    {
        if (_downloads?.TryResume(item) != true) RestartRequested?.Invoke(item.Url);
    }

    /// The row slides away, then leaves the list (the file stays).
    async void Remove(DownloadItem item)
    {
        if (_downloads is null || item.IsActive) return;
        if (Results.ContainerFromItem(item) is SelectorItem { ContentTemplateRoot: UIElement root })
            await Motion.SlideOut(root, 24, 0, Motion.Exit);
        _downloads.Remove(item); // the list changes, and Refresh follows
    }

    /// A finished download dragged out of the list: another app gets the file
    /// itself. One still coming, stopped, or deleted since doesn't drag.
    async void OnRowDragStarting(UIElement sender, DragStartingEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: DownloadItem item } || !item.CanOpen) { e.Cancel = true; return; }
        // The row itself goes along under the pointer, as WinUI draws a drag.
        e.AllowedOperations = DataPackageOperation.Copy;
        var wait = e.GetDeferral();
        try
        {
            if (!await Downloads.OfferFileAsync(item, e.Data)) e.Cancel = true;
        }
        catch (Exception) { e.Cancel = true; }  // a drag that can't start never takes Dungaw down
        finally { wait.Complete(); }
    }

    void OnRowRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not DownloadItem item) return;
        var menu = Look.GlassLook.Dress(new MenuFlyout());
        void Item(string text, string glyph, Action click, bool enabled = true)
        {
            var entry = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph }, IsEnabled = enabled };
            entry.Click += (_, _) => click();
            menu.Items.Add(entry);
        }
        Item("Open", "", () => Downloads.Open(item), item.CanOpen);
        Item("Show in folder", "", () => Downloads.ShowInFolder(item));
        Item("Copy download link", "", () =>
        {
            var package = new DataPackage();
            package.SetText(item.Url);
            Clipboard.SetContent(package);
        });
        if (item.IsActive) Item(item.PauseTip, item.PauseGlyph, () => _downloads?.TogglePause(item));
        if (item.CanRetry) Item("Retry", "", () => Retry(item));
        if (!item.IsActive)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            Item("Remove from list", "", () => Remove(item));
            Item("Delete file…", "", () => ConfirmDelete(item, element), item.CanOpen);
        }
        menu.ShowAt(element, e.GetPosition(element));
        e.Handled = true;
    }

    /// Asks before the file goes to the Recycle Bin.
    void ConfirmDelete(DownloadItem item, FrameworkElement anchor)
    {
        var flyout = Look.GlassLook.Dress(new Flyout());
        var delete = new Button { Content = "Move to Recycle Bin", Style = (Style)Application.Current.Resources["DangerButton"] };
        delete.Click += (_, _) => { flyout.Hide(); _downloads?.DeleteFile(item); };
        flyout.Content = new StackPanel
        {
            Width = 260, Spacing = 10,
            Children =
            {
                new TextBlock { Text = $"Delete {item.FileName}? It goes to the Recycle Bin.", TextWrapping = TextWrapping.Wrap },
                delete,
            },
        };
        flyout.ShowAt(anchor);
    }

    void OnClearClick(object sender, RoutedEventArgs e) => _downloads?.ClearFinished();

    void OnFolderClick(object sender, RoutedEventArgs e) =>
        Downloads.ShowFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));

    void OnKeyDown(object sender, KeyRoutedEventArgs e) =>
        PanelKeys.Handle(e, Results, () => Dismissed?.Invoke(),
            open: row => { if (row is DownloadItem { CanOpen: true } i) Downloads.Open(i); },
            remove: row => Remove((DownloadItem)row));
}
