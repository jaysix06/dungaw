using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Dungaw.Store;
using Windows.System;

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

    void Refresh()
    {
        if (_bookmarks is null) return;
        var found = _bookmarks.Search(Query.Text);
        Results.ItemsSource = found
            .Select(b => new BookmarkRow(b.Id, b.Url, b.Title.Length > 0 ? b.Title : History.Bare(b.Url),
                History.Bare(b.Url), b.Folder))
            .ToList();
        CountText.Text = _bookmarks.All.Count == 0
            ? "No bookmarks yet"
            : found.Count == _bookmarks.All.Count ? $"{found.Count} bookmark{(found.Count == 1 ? "" : "s")}"
            : $"{found.Count} of {_bookmarks.All.Count}";
    }

    void OnResultClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BookmarkRow row) OpenRequested?.Invoke(row.Url);
    }

    void OnRowRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not BookmarkRow row) return;
        var menu = new MenuFlyout();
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
        var box = new AutoSuggestBox { Header = label, Text = current, Width = 280, ItemsSource = choices };
        var save = new Button { Content = "Save", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var panel = new StackPanel { Spacing = 10, Children = { box, save } };
        var flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.Bottom };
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

    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape:
                Dismissed?.Invoke();
                e.Handled = true;
                break;
            case VirtualKey.Enter when e.OriginalSource is TextBox && Results.Items.Count > 0:
                if (Results.Items[0] is BookmarkRow first) OpenRequested?.Invoke(first.Url);
                e.Handled = true;
                break;
            case VirtualKey.Down when e.OriginalSource is TextBox && Results.Items.Count > 0:
                Results.SelectedIndex = 0;
                (Results.ContainerFromIndex(0) as ListViewItem)?.Focus(FocusState.Keyboard);
                e.Handled = true;
                break;
            case VirtualKey.Delete when e.OriginalSource is not TextBox && Results.SelectedItem is BookmarkRow row:
                _bookmarks?.Remove(row.Id);
                Refresh();
                e.Handled = true;
                break;
        }
    }
}
