using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Dungaw.Store;
using Dungaw.Tabs;

namespace Dungaw;

/// How the window looks (Settings › Appearance and after), as Search has it: glass or Mica,
/// the page as a card or edge to edge, the tab bar's height, roomier tabs, the
/// navigation buttons, and the folded side coming out at the window's edge.
public sealed partial class MainWindow
{
    LookPrefs LookNow => _state.Settings.Look;

    /// The ground under the column and the page (Settings › Appearance › Window): solid,
    /// Mica, frosted glass or clear glass, the grain on glass, and the space's
    /// colour in it.
    void ApplyBackdrop()
    {
        var look = LookNow;
        var accent = Look.Palette.Parse(_space.Accent);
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
        // Panels, fields, flyouts and the dim behind a panel follow the ground.
        Look.GlassLook.Apply(look.GroundNow, accent, look.GlassClear, LookPrefs.GrainOpacity(look.GlassGrain));
        RedressPanelWindows();
        if (_sidebarAtEdge) DressSidebarGround();
        StyleAddressField();
        Look.Palette.TintText(accent);
        Look.Palette.TintPrivate(accent);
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
        ShowSidebarGrip(top, folded);
        _pageMargin = !look.PageCard ? new Thickness(0)
            : top ? new Thickness(8, 4, 8, 8) : away ? new Thickness(8, 0, 8, 8) : new Thickness(0, 0, 8, 8);
        FillBookmarksBar();
        ShowBookmarksBar();

        // Two rows up top: the tabs, then the toolbar; both a little lower when compact.
        TopStrip.Height = look.CompactTabBar ? 34 : 38;
        TopStrip.Padding = new Thickness(TopStrip.Padding.Left, look.CompactTabBar ? 2 : 4, 0, 0);
        TopToolbar.Height = look.CompactTabBar ? 36 : 40;
        PlaceWindowButtons(top);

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

    /// The page as a card has round corners: the card, its outline, and the page
    /// itself (Pages clips the page's own picture to them). Square in full screen.
    void ClipPage()
    {
        bool round = LookNow.PageCard && AppWindow.Presenter.Kind != Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen;
        _cardRound = round;
        ShowCardSurface();
        _pages.SetCard(round);
        // The frame round the page and the page's host stay square, and what in
        // them should be round is cut on its own: a round corner on either of
        // them cuts the page's place in the window too, smoothly, round the page's
        // own hard cut, and a pale fringe showed along it (see Pages.CardRadius).
        PageSurface.CornerRadius = new CornerRadius(CardCorner);
        RoundFrameParts();
    }

    /// The card's corners now: PageCorner (Design.xaml), or square.
    double CardCorner => _cardRound ? 8 : 0;

    bool _cardRound, _pageCovered;

    /// The card's surface and its outline show behind a blank tab (or a page whose
    /// colour isn't known yet), not under a page on its own colour (Pages.Covered).
    void ShowCardSurface()
    {
        PageSurface.Visibility = _pageCovered ? Visibility.Collapsed : Visibility.Visible;
        PageEdge.Visibility = _cardRound && !_pageCovered ? Visibility.Visible : Visibility.Collapsed;
    }

    /// What the card shows of its own over its whole area (the picture behind a
    /// blank tab, the loading bar along its top) is cut to its corners too; the
    /// card's round background doesn't cut what is on it.
    void RoundFrameParts()
    {
        float w = (float)PageFrame.ActualWidth, h = (float)PageFrame.ActualHeight;
        float r = (float)CardCorner;
        foreach (var part in new UIElement[] { WallImage, LoadingBar })
            Look.RoundClip.Set(Look.Motion.HandOut(part), w, h, r);
    }

    /// The colour on screen at a point in the window, for Pages (a darkened page's
    /// own colour): only while the window is in front, so nothing over it is read.
    Windows.UI.Color? ScreenColourAt(Windows.Foundation.Point at)
    {
        if (Root.XamlRoot is not { } xamlRoot) return null;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (GetForegroundWindow() != hwnd) return null;
        double scale = xamlRoot.RasterizationScale;
        var origin = new NativePoint();
        ClientToScreen(hwnd, ref origin);
        return Look.GroundSampler.Colour(origin.X + (int)Math.Round(at.X * scale), origin.Y + (int)Math.Round(at.Y * scale), 2, 2);
    }

    // ------------------------------------------------------------ text that suits the ground

    /// The mode the column and the frame are drawn in: the window's own, except on
    /// glass, where it is whichever reads on what actually shows through (dark
    /// text over a light desk, light text over a dark one).
    ElementTheme _chromeTheme;
    Microsoft.UI.Dispatching.DispatcherQueueTimer? _groundTimer;
    Look.Debounce? _moved;

    ElementTheme ChromeTheme => _chromeTheme == ElementTheme.Default ? Root.ActualTheme : _chromeTheme;

    /// On glass, looks at the ground now and then (only while the window is in
    /// front, so nothing on top of it is mistaken for it), for the column's text.
    /// On a solid ground or Mica there's no need.
    void FollowGround()
    {
        if (!LookNow.IsGlass)
        {
            SetChromeTheme(Root.ActualTheme);
            _groundTimer?.Stop();
            return;
        }
        if (_groundTimer is null)
        {
            _groundTimer = DispatcherQueue.CreateTimer();
            _groundTimer.Interval = TimeSpan.FromSeconds(1.5);
            _groundTimer.Tick += (_, _) => SampleGround();
            // Moved or resized: what is behind has changed; look again once it settles.
            var moved = _moved = new Look.Debounce(DispatcherQueue, 250, SampleGround);
            AppWindow.Changed += (_, e) =>
            {
                if (e.DidPositionChange || e.DidSizeChange) moved.Poke();
            };
            Activated += (_, e) =>
            {
                // In the background there's nothing to look at, so nothing to wake up for.
                if (e.WindowActivationState == WindowActivationState.Deactivated) _groundTimer.Stop();
                else if (LookNow.IsGlass) { _groundTimer.Start(); moved.Poke(); }
            };
        }
        _groundTimer.Start();
        DispatcherQueue.TryEnqueue(SampleGround);
    }

    void SampleGround()
    {
        if (!LookNow.IsGlass || Root.XamlRoot is not { } xamlRoot) return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (GetForegroundWindow() != hwnd) return;
        double scale = xamlRoot.RasterizationScale;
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
        WindowButtons.RequestedTheme = theme;
        StyleAddressField();
        UpdateCaptionColors();
        UpdateStar();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct NativePoint { public int X, Y; }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ClientToScreen(nint hwnd, ref NativePoint point);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetCursorPos(out NativePoint point);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ScreenToClient(nint hwnd, ref NativePoint point);

    /// Where the pointer is in the window, in its own units, wherever it is on screen.
    Windows.Foundation.Point? PointerInWindow()
    {
        if (Root.XamlRoot is not { } xamlRoot || !GetCursorPos(out var at)) return null;
        if (!ScreenToClient(WinRT.Interop.WindowNative.GetWindowHandle(this), ref at)) return null;
        double scale = xamlRoot.RasterizationScale;
        return new Windows.Foundation.Point(at.X / scale, at.Y / scale);
    }

    // ------------------------------------------------------------ tab rows

    /// Roomier rows and titles in the column (Settings › Tabs and sidebar › Roomier tabs);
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
        // As wide as a pinned tile in a strip, so the icon shares the tiles' middle.
        if (iconsOnly) row.Width = 44; else row.ClearValue(FrameworkElement.WidthProperty);
        row.HorizontalAlignment = iconsOnly ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        if (Look.VisualTree.FindChild<TextBlock>(row, t => t.Tag is "title") is { } title)
        {
            title.FontSize = roomy ? 14.5 : 13;
            // A strip of icons: the title (and what goes with it) and the close button go.
            if (title.Parent is UIElement titleRow) titleRow.Visibility = iconsOnly ? Visibility.Collapsed : Visibility.Visible;
        }
        // The icon, title, speaker and close cells: in a strip only the icon keeps
        // room, with no spacing or padding left over to push it off the middle
        // (empty columns still count their spacing).
        if (Look.VisualTree.FindChild<Grid>(row, g => g.Tag is "cells") is { ColumnDefinitions.Count: 4 } cells)
        {
            cells.ColumnDefinitions[1].Width = iconsOnly ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            cells.ColumnDefinitions[2].Width = cells.ColumnDefinitions[3].Width = iconsOnly ? new GridLength(0) : GridLength.Auto;
            cells.ColumnSpacing = iconsOnly ? 0 : 8;
            cells.Padding = iconsOnly ? new Thickness(0) : new Thickness(2, 0, 0, 0);
            if (iconsOnly) cells.Width = 16; else cells.ClearValue(FrameworkElement.WidthProperty);
            cells.HorizontalAlignment = iconsOnly ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        }
        Look.Selection.Mark(item, item.IsSelected);
        HookTabHover(list, item);
    }

    readonly HashSet<ListViewItem> _hoverHooked = [];
    Tab? _hoveredTab;

    /// A row under the pointer shows its close button, so a tab can be closed
    /// without choosing it first. One tab at a time: rows are reused as the list
    /// scrolls, so the tab hovered is kept here, not by the row.
    void HookTabHover(ListViewBase list, ListViewItem item)
    {
        if (!_hoverHooked.Add(item)) return;
        item.PointerEntered += (_, _) =>
        {
            // Not in the strip of icons: no room for it there.
            if (item.Content is not Tab tab || (_iconsOnly && list == TabsView)) return;
            if (_hoveredTab is { } before && before != tab) before.IsHovered = false;
            _hoveredTab = tab;
            bool wasShown = tab.ShowClose;
            tab.IsHovered = true;
            if (!wasShown && item.ContentTemplateRoot is FrameworkElement row
                && Look.VisualTree.FindChild<Button>(row, b => b.Tag is "close") is { } close)
                _ = Look.Motion.FadeIn(close, Look.Motion.Quick);
        };
        void Left(object sender, PointerRoutedEventArgs e)
        {
            if (_hoveredTab is null) return;
            _hoveredTab.IsHovered = false;
            _hoveredTab = null;
        }
        item.PointerExited += Left;
        item.PointerCanceled += Left;
        item.PointerCaptureLost += Left;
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


    // ------------------------------------------------------------ the side at the edge

    bool _sidebarAtEdge;
    Look.Debounce? _sidebarAway;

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
        Canvas.SetZIndex(FoldedNavSlot, 16); // back, forward and reload stay put, over it
        DressSidebarGround();
        SidebarGround.Visibility = Visibility.Visible;
        Sidebar.Visibility = Visibility.Visible;
        // The drag area above the page starts past it, so its buttons take clicks.
        TitleStrip.Margin = new Thickness(_state.Settings.SidebarWidth, 0, 0, 0);
        SyncSelection();
        _awayTurn++;
        _ = Look.Motion.SlideIn(Sidebar, -24, 260);
    }

    /// The side out over the page: Mica on a Mica window, as the column is; solid on
    /// a solid window and on glass (glass can't see the page under it).
    void DressSidebarGround()
    {
        bool mica = LookNow.GroundNow == "mica" && Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported();
        if (mica && SidebarMica.SystemBackdrop is not MicaBackdrop) SidebarMica.SystemBackdrop = new MicaBackdrop();
        else if (!mica) SidebarMica.SystemBackdrop = null;
        SidebarMica.Visibility = mica ? Visibility.Visible : Visibility.Collapsed;
    }

    /// Counts the side's comings and goings at the edge, so one that slides off
    /// doesn't put away a side the pointer has brought back meanwhile.
    int _awayTurn;

    void OnSidebarPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _sidebarAway?.Cancel();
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
        _sidebarAway ??= new Look.Debounce(DispatcherQueue, 350, SendSidebarAway);
        _sidebarAway.Poke();
    }

