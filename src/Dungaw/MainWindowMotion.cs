using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Dungaw.Look;
using Dungaw.Tabs;

namespace Dungaw;

/// How things come and go in the window, all with Motion (the welcome's
/// motion): panels rise over a fading scrim, tabs arrive and leave, the side
/// slides, notes drift up. Only the window's own parts move: a page can't be
/// faded or clipped, so the page itself never does.
public sealed partial class MainWindow
{
    /// The one tab that has just come into the row: its row (or tile) fades in as
    /// it appears. Every other row the lists lay out, or lay out again, stays put.
    Tab? _arriving;

    void SetUpMotion()
    {
        _tabs.Added += tab => _arriving = tab;
        _tabs.Pinned.CollectionChanged += (_, _) => UpdatePinSeparator();
        Selection.BoldSelected(TabsView);
        Selection.BoldSelected(TopTabsView);

        // The page's width is checked after anything that resizes it.
        AppWindow.Changed += (_, e) => { if (e.DidSizeChange) _pages.ResyncSoon(); };
        Root.Loaded += (_, _) =>
        {
            if (Root.XamlRoot is { } root) root.Changed += (_, _) => _pages.ResyncSoon();
        };
        PageHost.SizeChanged += (_, _) => _pages.ResyncSoon();
    }

    // ------------------------------------------------------------ tabs

