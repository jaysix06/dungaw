using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Dungaw.Look;
using Dungaw.Store;

namespace Dungaw;

/// A bookmark in the list. Renamed or put in another folder, its row changes what it
/// says and stays the same row, so it keeps the keyboard and the list stays put.
public sealed partial class BookmarkRow(Bookmark bookmark) : INotifyPropertyChanged
{
    public string Id { get; } = bookmark.Id;
    public string Url { get; } = bookmark.Url;
    public string Address { get; } = History.Bare(bookmark.Url);
    public string Title { get; private set; } = TitleOf(bookmark);
    public string Folder { get; private set; } = bookmark.Folder;

    public event PropertyChangedEventHandler? PropertyChanged;

    static string TitleOf(Bookmark b) => b.Title.Length > 0 ? b.Title : History.Bare(b.Url);

    public void Update(Bookmark b)
    {
        if (TitleOf(b) is var title && title != Title) { Title = title; PropertyChanged?.Invoke(this, new(nameof(Title))); }
        if (b.Folder != Folder) { Folder = b.Folder; PropertyChanged?.Invoke(this, new(nameof(Folder))); }
    }
}

/// Ctrl+Shift+O: bookmarks, searchable.
public sealed partial class BookmarksPanel : UserControl
{
    Bookmarks? _bookmarks;
    ObservableCollection<BookmarkRow> _rows = [];

    public event Action<string>? OpenRequested;
    public event Action? Dismissed;

    public BookmarksPanel()
    {
        InitializeComponent();
        Look.Selection.BoldSelected(Results);
    }