    async void SendSidebarAway()
    {
        // Not while you're typing in its address bar.
        if (AddressHasKeyboard) return;
        // Not while something it opened is open (a tab's menu, its submenus, Control
        // volume) or the pointer is back on it: those live outside it, so going to
        // them looked like leaving. Asked again in a moment, until both are done.
        if (SidebarHeld())
        {
            _sidebarAway?.Poke();
            return;
        }
        int turn = ++_awayTurn;
        _sidebarLeaving = true;
        await Look.Motion.SlideOut(Sidebar, -24, 0, 170);
        if (turn != _awayTurn) return;
        PutSidebarAway();
    }

    /// A menu or flyout is open (tooltips don't count), or the pointer is over the side.
    bool SidebarHeld()
    {
        if (Root.XamlRoot is not { } xamlRoot) return false;
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
            if (popup.IsOpen && popup.Child is not ToolTip) return true;
        if (PointerInWindow() is not { } at || Sidebar.ActualWidth <= 0) return false;
        var bounds = Sidebar.TransformToVisual(Root)
            .TransformBounds(new Windows.Foundation.Rect(0, 0, Sidebar.ActualWidth, Sidebar.ActualHeight));
        return bounds.Contains(at);
    }

    /// The side back in its column (or folded away, as ApplyLayout left it).
    void PutSidebarAway()
    {
        _sidebarAway?.Cancel();
        if (!_sidebarAtEdge) return;
        KeyboardOutOfSidebar();
        _sidebarAtEdge = false;
        _sidebarLeaving = false;
        _awayTurn++;
        Look.Motion.Rest(Sidebar);
        Grid.SetColumnSpan(Sidebar, 1);
        Sidebar.Width = double.NaN;
        Sidebar.HorizontalAlignment = HorizontalAlignment.Stretch;
        Canvas.SetZIndex(Sidebar, 0);
        Canvas.SetZIndex(FoldedNavSlot, 0);
        SidebarGround.Visibility = Visibility.Collapsed;
        TitleStrip.Margin = new Thickness(0);
        bool folded = _state.Settings.SidebarFolded && !_state.Settings.TabsOnTop;
        Sidebar.Visibility = folded || _state.Settings.TabsOnTop ? Visibility.Collapsed : Visibility.Visible;
    }
}
