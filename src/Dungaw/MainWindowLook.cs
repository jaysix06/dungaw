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
        Look.Palette.TintText(accent);
        foreach (var space in _spaces) space.RefreshLook();
        FollowGround();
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
        _pages.ResyncSoon();
    }

    // ------------------------------------------------------------ round corners

    /// The page as a card has round corners: its outline, and over the page's own
    /// square corners a cap each in the colour around the card (PageCorners in
    /// MainWindow.xaml says why). Square in full screen.
    void ClipPage()
    {
        bool round = LookNow.PageCard && AppWindow.Presenter.Kind != Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen;
        PageEdge.Visibility = PageCorners.Visibility = round ? Visibility.Visible : Visibility.Collapsed;
        if (round) DispatcherQueue.TryEnqueue(SampleGround);
    }

    /// The caps' colour, to begin with: exact for a solid ground; for Mica and
    /// glass a first guess, until SampleCorners has looked at what is really there.
    void PaintCorners(string ground, Windows.UI.Color accent, bool dark)
    {
        var colour = ground switch
        {
            "solid" => Look.Grounds.Solid(accent, dark),
            "frosted" or "clear" => Look.Grounds.Mix(Look.Grounds.Base(dark), accent, dark ? 0.3 : 0.2),
            _ => dark ? Windows.UI.Color.FromArgb(255, 0x20, 0x20, 0x20) : Windows.UI.Color.FromArgb(255, 0xF3, 0xF3, 0xF3),
        };
        foreach (var cap in new[] { CornerTopLeft, CornerTopRight, CornerBottomLeft, CornerBottomRight })
            cap.Fill = new SolidColorBrush(colour);
    }

    /// Mica and glass aren't one colour (what is behind the window shows through),
    /// so each cap takes the colour on screen just outside its corner, in the
    /// margin around the card, where there is only the ground.
    void SampleCorners(nint hwnd, double scale)
    {
        if (PageCorners.Visibility != Visibility.Visible || PageFrame.ActualWidth <= 16) return;
        var frame = PageFrame.TransformToVisual(null)
            .TransformBounds(new Windows.Foundation.Rect(0, 0, PageFrame.ActualWidth, PageFrame.ActualHeight));
        var origin = new NativePoint();
        ClientToScreen(hwnd, ref origin);
        double l = frame.Left, t = frame.Top, r = frame.Right, b = frame.Bottom;
        // Above the top corners is the strip above the page (or the gap under the
        // tabs); to the right and below, the card's margin.
        Sample(CornerTopLeft, l + 4, t - 2);
        Sample(CornerTopRight, r + 3, t + 4);
        Sample(CornerBottomLeft, l + 4, b + 3);
        Sample(CornerBottomRight, r - 4, b + 3);

        void Sample(Microsoft.UI.Xaml.Shapes.Path cap, double x, double y)
        {
            var colour = Look.GroundSampler.Colour(origin.X + (int)Math.Round(x * scale), origin.Y + (int)Math.Round(y * scale), 2, 2);
            if (colour is not { } c) return;
            if (cap.Fill is SolidColorBrush { Color: var now } && now == c) return;
            cap.Fill = new SolidColorBrush(c);
        }
    }

    // ------------------------------------------------------------ text that suits the ground

    /// The mode the column and the frame are drawn in: the window's own, except on
    /// glass, where it is whichever reads on what actually shows through (dark
    /// text over a light desk, light text over a dark one).
    ElementTheme _chromeTheme;
    Microsoft.UI.Dispatching.DispatcherQueueTimer? _groundTimer;
    Microsoft.UI.Dispatching.DispatcherQueueTimer? _movedTimer;

    ElementTheme ChromeTheme => _chromeTheme == ElementTheme.Default ? Root.ActualTheme : _chromeTheme;

    /// On Mica and glass, looks at the ground now and then (only while the window
    /// is in front, so nothing on top of it is mistaken for it), for the corners'
    /// caps and, on glass, the column's text. On a solid ground there's no need.
    void FollowGround()
    {
        if (!LookNow.IsGlass) SetChromeTheme(Root.ActualTheme);
        if (LookNow.GroundNow == "solid")
        {
            _groundTimer?.Stop();
            return;
        }
        if (_groundTimer is null)
        {
            _groundTimer = DispatcherQueue.CreateTimer();
            _groundTimer.Interval = TimeSpan.FromSeconds(1.5);
            _groundTimer.Tick += (_, _) => SampleGround();
            // Moved or resized: what is behind has changed; look again once it settles.
            var moved = _movedTimer = DispatcherQueue.CreateTimer();
            moved.Interval = TimeSpan.FromMilliseconds(250);
            moved.IsRepeating = false;
            moved.Tick += (_, _) => SampleGround();
            AppWindow.Changed += (_, e) =>
            {
                if (e.DidPositionChange || e.DidSizeChange) { moved.Stop(); moved.Start(); }
            };
            Activated += (_, e) =>
            {
                if (e.WindowActivationState != WindowActivationState.Deactivated) moved.Start();
            };
        }
        _groundTimer.Start();
        DispatcherQueue.TryEnqueue(SampleGround);
    }

    void SampleGround()
    {
        if (LookNow.GroundNow == "solid" || Root.XamlRoot is not { } xamlRoot) return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (GetForegroundWindow() != hwnd) return;
        double scale = xamlRoot.RasterizationScale;
        SampleCorners(hwnd, scale);
        if (!LookNow.IsGlass) return;
        // The column if it's out, else the strip above the page: where the text is.
        FrameworkElement area = Sidebar.Visibility == Visibility.Visible && Sidebar.ActualWidth > 0 ? Sidebar
            : TopBar.Visibility == Visibility.Visible ? TopBar : TitleStrip;
        if (area.ActualWidth <= 0 || area.ActualHeight <= 0) return;
        var bounds = area.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, area.ActualWidth, area.ActualHeight));
        var origin = new NativePoint();
        ClientToScreen(hwnd, ref origin);
        var luminance = Look.GroundSampler.Luminance(origin.X + (int)(bounds.X * scale), origin.Y + (int)(bounds.Y * scale),
            (int)(bounds.Width * scale), (int)(bounds.Height * scale));
        if (luminance is not { } y) return;
        // Black and white text read equally well at 0.18; a margin either side, so
        // a ground near the middle doesn't flick between the two.
        var now = ChromeTheme;
        if (now == ElementTheme.Dark && y > 0.26) SetChromeTheme(ElementTheme.Light);
        else if (now == ElementTheme.Light && y < 0.12) SetChromeTheme(ElementTheme.Dark);
    }

    void SetChromeTheme(ElementTheme theme)
    {
        if (theme == ChromeTheme && _chromeTheme != ElementTheme.Default) return;
        _chromeTheme = theme;
        Sidebar.RequestedTheme = TitleStrip.RequestedTheme = TopBar.RequestedTheme = BookmarksBar.RequestedTheme = theme;
        StyleAddressField();
        UpdateCaptionColors();
        UpdateStar();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct NativePoint { public int X, Y; }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ClientToScreen(nint hwnd, ref NativePoint point);

    // ------------------------------------------------------------ tab rows

    /// Roomier rows and titles in the column (Settings › Window › Roomier tabs);
    /// as a strip of icons, each row a 44 wide tile like a pinned tab, its icon
    /// in the middle. The row you're on has its title in semibold.
    void StyleTabRow(ListViewBase list, ListViewItem? item)
    {
        if (item?.ContentTemplateRoot is not Grid row) return;
        bool roomy = LookNow.RoomyTabs && list == TabsView;
        bool iconsOnly = _iconsOnly && list == TabsView;
        row.Height = iconsOnly ? 36 : roomy ? 42 : 34;
        item.MinHeight = iconsOnly ? 36 : roomy ? 42 : 34;
        item.Padding = iconsOnly ? new Thickness(0) : new Thickness(8, 0, 4, 0);
        // A row is at least 88 wide by default: wider than the strip, which would push its icon off.
        if (iconsOnly) item.MinWidth = 0; else item.ClearValue(FrameworkElement.MinWidthProperty);
        item.HorizontalContentAlignment = iconsOnly ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        item.CornerRadius = new CornerRadius(iconsOnly ? 8 : 4);
        row.Padding = iconsOnly ? new Thickness(0) : new Thickness(2, 0, 0, 0);
        row.HorizontalAlignment = iconsOnly ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        if (FindTagged(row, "title") is TextBlock title)
        {
            title.FontSize = roomy ? 14.5 : 13;
            // A strip of icons: the title (and what goes with it) and the close button go.
            if (title.Parent is UIElement titleRow) titleRow.Visibility = iconsOnly ? Visibility.Collapsed : Visibility.Visible;
        }
        if (row.ColumnDefinitions.Count == 3)
        {
            row.ColumnDefinitions[1].Width = iconsOnly ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            row.ColumnDefinitions[2].Width = iconsOnly ? new GridLength(0) : GridLength.Auto;
            row.ColumnSpacing = iconsOnly ? 0 : 8;
        }
        Look.Selection.Mark(item, item.IsSelected);
    }

    void RestyleTabRows()
    {
        for (int i = 0; i < TabsView.Items.Count; i++)
            StyleTabRow(TabsView, TabsView.ContainerFromIndex(i) as ListViewItem);
        // Pinned tiles fill a strip of icons exactly: no gap to their right there.
        for (int i = 0; i < PinnedView.Items.Count; i++)
            if (PinnedView.ContainerFromIndex(i) is GridViewItem tile)
                tile.Margin = _iconsOnly ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 4, 4);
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
        _awayTurn++;
        _ = Look.Motion.SlideIn(Sidebar, -24, 260);
    }

    /// Counts the side's comings and goings at the edge, so one that slides off
    /// doesn't put away a side the pointer has brought back meanwhile.
    int _awayTurn;

    void OnSidebarPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _sidebarAwayTimer?.Stop();
        if (_sidebarAtEdge && _sidebarLeaving)
        {
            // Caught on its way off: back it comes.
            _sidebarLeaving = false;
            _awayTurn++;
            _ = Look.Motion.SlideIn(Sidebar, -12, 220);
        }
    }

    bool _sidebarLeaving;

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
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            // Not while you're typing in its field.
            if (FocusedElement() is TextBox box && IsInAddressBox(box)) return;
            int turn = ++_awayTurn;
            _sidebarLeaving = true;
            await Look.Motion.SlideOut(Sidebar, -24, 0, 170);
            if (turn != _awayTurn) return;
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
        _sidebarLeaving = false;
        _awayTurn++;
        Look.Motion.Rest(Sidebar);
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
