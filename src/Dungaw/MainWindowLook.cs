using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Dungaw.Store;
using Dungaw.Tabs;

namespace Dungaw;

/// How the window looks (Settings › Window), as Search has it: glass or Mica,
/// the page as a card or edge to edge, the tab bar's height, roomier tabs, the
/// navigation buttons, and the folded side coming out at the window's edge.
public sealed partial class MainWindow
{
    LookPrefs LookNow => _state.Settings.Look;

    /// The ground under the column and the page (Settings › Window): solid,
    /// Mica, frosted glass or clear glass, the grain on glass, and the space's
    /// colour in it.
    void ApplyBackdrop()
    {
        var look = LookNow;
        var accent = Space.ColorOf(_space.Accent);
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        switch (look.GroundNow)
        {
            case "solid":
                if (SystemBackdrop is not null) SystemBackdrop = null;
                Root.Background = new SolidColorBrush(Look.Grounds.Solid(accent, dark));
                break;
            case "frosted":
                if (SystemBackdrop is not Look.FrostedBackdrop frosted) SystemBackdrop = frosted = new Look.FrostedBackdrop();
                frosted.Tint(accent, look.GlassClear, dark);
                Root.Background = null;
                break;
            case "clear":
                if (SystemBackdrop is not Look.ClearBackdrop clear) SystemBackdrop = clear = new Look.ClearBackdrop();
                clear.Tint(accent, look.GlassClear, dark);
                Root.Background = null;
                break;
            default:
                if (SystemBackdrop is not MicaBackdrop) SystemBackdrop = new MicaBackdrop();
                Root.Background = null;
                break;
        }
        PaintCorners(look.GroundNow, accent, dark);
        Grain.Opacity = LookPrefs.GrainOpacity(look.GlassGrain);
        Grain.Visibility = look.IsGlass && Grain.Opacity > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// The parts of the layout the look decides (ApplyLayout calls this).
    void ApplyLook(bool top, bool folded)
    {
        var look = LookNow;

        // The page as a card, with room around it and round corners, or edge to edge.
        // The column as a strip of icons takes its room like the full column.
        bool iconsOnly = ApplyTabsLook(top, folded);
        bool away = folded && !iconsOnly;
        _pageMargin = !look.PageCard ? new Thickness(0)
            : top ? new Thickness(8, 4, 8, 8) : away ? new Thickness(8, 0, 8, 8) : new Thickness(0, 0, 8, 8);
        FillBookmarksBar();
        ShowBookmarksBar();

        TopBar.Height = look.CompactTabBar ? 36 : 44;
        TopBar.Padding = look.CompactTabBar ? new Thickness(8, 0, 8, 0) : new Thickness(8, 4, 8, 0);

        var nav = look.NavButtons ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = ForwardButton.Visibility = ReloadButton.Visibility = nav;

        EdgeStrip.Visibility = away && look.SidebarAtEdge ? Visibility.Visible : Visibility.Collapsed;
        EdgeStrip.Width = look.PageCard ? 8 : 4;
        PutSidebarAway();
        RestyleTabRows();
        ClipPage();
    }

    // ------------------------------------------------------------ round corners

    /// The page as a card has round corners: its outline, and over the page's own
    /// square corners a cap each in the colour around the card (PageCorners in
    /// MainWindow.xaml says why). Square in full screen.
    void ClipPage()
    {
        bool round = LookNow.PageCard && AppWindow.Presenter.Kind != Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen;
        PageEdge.Visibility = PageCorners.Visibility = round ? Visibility.Visible : Visibility.Collapsed;
    }

    /// The caps' colour: what is beside the card. Exact for a solid ground; Mica's
    /// own base colour; glass's tint (glass itself can't be laid over a page).
    void PaintCorners(string ground, Windows.UI.Color accent, bool dark)
    {
        var colour = ground switch
        {
            "solid" => Look.Grounds.Solid(accent, dark),
            "frosted" or "clear" => Look.Grounds.Mix(Look.Grounds.Base(dark), accent, dark ? 0.3 : 0.2),
            _ => dark ? Windows.UI.Color.FromArgb(255, 0x20, 0x20, 0x20) : Windows.UI.Color.FromArgb(255, 0xF3, 0xF3, 0xF3),
        };
        var fill = new SolidColorBrush(colour);
        CornerTopLeft.Fill = CornerTopRight.Fill = CornerBottomLeft.Fill = CornerBottomRight.Fill = fill;
    }

    // ------------------------------------------------------------ tab rows

    /// Roomier rows and titles in the column (Settings › Window › Roomier tabs).
    void StyleTabRow(ListViewBase list, ListViewItem? item)
    {
        if (item?.ContentTemplateRoot is not Grid row) return;
        bool roomy = LookNow.RoomyTabs && list == TabsView;
        bool iconsOnly = _iconsOnly && list == TabsView;
        row.Height = roomy ? 42 : 34;
        item.MinHeight = roomy ? 42 : 34;
        if (FindTagged(row, "title") is TextBlock title)
        {
            title.FontSize = roomy ? 14.5 : 13;
            // A strip of icons: the title (and what goes with it) and the close button go.
            if (title.Parent is UIElement titleRow) titleRow.Visibility = iconsOnly ? Visibility.Collapsed : Visibility.Visible;
        }
        if (row.ColumnDefinitions.Count == 3)
        {
            row.ColumnDefinitions[2].Width = iconsOnly ? new GridLength(0) : GridLength.Auto;
            row.ColumnSpacing = iconsOnly ? 0 : 8;
        }
    }

    void RestyleTabRows()
    {
        for (int i = 0; i < TabsView.Items.Count; i++)
            StyleTabRow(TabsView, TabsView.ContainerFromIndex(i) as ListViewItem);
    }

    static FrameworkElement? FindTagged(DependencyObject root, string tag)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { Tag: string t } f && t == tag) return f;
            if (FindTagged(child, tag) is { } found) return found;
        }
        return null;
    }

    // ------------------------------------------------------------ the side at the edge

    bool _sidebarAtEdge;
    DispatcherTimer? _sidebarAwayTimer;

    /// The pointer at the window's left edge, with the side folded away: the side
    /// comes out over the page, and goes again once the pointer leaves it.
    void OnEdgeStripEntered(object sender, PointerRoutedEventArgs e)
    {
        if (_sidebarAtEdge || !LookNow.SidebarAtEdge) return;
        _sidebarAtEdge = true;
        Grid.SetColumnSpan(Sidebar, 2);
        Sidebar.Width = _state.Settings.SidebarWidth;
        Sidebar.HorizontalAlignment = HorizontalAlignment.Left;
        Canvas.SetZIndex(Sidebar, 15);
        SidebarGround.Visibility = Visibility.Visible;
        Sidebar.Visibility = Visibility.Visible;
        // The drag area above the page starts past it, so its buttons take clicks.
        TitleStrip.Margin = new Thickness(_state.Settings.SidebarWidth, 0, 0, 0);
        SyncSelection();
    }

    void OnSidebarPointerEntered(object sender, PointerRoutedEventArgs e) => _sidebarAwayTimer?.Stop();

    void OnSidebarPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!_sidebarAtEdge) return;
        // A moment's grace, so a pointer that slips off and back doesn't make it flicker.
        _sidebarAwayTimer ??= MakeSidebarAwayTimer();
        _sidebarAwayTimer.Start();
    }

    DispatcherTimer MakeSidebarAwayTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            // Not while you're typing in its field.
            if (FocusedElement() is TextBox box && IsInAddressBox(box)) return;
            PutSidebarAway();
        };
        return timer;
    }

    /// The side back in its column (or folded away, as ApplyLayout left it).
    void PutSidebarAway()
    {
        _sidebarAwayTimer?.Stop();
        if (!_sidebarAtEdge) return;
        _sidebarAtEdge = false;
        Grid.SetColumnSpan(Sidebar, 1);
        Sidebar.Width = double.NaN;
        Sidebar.HorizontalAlignment = HorizontalAlignment.Stretch;
        Canvas.SetZIndex(Sidebar, 0);
        SidebarGround.Visibility = Visibility.Collapsed;
        TitleStrip.Margin = new Thickness(0);
        bool folded = _state.Settings.SidebarFolded && !_state.Settings.TabsOnTop;
        Sidebar.Visibility = folded || _state.Settings.TabsOnTop ? Visibility.Collapsed : Visibility.Visible;
    }
}
