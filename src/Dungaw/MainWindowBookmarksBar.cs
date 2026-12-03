using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Store;
using Dungaw.Tabs;

namespace Dungaw;

/// The bookmarks bar (Settings › Bookmarks bar), as Search has it:
/// your bookmarks in a row above the page, folders as menus; as icons only, with
/// the name on hover; or only on new tabs, as Chrome and Edge can.
public sealed partial class MainWindow
{
    const double BookmarksBarHeight = 34;

    static Style QuietText => (Style)Application.Current.Resources["QuietTextButton"];

    /// The page's margin from ApplyLook, before the bar takes its room.
    Thickness _pageMargin;

    /// The bar's buttons, again: after a bookmark changes, or a setting.
    void FillBookmarksBar()
    {
        BookmarksBarItems.Children.Clear();
        if (!LookNow.BookmarksBar) return;
        var all = _state.Bookmarks.All;
        foreach (var bookmark in all.Where(b => b.Folder.Length == 0))
            BookmarksBarItems.Children.Add(BarButton(bookmark));
        foreach (var folder in _state.Bookmarks.Folders.Where(f => f.Length > 0))
        {
            var menu = Look.GlassLook.Dress(new MenuFlyout());
            foreach (var bookmark in all.Where(b => b.Folder == folder))
            {
                var item = new MenuFlyoutItem { Text = NameOf(bookmark), Icon = IconOf(bookmark) };
                var url = bookmark.Url;
                item.Click += (_, _) => OpenFromBar(url, newTab: false);
                menu.Items.Add(item);
            }
            var button = new DropDownButton
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6,
                    Children =
                    {
                        new FontIcon { Glyph = "", FontSize = 13 },
                        new TextBlock { Text = folder, FontSize = 12, VerticalAlignment = VerticalAlignment.Center },
                    },
                },
                Flyout = menu, Padding = new Thickness(8, 0, 6, 0), Style = QuietText,
            };
            BookmarksBarItems.Children.Add(button);
        }
        if (all.Count == 0)
            BookmarksBarItems.Children.Add(new TextBlock
            {
                Text = KeyHints.Of("bookmark") is { Length: > 0 } key ? $"Bookmarks you add ({key}) show here." : "Bookmarks you add show here.",
                FontSize = 12, Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Look.Palette.Brush("MutedTextBrush"),
            });
    }

    Button BarButton(Bookmark bookmark)
    {
        bool iconsOnly = LookNow.BookmarksBarIconsOnly;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (IconCache.Load(Domains.HostOf(bookmark.Url)) is { } icon)
            row.Children.Add(new Image { Source = icon, Width = 16, Height = 16 });
        else
            row.Children.Add(new FontIcon { Glyph = "", FontSize = 13 }); // a globe
        if (!iconsOnly)
            row.Children.Add(new TextBlock
            {
                Text = NameOf(bookmark), FontSize = 12, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            });
        var button = new Button
        {
            Content = row, Padding = new Thickness(iconsOnly ? 6 : 8, 0, iconsOnly ? 6 : 10, 0), Style = QuietText,
        };
        ToolTipService.SetToolTip(button, $"{NameOf(bookmark)}\n{bookmark.Url}");
        var url = bookmark.Url;
        var id = bookmark.Id;
        button.Click += (_, _) => OpenFromBar(url, newTab: false);
        var menu = Look.GlassLook.Dress(new MenuFlyout());
        var open = new MenuFlyoutItem { Text = "Open in new tab" };
        open.Click += (_, _) => OpenFromBar(url, newTab: true);
        var remove = new MenuFlyoutItem { Text = "Delete bookmark" };
        remove.Click += (_, _) => _state.Bookmarks.Remove(id);
        menu.Items.Add(open);
        menu.Items.Add(remove);
        button.ContextFlyout = menu;
        return button;
    }

    static string NameOf(Bookmark b) => b.Title.Length > 0 ? b.Title : Domains.HostOf(b.Url);

    static IconElement? IconOf(Bookmark b) =>
        IconCache.Load(Domains.HostOf(b.Url)) is { } icon ? new ImageIcon { Source = icon } : null;

    /// A bookmark from the bar: in the tab in front, as Search opens it, or a new one.
    void OpenFromBar(string url, bool newTab)
    {
        if (newTab) { OpenInBackground(url); return; }
        if (_tabs.Selected is { } shown) Run(Go(shown, url));
    }

    /// Whether the bar shows for the tab in front, and the page's room under it.
    void ShowBookmarksBar()
    {
        var look = LookNow;
        bool fullScreen = AppWindow.Presenter.Kind == Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen;
        bool blank = _tabs.Selected is { Url.Length: 0 };
        bool show = look.BookmarksBar && !fullScreen && (!look.BookmarksBarNewTabOnly || blank);
        BookmarksBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (fullScreen) return;
        BookmarksBar.Margin = new Thickness(_pageMargin.Left, _pageMargin.Top, _pageMargin.Right, 0);
        PageFrame.Margin = show
            ? new Thickness(_pageMargin.Left, _pageMargin.Top + BookmarksBarHeight, _pageMargin.Right, _pageMargin.Bottom)
            : _pageMargin;
        PeekOverlay.Margin = PageFrame.Margin;
    }
}