    public void Open(Bookmarks bookmarks)
    {
        _bookmarks = bookmarks;
        Query.Text = "";
        Search();
        Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() => Query.Focus(FocusState.Programmatic));
    }

    void OnQueryChanged(object sender, TextChangedEventArgs e) => Search();

    /// Import bookmarks…: the window lists the browsers found and offers a file.
    public event Action<FrameworkElement>? ImportRequested;

    void OnImportClick(object sender, RoutedEventArgs e) => ImportRequested?.Invoke(ImportButton);

    /// A row that slid away when it was deleted is used again for another bookmark: back in its place.
    void OnRowShown(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (!e.InRecycleQueue && e.ItemContainer?.ContentTemplateRoot is UIElement root) Motion.Rest(root);
    }

    /// What the search finds, from the top.
    void Search()
    {
        _rows = [];
        Refresh();
        Results.ItemsSource = _rows;
    }

    /// Shows the bookmarks as they are now (after an import, say), keeping the search,
    /// and changing only the rows that differ: the list stays where it was scrolled.
    public void Refresh()
    {
        if (_bookmarks is null) return;
        var found = _bookmarks.Search(Query.Text);
        ShowRows(found);
        int all = _bookmarks.All.Count;
        PanelKeys.ShowEmpty(Results, EmptyText, found.Count == 0, all == 0 ? "No bookmarks yet" : "No bookmarks match");
        CountText.Text = all == 0 ? "" : found.Count == all ? Words.Count(all, "bookmark") : $"{found.Count:N0} of {all:N0}";
        HintText.Text = KeyHints.Of("bookmark") is { Length: > 0 } key
            ? $"{key} adds this page. Right-click one to change it."
            : "Right-click a bookmark to change it.";
    }

    void ShowRows(IReadOnlyList<Bookmark> found)
    {
        var kept = found.Select(b => b.Id).ToHashSet();
        for (int i = _rows.Count - 1; i >= 0; i--)
            if (!kept.Contains(_rows[i].Id)) _rows.RemoveAt(i);
        // What's left is in the same order, but for one that was moved or renamed.
        for (int i = 0; i < found.Count; i++)
        {
            // Further down when it was moved up; not there yet when it's new.
            int at = IndexOf(found[i].Id, i);
            if (at < 0) { _rows.Insert(i, new BookmarkRow(found[i])); continue; }
            if (at != i) _rows.Move(at, i);
            _rows[i].Update(found[i]);
        }
    }

    /// A bookmark put in another folder is followed to where it now is.
    void Find(BookmarkRow row)
    {
        if (!_rows.Contains(row)) return;
        Results.SelectedItem = row;
        Results.ScrollIntoView(row);
        Results.UpdateLayout();
        (Results.ContainerFromItem(row) as ListViewItem)?.Focus(FocusState.Programmatic);
    }

    int IndexOf(string id, int from)
    {
        for (int i = from; i < _rows.Count; i++) if (_rows[i].Id == id) return i;
        return -1;
    }

    /// The row fades and slides away, then goes; the rows below move up into its place.
    async void Remove(BookmarkRow row)
    {
        if (_bookmarks is null) return;
        bool selected = Results.SelectedItem is BookmarkRow s && s.Id == row.Id;
        int index = Results.SelectedIndex;
        if (Results.ContainerFromItem(row) is SelectorItem { ContentTemplateRoot: UIElement root })
            await Motion.SlideOut(root, 24, 0, Motion.Exit);
        _bookmarks.Remove(row.Id);
        Refresh();
        // The keyboard stays in the list, on the row that took its place.
        if (selected && _rows.Count > 0)
        {
            Results.SelectedIndex = Math.Min(index, _rows.Count - 1);
            (Results.ContainerFromIndex(Results.SelectedIndex) as ListViewItem)?.Focus(FocusState.Keyboard);
        }
    }

    /// With DUNGAW_DEBUG_BOOKMARKS: changes rows far down the list, and logs whether it
    /// stayed where it was scrolled and still shows what the search finds.
    internal async Task CheckRowsAsync()
    {
        await Task.Delay(500); // drawn by then
        var scroll = VisualTree.FindChild<ScrollViewer>(Results, _ => true)!;
        async Task Look(string what)
        {
            await Task.Delay(700);
            bool same = _rows.Select(r => r.Id).SequenceEqual(_bookmarks!.Search(Query.Text).Select(b => b.Id));
            App.Debug($"bookmarks: {what}: {_rows.Count} rows, scrolled to {scroll.VerticalOffset:0}, {(same ? "in order" : "OUT OF ORDER")}, "
                + $"selected {Results.SelectedIndex}, focus on {FocusManager.GetFocusedElement(XamlRoot)?.GetType().Name}");
        }
        await Look("opened");
        Results.ScrollIntoView(_rows[_rows.Count / 2], ScrollIntoViewAlignment.Leading);
        await Look("scrolled down");
        int at = _rows.Count / 2 + 2;
        Results.SelectedIndex = at;
        (Results.ContainerFromIndex(at) as ListViewItem)?.Focus(FocusState.Keyboard);
        await Look("selected one");
        Remove(_rows[at]);
        await Look("deleted it");
        _bookmarks!.Rename(_rows[at].Id, "Renamed");
        Refresh();
        await Look($"renamed the next, now \"{_rows[at].Title}\"");
        var moved = _rows[at];
        _bookmarks.Move(moved.Id, "A folder");
        Refresh();
        Find(moved);
        await Look($"moved it to a folder, now row {_rows.IndexOf(moved)}");
        Query.Text = "check 1";
        await Look("searched");
        Query.Text = "";
        await Look("search cleared");
    }

    void OnResultClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BookmarkRow row) OpenRequested?.Invoke(row.Url);
    }

    void OnRowRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not BookmarkRow row) return;
        var menu = Look.GlassLook.Dress(new MenuFlyout());
        void Item(string text, Action act)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
        Item("Open", () => OpenRequested?.Invoke(row.Url));
        Item("Rename…", () => Ask(element, "Name", row.Title, text => _bookmarks?.Rename(row.Id, text)));
        Item("Move to folder…", () => Ask(element, "Folder (empty for none)", row.Folder,
            text => _bookmarks?.Move(row.Id, text), _bookmarks?.Folders, then: () => Find(row)));
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Delete", () => Remove(row));
        menu.ShowAt(element, e.GetPosition(element));
        e.Handled = true;
    }

    /// A small flyout with one text box, for renaming or choosing a folder.
    void Ask(FrameworkElement anchor, string label, string current, Action<string> done,
        IReadOnlyList<string>? choices = null, Action? then = null)
    {
        var box = new AutoSuggestBox { Header = label, Text = current, Width = 280, ItemsSource = choices?.ToList() };
        Look.Mica.SetList(box, true);
        var save = new Button { Content = "Save", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var panel = new StackPanel { Spacing = 10, Children = { box, save } };
        var flyout = Look.GlassLook.Dress(new Flyout { Content = panel, Placement = FlyoutPlacementMode.Bottom });
        void Commit()
        {
            done(box.Text);
            flyout.Hide();
            Refresh();
            then?.Invoke();
        }
        save.Click += (_, _) => Commit();
        box.QuerySubmitted += (_, _) => Commit();
        box.TextChanged += (s, a) =>
        {
            if (a.Reason == AutoSuggestionBoxTextChangeReason.UserInput && choices is not null)
                s.ItemsSource = choices.Where(c => c.Contains(s.Text, StringComparison.OrdinalIgnoreCase)).ToList();
        };
        flyout.Opened += (_, _) => box.Focus(FocusState.Programmatic);
        flyout.ShowAt(anchor);
    }

    void OnKeyDown(object sender, KeyRoutedEventArgs e) =>
        PanelKeys.Handle(e, Results, () => Dismissed?.Invoke(),
            open: row => OpenRequested?.Invoke(((BookmarkRow)row).Url),
            remove: row => Remove((BookmarkRow)row));
}
