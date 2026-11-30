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
    Look.GlassBackdrop? _glass;

    /// Glass or Mica, the grain on the glass, and the space's colour in it.
    void ApplyBackdrop()
    {
        var look = LookNow;
        if (look.Glass)
        {
            if (_glass is null) SystemBackdrop = _glass = new Look.GlassBackdrop();
            _glass.Tint(Space.ColorOf(_space.Accent), look.GlassClear, Root.ActualTheme == ElementTheme.Dark);
            Grain.Opacity = LookPrefs.GrainOpacity(look.GlassGrain);
            Grain.Visibility = Grain.Opacity > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            if (_glass is not null || SystemBackdrop is null) SystemBackdrop = new MicaBackdrop();
            _glass = null;
            Grain.Visibility = Visibility.Collapsed;
        }
    }

    /// The parts of the layout the look decides (ApplyLayout calls this).
    void ApplyLook(bool top, bool folded)
    {
        var look = LookNow;

        // The page as a card, with room around it and round corners, or edge to edge.
        if (look.PageCard)
        {
            PageFrame.Margin = top ? new Thickness(8, 4, 8, 8) : folded ? new Thickness(8, 0, 8, 8) : new Thickness(0, 0, 8, 8);
            PageFrame.BorderThickness = new Thickness(1);
            PageFrame.CornerRadius = (CornerRadius)Application.Current.Resources["PageCorner"];
        }
        else
        {
            PageFrame.Margin = new Thickness(0);
            PageFrame.BorderThickness = new Thickness(0);
            PageFrame.CornerRadius = new CornerRadius(0);
        }
        PeekOverlay.Margin = PageFrame.Margin;

        TopBar.Height = look.CompactTabBar ? 36 : 44;
        TopBar.Padding = look.CompactTabBar ? new Thickness(8, 0, 8, 0) : new Thickness(8, 4, 8, 0);

        var nav = look.NavButtons ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = ForwardButton.Visibility = ReloadButton.Visibility = nav;

        EdgeStrip.Visibility = folded && look.SidebarAtEdge ? Visibility.Visible : Visibility.Collapsed;
        EdgeStrip.Width = look.PageCard ? 8 : 4;
        PutSidebarAway();
        RestyleTabRows();
    }

    // ------------------------------------------------------------ tab rows

    /// Roomier rows and titles in the column (Settings › Window › Roomier tabs).
    void StyleTabRow(ListViewBase list, ListViewItem? item)
    {
        if (item?.ContentTemplateRoot is not Grid row) return;
        bool roomy = LookNow.RoomyTabs && list == TabsView;
        row.Height = roomy ? 42 : 34;
        item.MinHeight = roomy ? 42 : 34;
        if (FindTagged(row, "title") is TextBlock title) title.FontSize = roomy ? 14.5 : 13;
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
