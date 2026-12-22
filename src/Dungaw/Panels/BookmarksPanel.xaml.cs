using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Dungaw.Store;

namespace Dungaw;

public sealed record BookmarkRow(string Id, string Url, string Title, string Address, string Folder);

/// Ctrl+Shift+O: bookmarks, searchable.
public sealed partial class BookmarksPanel : UserControl
{
    Bookmarks? _bookmarks;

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
        Refresh();
        Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() => Query.Focus(FocusState.Programmatic));
    }

    void OnQueryChanged(object sender, TextChangedEventArgs e) => Refresh();

    /// Import bookmarks…: the window lists the browsers found and offers a file.
    public event Action<FrameworkElement>? ImportRequested;

    void OnImportClick(object sender, RoutedEventArgs e) => ImportRequested?.Invoke(ImportButton);

    /// Shows the bookmarks as they are now (after an import, say), keeping the search.
    public void Refresh()
    {
        if (_bookmarks is null) return;
        var found = _bookmarks.Search(Query.Text);
        Results.ItemsSource = found
            .Select(b => new BookmarkRow(b.Id, b.Url, b.Title.Length > 0 ? b.Title : History.Bare(b.Url),
                History.Bare(b.Url), b.Folder))
            .ToList();
        int all = _bookmarks.All.Count;
        PanelKeys.ShowEmpty(Results, EmptyText, found.Count == 0, all == 0 ? "No bookmarks yet" : "No bookmarks match");
        CountText.Text = all == 0 ? "" : found.Count == all ? Words.Count(all, "bookmark") : $"{found.Count:N0} of {all:N0}";
        HintText.Text = KeyHints.Of("bookmark") is { Length: > 0 } key
            ? $"{key} adds this page. Right-click one to change it."
            : "Right-click a bookmark to change it.";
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
            text => _bookmarks?.Move(row.Id, text), _bookmarks?.Folders));
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Delete", () => { _bookmarks?.Remove(row.Id); Refresh(); });
        menu.ShowAt(element, e.GetPosition(element));
        e.Handled = true;
    }

    /// A small flyout with one text box, for renaming or choosing a folder.
    void Ask(FrameworkElement anchor, string label, string current, Action<string> done, IReadOnlyList<string>? choices = null)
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
            remove: row => { _bookmarks?.Remove(((BookmarkRow)row).Id); Refresh(); });
}
