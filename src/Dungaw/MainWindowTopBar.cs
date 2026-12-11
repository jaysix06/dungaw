using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Dungaw.Look;

namespace Dungaw;

/// Tabs across the top, as two rows: the tabs (pinned ones as icons, the rest
/// sharing the room, + after the last), with what's left over to drag the window
/// by; below, back, forward and reload, the one field in the window's middle,
/// and pinned extensions, extensions, spaces and the ⋮ menu (with Settings).
public sealed partial class MainWindow
{
    const double TopTabMax = 220, TopTabMin = 56, TopDragMin = 48;

    /// The width each tab across the top has now, for rows made later.
    double _topTabWidth = 200;

    void SetUpTopBar()
    {
        _tabs.Normal.CollectionChanged += (_, _) => FitTopBarSoon();
        _tabs.Pinned.CollectionChanged += (_, _) => FitTopBarSoon();
        // Windows' own buttons (if any are left) change size with the screen's scale.
        AppWindow.Changed += (_, e) => { if (e.DidSizeChange) FitTopBarSoon(); };
    }

    bool TopOn => TopBar.Visibility == Visibility.Visible;

    void FitTopBarSoon() => DispatcherQueue.TryEnqueue(FitTopBar);

    /// Room for the window's buttons, the tabs' widths, the field's place, and
    /// what of the strip drags the window.
    void FitTopBar()
    {
        if (!TopOn) return;
        double scale = Root.XamlRoot?.RasterizationScale ?? 1;
        double caption = AppWindow.TitleBar.RightInset / scale;
        // Windows' buttons (Windows style) may not have their width yet just after they come.
        TopCaptionColumn.Width = new GridLength((MacWindowButtons ? 0 : Math.Max(caption, 120)) + 8);
        FitTopTabs();
        SizeTopAddress();
        DispatcherQueue.TryEnqueue(UpdateTitleDragRegion);
    }

    /// Tabs share the strip like other browsers': as wide as 220, narrower as more
    /// open, down to 56; past that they scroll. Some of the strip always stays
    /// free to drag the window by.
    void FitTopTabs()
    {
        double area = TopTabsArea.ActualWidth;
        if (area <= 0) return;
        double plus = TopNewTabButton.ActualWidth + TopNewTabButton.Margin.Left + TopNewTabButton.Margin.Right;
        double room = Math.Max(0, area - plus - TopDragMin);
        int count = _tabs.Normal.Count;
        // Each tab has a 2 wide gap after it.
        double width = count == 0 ? TopTabMax : Math.Clamp(Math.Floor(room / count) - 2, TopTabMin, TopTabMax);
        TopTabsView.MaxWidth = room;
        if (Math.Abs(width - _topTabWidth) < 0.5) return;
        _topTabWidth = width;
        for (int i = 0; i < TopTabsView.Items.Count; i++)
            if (TopTabsView.ContainerFromIndex(i) is ListViewItem item) SizeTopTab(item);
    }

    /// A tab across the top at the width they share.
    void SizeTopTab(ListViewItem item)
    {
        item.Width = _topTabWidth;
        // A narrow tab is all icon: less padding round it.
        item.Padding = _topTabWidth < 90 ? new Thickness(6, 0, 2, 0) : new Thickness(8, 0, 4, 0);
    }

    void OnTopStripSizeChanged(object sender, SizeChangedEventArgs e) => FitTopBar();

    /// The tabs grew or shrank: the part of the strip that drags the window follows.
    void OnTopTabsSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTitleDragRegion();

    void OnTopToolsSizeChanged(object sender, SizeChangedEventArgs e) => SizeTopAddress();

    /// The field in the middle of the window (not just of the room between the
    /// buttons either side), as wide as Settings says, or as wide as there's room.
    void SizeTopAddress()
    {
        if (!TopOn) return;
        const double Gap = 12;
        double wanted = Math.Clamp(LookNow.AddressWidth, 200, 800);
        var column = TopToolbar.ColumnDefinitions[1];
        double window = Root.ActualWidth, columnWidth = column.ActualWidth;
        if (window <= 0 || columnWidth <= 0) return;
        double left = TopNavSlot.ActualWidth + TopToolbar.Padding.Left + TopToolbar.ColumnSpacing;
        double right = left + columnWidth;
        double halfRoom = Math.Min(window / 2 - left - Gap, right - window / 2 - Gap);
        if (halfRoom * 2 >= 200)
        {
            double shift = left + right - window;
            TopAddressSlot.Margin = new Thickness(Math.Max(0, -shift), 0, Math.Max(0, shift), 0);
            TopAddressSlot.Width = Math.Min(wanted, halfRoom * 2);
        }
        else
        {
            TopAddressSlot.Margin = new Thickness(0);
            TopAddressSlot.Width = Math.Max(160, Math.Min(wanted, columnWidth - 2 * Gap));
        }
        foreach (var glow in _addressGlows) glow.FitAfterLayout();
    }

    /// The ⋮ menu and pinned extensions: in the toolbar with tabs across the top,
    /// back in the column otherwise. The same buttons, so their flyouts follow.
    void MoveTools(bool top)
    {
        static void Into(Panel slot, UIElement element, int at, params Panel[] others)
        {
            if (slot.Children.Contains(element)) return;
            foreach (var other in others) other.Children.Remove(element);
            slot.Children.Insert(Math.Min(at, slot.Children.Count), element);
        }
        if (top)
        {
            Into(TopMoreSlot, MoreButton, 0, SideMoreSlot);
            Into(TopToolsSlot, PinnedExtensionsPanel, 0, FootTools);
        }
        else
        {
            Into(SideMoreSlot, MoreButton, 0, TopMoreSlot);
            Into(FootTools, PinnedExtensionsPanel, 0, TopToolsSlot);
        }
        // Up top it's as big as the toolbar's other buttons.
        MoreButton.Width = MoreButton.Height = top ? 30 : 26;
        TopUpdateDot.Visibility = top && UpdateDot.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        UpdateTopSpaceButton();
    }

    // ------------------------------------------------------------ spaces, up top

    /// The space in front, in its colour; its name and how many there are in its tip.
    void UpdateTopSpaceButton()
    {
        TopSpaceIcon.Glyph = _space.Icon;
        TopSpaceIcon.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Palette.Parse(_space.Accent));
        string tip = _spaces.Count > 1 ? $"{_space.Tip} · {_spaces.Count} spaces" : _space.Tip;
        ToolTipService.SetToolTip(TopSpaceButton, tip);
    }

    /// Every space to go to, and a new one.
    void OnTopSpaceClick(object sender, RoutedEventArgs e)
    {
        var menu = SpacesMenu(_spaces);
        menu.Items.Add(new MenuFlyoutSeparator());
        var add = new MenuFlyoutItem { Text = "New space…", Icon = new FontIcon { Glyph = "" } };
        add.KeyboardAcceleratorTextOverride = KeyHints.Of("newspace");
        add.Click += (_, _) => ShowSpaceForm(null, TopSpaceButton);
        menu.Items.Add(add);
        menu.ShowAt(TopSpaceButton, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
        {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight,
        });
    }

    /// Right-click: the space in front's own menu (name, icon and lock; delete).
    void OnTopSpaceRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (!_space.IsLocked) EditSpace(_space, TopSpaceButton);
        e.Handled = true;
    }
}