    void OnTabContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.ItemContainer is not SelectorItem item) return;
        if (sender == PinnedView) item.Margin = _iconsOnly ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 4, 4);
        // Across the top tabs share the strip's width; pinned ones are a little lower, to fit it.
        if (sender == TopTabsView && item is ListViewItem topTab) SizeTopTab(topTab);
        if (sender == TopPinnedView && item.ContentTemplateRoot is FrameworkElement pin) { pin.Width = 40; pin.Height = 32; }
        // Rows below one that comes or goes slide to their new places.
        Motion.Glide(item);
        if (item.ContentTemplateRoot is not FrameworkElement row) return;
        bool tile = sender == PinnedView || sender == TopPinnedView;
        if (tile) { Lift.SetOn(row, true); TintOnHover(row); }
        // Across the top the halves of a split sit side by side, so no shared box there.
        if (HoverReveal.Find<Border>(row, "splitbox") is { } box) box.Opacity = sender == TopTabsView ? 0 : 1;
        if (args.Item is Tab tab && tab == _arriving)
        {
            _arriving = null;
            _ = tile ? Motion.Pop(row, 0, 0.7f) : Motion.FadeUp(row, 0, 8, 320);
        }
        else Motion.Rest(row);
    }

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, UIElement> _tints = new();

    /// A pinned tile's tint (the part of its template tagged "hover") fades in
    /// under the pointer. It is inside the tile, so it grows with the tile's
    /// spring; a square of the list's own behind it would stay put and show round it.
    void TintOnHover(FrameworkElement tile)
    {
        if (_tints.TryGetValue(tile, out _) || tile is not Panel panel
            || panel.Children.FirstOrDefault(c => c is FrameworkElement { Tag: "hover" }) is not { } tint) return;
        _tints.Add(tile, tint);
        tile.PointerEntered += (_, _) => Motion.FadeTo(tint, 1, Motion.Quick);
        tile.PointerExited += (_, _) => Motion.FadeTo(tint, 0, Motion.Fade);
        tile.PointerCanceled += (_, _) => Motion.FadeTo(tint, 0, Motion.Fade);
    }

    readonly HashSet<Tab> _leaving = [];

    /// A tab (not pinned) leaving: the next one comes to the front at once, the
    /// row slides out, then it closes and the rows below move up.
    async void CloseWithMotion(Tab tab)
    {
        if (!_leaving.Add(tab)) return;
        try
        {
            _tabs.SelectAway(tab);
            if (Motion.On && TabsList.ContainerFromItem(tab) is SelectorItem { ContentTemplateRoot: UIElement row })
                await Motion.SlideOut(row, _state.Settings.TabsOnTop ? 0 : -16, _state.Settings.TabsOnTop ? -8 : 0, 150);
            if (_tabs.All.Contains(tab)) _tabs.Close(tab);
            else
            {
                // Its space went out of sight meanwhile: it closes there, and
                // the other half of its split gets the whole page.
                _tabs.Unsplit(tab);
                foreach (var space in _spaces)
                    if (space.Normal.Remove(tab) | space.Pinned.Remove(tab))
                    {
                        if (space.Selected == tab) space.Selected = space.All.FirstOrDefault();
                        _pages.Remove(tab);
                    }
            }
            if (_tabs.Count == 0) NewTab();
        }
        finally
        {
            _leaving.Remove(tab);
        }
    }

    /// A flyout beside the button it belongs to; at the window's top left when that is
    /// folded away with the side (opened with keys, or it slid back in meanwhile).
    void ShowFrom(Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase flyout, FrameworkElement anchor)
    {
        bool there = anchor.IsLoaded && anchor.XamlRoot is not null && anchor.ActualWidth > 0;
        for (DependencyObject? e = anchor; there && e is not null; e = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(e))
            there = e is not UIElement { Visibility: Visibility.Collapsed };
        if (there) flyout.ShowAt(anchor);
        else flyout.ShowAt(Root, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
        {
            Position = new Windows.Foundation.Point(12, 44),
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft,
        });
    }

    // ------------------------------------------------------------ panels over the window

    /// The dim behind a panel: fades in, or back in if it was on its way out.
    void ShowScrim()
    {
        if (Motion.IsShown(Scrim)) return;
        bool leaving = Scrim.Visibility == Visibility.Visible;
        _ = Motion.Open(Scrim, e =>
        {
            if (!leaving) return Motion.FadeIn(e, Motion.Fade);
            Motion.FadeTo(e, 1, Motion.Fade);
            return Task.CompletedTask;
        });
    }

    /// A panel that has just been opened rises into place, its first rows coming in after it.
    void EnterPanel(FrameworkElement panel)
    {
        _ = Motion.Open(panel, p => Motion.Rise(p));
        void Laid(object? sender, object e)
        {
            panel.LayoutUpdated -= Laid;
            if (VisualTree.FindChild<ListViewBase>(panel) is not { } list) return;
            var rows = new List<UIElement>();
            for (int i = 0; i < Math.Min(8, list.Items.Count); i++)
                if (list.ContainerFromIndex(i) is SelectorItem { ContentTemplateRoot: UIElement row }) rows.Add(row);
                else if (list.ContainerFromIndex(i) is SelectorItem { Content: UIElement content }) rows.Add(content);
            Motion.Stagger(rows, 70, 22, 8, 320);
        }
        panel.LayoutUpdated += Laid;
    }

    /// Every panel goes (it sinks back as it fades), and the scrim unless another is coming.
    void ClosePanels(bool keepScrim)
    {
        foreach (var panel in _panels)
            if (Motion.IsShown(panel)) _ = Motion.Close(panel, p => Motion.Leave(p, Motion.Exit));
        if (!keepScrim) _ = Motion.Close(Scrim, e => Motion.FadeOut(e, Motion.Fade));
    }

    // ------------------------------------------------------------ the side

    /// The page and what sits above it: they move as one when the side changes width.
    UIElement[] PageSide => [TitleStrip, BookmarksBar, PageFrame, PeekOverlay];

    int _foldTurn;

    /// Lets go of what holds the side and the page while they move (true once
    /// they have arrived, false when another fold takes over midway); null when
    /// nothing is moving.
    Action<bool>? _foldHeld;

    /// Ctrl+Q: the side folds away, becomes a strip of icons, or comes back.
    ///
    /// The column changes width once, and then the side and the page glide to
    /// their new places together, on the composition thread. A page is never
    /// resized a frame at a time (it would lay itself out on every frame, and the
    /// engine draws each new size a frame or two late). Growing, the page takes
    /// its new width at once and slides over from where it was, so the part it
    /// hasn't drawn yet starts past the window's edge and is drawn by the time it
    /// comes into view. Shrinking, it keeps its old width while it slides and
    /// takes the new one when it arrives.
    async void ToggleFold()
    {
        if (_state.Settings.TabsOnTop) return;
        bool folding = !_state.Settings.SidebarFolded;
        bool away = folding && !LookNow.FoldToIcons;
        KeyboardOutOfSidebar();

        // Pressed again while still moving: the next move starts from where things are now.
        bool moving = _foldHeld is not null;
        _foldHeld?.Invoke(false);
        _foldHeld = null;
        int turn = ++_foldTurn;
        bool glide = Motion.On && !_sidebarAtEdge;
        bool shown = Sidebar.Visibility == Visibility.Visible;
        double from = SidebarColumn.Width.Value;
        var held = new List<Action<bool>>();

        bool slidingAway = glide && away && shown;
        if (slidingAway)
        {
            // Going away: the side keeps its width, over where the column was, as it slides off.
            Grid.SetColumnSpan(Sidebar, 2);
            Sidebar.Width = from;
            Sidebar.HorizontalAlignment = HorizontalAlignment.Left;
            held.Add(arrived =>
            {
                if (_sidebarAtEdge) return;
                Grid.SetColumnSpan(Sidebar, 1);
                Sidebar.Width = double.NaN;
                Sidebar.HorizontalAlignment = HorizontalAlignment.Stretch;
                if (_state.Settings.SidebarFolded && !_iconsOnly) Sidebar.Visibility = Visibility.Collapsed;
                if (arrived) Motion.Rest(Sidebar);
            });
        }

        // The field above the page is centred on the window, so it mostly ends where
        // it was: where it is now, to move it only by as much as it really moves.
        bool titleField = glide && _addressPlace == AddressPlace.Title && TitleStrip.Visibility == Visibility.Visible;
        double fieldWas = titleField ? XOf(TitleAddressSlot) : 0;

        _foldedBeforeAddress = false;
        _state.Settings.SidebarFolded = folding;
        _state.SettingsChanged();
        ApplyLayout();

        float fieldShift = 0;
        if (titleField)
        {
            // Laid out and fitted now, in the same frame as the column's new width,
            // so the field never shows a frame at the old place in the new strip.
            Root.UpdateLayout();
            SizeTitleAddress();
            Root.UpdateLayout();
            fieldShift = (float)(fieldWas - XOf(TitleAddressSlot));
        }

        // Back, forward and reload are at the window's top left either way: coming
        // out, the side would carry them in from past the edge, so they stay where
        // they are until it has arrived, then go into it.
        if (glide && !folding && FoldedNavSlot.Visibility != Visibility.Visible)
        {
            MoveNavButtons(FoldedNavButtons);
            FoldedNavSlot.Visibility = Visibility.Visible;
            held.Add(_ =>
            {
                if (_state.Settings.SidebarFolded || _state.Settings.TabsOnTop) return;
                MoveNavButtons(NavButtons);
                FoldedNavSlot.Visibility = Visibility.Collapsed;
            });
        }

        if (!glide)
        {
            if (Sidebar.Visibility != Visibility.Visible || away) { Motion.Rest(Sidebar); return; }
            _ = Motion.SlideIn(Sidebar, folding ? -8 : -16, 280);
            return;
        }

        float shift = (float)(from - SidebarColumn.Width.Value);
        if (slidingAway)
        {
            Sidebar.Visibility = Visibility.Visible;
            _ = Motion.DrawTo(Sidebar, (float)-from);
        }
        else if (!shown && Sidebar.Visibility == Visibility.Visible)
            // Coming back: in from past the window's edge, beside the page. Caught
            // midway out, it turns round from where it is.
            _ = Motion.Carry(Sidebar, moving ? 0 : shift);
        else if (Sidebar.Visibility == Visibility.Visible)
            _ = Motion.SlideIn(Sidebar, folding ? -8 : -16, 280);
        else Motion.Rest(Sidebar);

        if (shift < 0)
        {
            // The page will be narrower: it keeps its width until it gets there.
            var frame = PageFrame.Margin;
            var holding = new Thickness(frame.Left, frame.Top, frame.Right + shift, frame.Bottom);
            PageFrame.Margin = PeekOverlay.Margin = holding;
            held.Add(_ =>
            {
                if (PageFrame.Margin == holding) PageFrame.Margin = frame;
                if (PeekOverlay.Margin == holding) PeekOverlay.Margin = frame;
            });
        }
        if (shift != 0)
            foreach (var e in PageSide)
                _ = Motion.Carry(e, titleField && e == TitleStrip ? fieldShift : shift);

        _foldHeld = arrived => { foreach (var undo in held) undo(arrived); };
        await Task.Delay(Motion.Drawn);
        if (turn != _foldTurn) return;
        _foldHeld?.Invoke(true);
        _foldHeld = null;
    }

    // ------------------------------------------------------------ full screen

    int _fullScreenTurn;

    /// A page takes the whole screen (a video's button) or gives it back.
    ///
    /// Windows doesn't grow a window smoothly: it jumps, shows what was drawn
    /// before at the old size for a frame or two, and the page then draws itself
    /// at the new size a frame or two after that. Nothing that moves with the
    /// window's size can hide that, so the window's content fades out first, the
    /// window changes while nothing is drawn, and the page then settles in at its
    /// new size: from a little smaller going full screen, a little larger coming
    /// back, with the side and the strip above it returning beside it.
    async void SetFullScreen(bool on)
    {
        bool change = on != (AppWindow.Presenter.Kind == Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen);
        int turn = ++_fullScreenTurn;
        bool fade = change && Motion.On;
        if (fade)
        {
            Motion.FadeTo(Root, 0, Motion.Quick);
            await Motion.Wait(Motion.Quick);
            if (turn != _fullScreenTurn) return;
        }
        ApplyFullScreen(on);
        // Placed again once the window and the side have their sizes back: what was
        // measured on the way out mixes the full screen's width with the strip's.
        if (!on) DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, SizeTitleAddress);
        if (!fade) return;
        Motion.FadeTo(Root, 1, 1);
        // A moment's pause, so the page has drawn itself at its new size before it shows.
        _ = Motion.SettleIn(PageFrame, on ? 0.97f : 1.02f, 420, 60);
        if (on) return;
        if (Sidebar.Visibility == Visibility.Visible) _ = Motion.SlideIn(Sidebar, -20, 420, 60);
        foreach (var strip in new UIElement[] { TitleStrip, TopBar, BookmarksBar })
            if (strip.Visibility == Visibility.Visible) _ = Motion.FadeIn(strip, 320, 160);
    }

    /// Where an element sits across the window, as laid out (moves under way aside).
    double XOf(UIElement e) => e.TransformToVisual(Root).TransformPoint(new Windows.Foundation.Point(0, 0)).X;

    /// The sidebar is about to fold, become a strip or slide away with the keyboard
    /// on something in it (a click there leaves it on a button): the page in front
    /// gets it first. Otherwise WinUI hands it to the next control along, the
    /// address bar, which opens as if clicked.
    void KeyboardOutOfSidebar()
    {
        if (AddressHasKeyboard || FocusedElement() is not DependencyObject focused || !VisualTree.IsInside(focused, Sidebar)) return;
        if (_tabs.Selected is { Url.Length: > 0 } tab) _pages.Focus(tab);
    }

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<FlyoutBase, object> _returningKeyboard = new();

    /// A menu or flyout from a tab (its right-click menu, Control volume) closing hands
    /// the keyboard back to where it was, a tab row that may have gone with the side;
    /// WinUI then gives it to the next control along, the address bar, which opens as
    /// if clicked. The page in front gets it instead, unless the address bar had it
    /// before. Safe to call each time the flyout opens.
    void ReturnKeyboardAfter(FlyoutBase flyout)
    {
        if (_returningKeyboard.TryGetValue(flyout, out _)) return;
        _returningKeyboard.Add(flyout, true);
        bool addressBefore = AddressHasKeyboard;
        flyout.Opening += (_, _) => addressBefore = AddressHasKeyboard;
        flyout.Closed += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (addressBefore || _tabs.Selected is not { Url.Length: > 0 } tab) return;
            // Another one took over (the menu's Control volume): that one hands it back.
            if (Root.XamlRoot is { } xamlRoot && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot)
                    .Any(p => p.IsOpen && p.Child is not ToolTip)) return;
            if (AddressHasKeyboard)
            {
                _pages.Focus(tab);
                StyleAddressField();
                AddressLeft();
            }
            else if (FocusedElement() is null) _pages.Focus(tab);
        });
    }
}
