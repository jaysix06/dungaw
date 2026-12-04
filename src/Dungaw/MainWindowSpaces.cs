using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Dungaw.Tabs;
using Windows.ApplicationModel.DataTransfer;

namespace Dungaw;

/// What the column does as Search has it: a sideways swipe over the tabs goes to
/// the next or previous space, a tab dragged among the pinned ones is pinned (one
/// dragged back down among the tabs, unpinned), and a tab dropped on a space's
/// button moves to that space.
public sealed partial class MainWindow
{
    // ------------------------------------------------------------ swipe between spaces

    // The swiper is a sideways scroller three columns wide: the previous space,
    // this one, the next. A swipe (two fingers on a touchpad, a finger on a touch
    // screen, a sideways wheel) snaps to a neighbour, which then becomes the space
    // in the middle. The tab list inside scrolls up and down as before; sideways
    // movement is handed out to the swiper.

    bool _recentering;
    /// The swiper's width when it was last put back in the middle. A view change
    /// at any other width is the column being resized (Ctrl+S to a strip of
    /// icons, say), which clamps the scroll position: not a swipe.
    double _swiperWidth;

    /// Until when a view change counts as a swipe: only after a hand moved it (a
    /// touchpad or touch pan, a sideways wheel), never after layout moved it.
    DateTime _swipeUntil;
    bool _swiping;

    void SetUpSwiper()
    {
        SpaceSwiper.DirectManipulationStarted += (_, _) => _swiping = true;
        SpaceSwiper.DirectManipulationCompleted += (_, _) =>
        {
            _swiping = false;
            _swipeUntil = DateTime.UtcNow.AddMilliseconds(600);
        };
        SpaceSwiper.AddHandler(UIElement.PointerWheelChangedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => _swipeUntil = DateTime.UtcNow.AddSeconds(1)), true);
    }

    bool HandMovedSwiper => _swiping || DateTime.UtcNow < _swipeUntil;

    void OnSpaceSwiperSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double width = e.NewSize.Width;
        if (width <= 0) return;
        _recentering = true;
        SwipePrevious.Width = SpacePage.Width = SwipeNext.Width = width;
        _recentering = false;
        RecenterSwiper();
        // The extent changes once the pages have been laid out at their new width.
        DispatcherQueue.TryEnqueue(RecenterSwiper);
    }

    /// The space in front back in the middle, without moving anything on screen.
    void RecenterSwiper()
    {
        double width = SpaceSwiper.ActualWidth;
        double offset = SwipePrevious.Visibility == Visibility.Visible ? width : 0;
        _swiperWidth = width;
        if (Math.Abs(SpaceSwiper.HorizontalOffset - offset) < 0.5) return;
        _recentering = true;
        SpaceSwiper.ChangeView(offset, null, null, disableAnimation: true);
        _recentering = false;
    }

    void OnSpaceSwiperViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (e.IsIntermediate || _recentering || _spaces.Count < 2 || _iconsOnly) return;
        double width = SpaceSwiper.ActualWidth, offset = SpaceSwiper.HorizontalOffset;
        if (width <= 0) return;
        if (!HandMovedSwiper || Math.Abs(width - _swiperWidth) > 0.5 || Math.Abs(SpacePage.Width - width) > 0.5)
        {
            // Resized, not swiped: stay on this space.
            RecenterSwiper();
            return;
        }
        int step = offset < width * 0.5 ? -1 : offset > width * 1.5 ? 1 : 0;
        if (step != 0) SwitchSpaceBy(step, swiped: true);
        RecenterSwiper();
    }

    /// The neighbours either side, as a swipe shows them coming; with one space
    /// there is nothing to swipe to.
    void UpdateSwipeNeighbours()
    {
        // Nothing to swipe to with one space, and no room to swipe in a strip of icons.
        bool many = _spaces.Count > 1 && !_iconsOnly;
        var side = many ? Visibility.Visible : Visibility.Collapsed;
        SwipePrevious.Visibility = SwipeNext.Visibility = side;
        SpaceSwiper.HorizontalScrollMode = many ? ScrollMode.Enabled : ScrollMode.Disabled;
        if (many)
        {
            int i = _spaces.IndexOf(_space);
            Space previous = _spaces[(i - 1 + _spaces.Count) % _spaces.Count], next = _spaces[(i + 1) % _spaces.Count];
            ShowNeighbour(previous, SwipePreviousIcon, SwipePreviousName);
            ShowNeighbour(next, SwipeNextIcon, SwipeNextName);
        }
        DispatcherQueue.TryEnqueue(RecenterSwiper);
    }

    static void ShowNeighbour(Space space, FontIcon icon, TextBlock name)
    {
        icon.Glyph = space.Icon;
        icon.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Look.Palette.Parse(space.Accent));
        name.Text = space.Name;
    }

    // ------------------------------------------------------------ drag to pin

    /// While a tab is dragged: somewhere to drop it to pin it, even with nothing pinned yet.
    void ShowPinDropZone(bool dragging) =>
        Look.Motion.Toggle(PinDropZone, dragging && !_space.IsLocked && _tabs.Pinned.Count == 0
            && _draggedTab is { } t && (!t.IsPinned || HomeOf(t) != _space),
            e => Look.Motion.FadeUp(e, 0, -6, 260), 160);

    void OnPinDragOver(object sender, DragEventArgs e)
    {
        if (_dragSwitched) { AcceptHere(e); return; }
        if (_draggedTab is not { IsPinned: false }) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = "Pin";
        e.Handled = true;
    }

    void OnPinDrop(object sender, DragEventArgs e)
    {
        int at = ReferenceEquals(sender, PinnedView) ? DropIndex(PinnedView, e, across: true) : _tabs.Pinned.Count;
        if (_dragSwitched) { DropHere(e, pinned: true, at); return; }
        if (_draggedTab is not { IsPinned: false } tab) return;
        _draggedTab = null;
        ShowPinDropZone(false);
        _tabs.SetPinned(tab, true, at);
        SyncSelection();
        e.Handled = true;
    }

    void OnTabsDragOver(object sender, DragEventArgs e)
    {
        if (_dragSwitched) { AcceptHere(e); return; }
        if (_draggedTab is not { IsPinned: true }) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = "Unpin";
        e.Handled = true;
    }

    void OnTabsDrop(object sender, DragEventArgs e)
    {
        int at = DropIndex(TabsView, e, across: false);
        if (_dragSwitched) { DropHere(e, pinned: false, at); return; }
        if (_draggedTab is not { IsPinned: true } tab) return;
        _draggedTab = null;
        _tabs.SetPinned(tab, false, at);
        SyncSelection();
        e.Handled = true;
    }

    /// Where among a list's items a drop lands: before the first item it's above
    /// (or, in the pinned tiles, which run across, to the left of).
    static int DropIndex(ListViewBase list, DragEventArgs e, bool across)
    {
        int count = list.Items.Count;
        for (int i = 0; i < count; i++)
        {
            if (list.ContainerFromIndex(i) is not FrameworkElement item) continue;
            var p = e.GetPosition(item);
            if (p.Y < 0) return i;
            if (across ? p.Y < item.ActualHeight && p.X < item.ActualWidth / 2 : p.Y < item.ActualHeight / 2) return i;
        }
        return count;
    }

    // ------------------------------------------------------------ move to another space

    // Three ways: drop a tab on a space's button; "Move to space ›" in its menu; or
    // while dragging it, scroll over the side to go to another space (MainWindowDragWheel)
    // and drop it among that space's tabs, its pins, or on its page to split.

    /// The space a tab is in: the one in front if it's in the column, else the one
    /// out of sight that keeps it (the front space's own lists are stale until it's left).
    Space? HomeOf(Tab tab) =>
        _tabs.All.Contains(tab) ? _space : _spaces.FirstOrDefault(s => s != _space && s.All.Contains(tab));

    static Space? SpaceOf(object sender) => (sender as FrameworkElement)?.DataContext as Space;

    bool CanMoveTo(Space? space) =>
        _draggedTab is { } tab && space is not null && HomeOf(tab) is { } home && space != home;

    void OnSpaceDragEnter(object sender, DragEventArgs e)
    {
        if (sender is not Button button || !CanMoveTo(SpaceOf(sender))) return;
        button.Background = Look.Palette.Brush("ListViewItemBackgroundSelected");
        _ = Look.Motion.Pop(button, 0, 0.9f);
    }

    void OnSpaceDragLeave(object sender, DragEventArgs e)
    {
        if (sender is Button button && SpaceOf(sender) is { } space) button.Background = space.BackBrush;
    }

    void OnSpaceDragOver(object sender, DragEventArgs e)
    {
        if (SpaceOf(sender) is not { } space || !CanMoveTo(space)) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = "Move to " + space.Name;
        e.DragUIOverride.IsGlyphVisible = false;
        e.Handled = true;
    }

    void OnSpaceDrop(object sender, DragEventArgs e)
    {
        var space = SpaceOf(sender);
        if (space is null || !CanMoveTo(space) || _draggedTab is not { } tab) return;
        EndTabDrag();
        if (sender is Button button) button.Background = space.BackBrush;
        e.Handled = true;
        MoveTabToSpace(tab, space);
    }

    /// After scrolling to another space mid-drag, the column takes the tab wherever it
    /// lands (the list's own reordering is off: it would move the wrong row).
    void AcceptHere(DragEventArgs e)
    {
        if (_draggedTab is not { } tab || _space.IsLocked) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = HomeOf(tab) == _space ? "Move here" : "Move to " + _space.Name;
        e.DragUIOverride.IsGlyphVisible = false;
        e.Handled = true;
    }

    void DropHere(DragEventArgs e, bool pinned, int at)
    {
        e.Handled = true;
        if (_draggedTab is not { } tab || _space.IsLocked) return;
        EndTabDrag();
        BringHere(tab, pinned, at);
    }

    /// The tab into the column of the space in front, pinned or not, at a place in
    /// it (from its own space if it's elsewhere); the tab as it now lives here.
    Tab? BringHere(Tab tab, bool pinned, int at)
    {
        if (_space.IsLocked || HomeOf(tab) is not { } home) return null;
        if (home == _space)
        {
            _tabs.Attach(tab, pinned, at);
            SyncSelection();
            return tab;
        }
        var (moved, same) = Uproot(tab, home, _space);
        _tabs.Attach(moved, pinned, at);
        SyncSelection();
        ShowNotice(same ? $"Moved to {_space.Name}." : $"Moved to {_space.Name}. It opens here with this space's sign-ins.");
        _state.SessionChanged();
        return moved;
    }

    /// Takes a tab out of its space for target: the tab itself, or (when target
    /// has sign-ins of its own) its address afresh in target's profile, as a page
    /// can't change profile once it's made.
    (Tab Tab, bool Same) Uproot(Tab tab, Space home, Space target)
    {
        if (home == _space && _tabs.All.Contains(tab)) _tabs.Detach(tab);
        else
        {
            if (tab.Partner is { } partner) { partner.Partner = null; tab.Partner = null; }
            home.Normal.Remove(tab);
            home.Pinned.Remove(tab);
            if (home.Selected == tab) home.Selected = home.All.FirstOrDefault();
        }
        // A private tab of its own (not a private space's) keeps its own profile,
        // anywhere but in a private space.
        bool ownPrivate = tab.IsPrivate && tab.ProfileName != home.Profile && !target.Private;
        bool same = ownPrivate || tab.ProfileName == target.Profile && tab.IsPrivate == target.Private;
        if (same) return (tab, true);
        _pages.Remove(tab);
        return (new Tab(tab.Url, tab.Title, tab.IsPinned, target.Private, target.Profile) { Icon = tab.Icon }, false);
    }

    /// A tab into another space: its button or the menu. Its row slides out first
    /// when it's in the column.
    async void MoveTabToSpace(Tab tab, Space target)
    {
        if (HomeOf(tab) is not { } home || home == target || !_leaving.Add(tab)) return;
        try
        {
            if (home == _space)
            {
                if (tab.IsSplit) _tabs.Unsplit(tab);
                _tabs.SelectAway(tab);
                if (Look.Motion.On && !tab.IsPinned && TabsList.ContainerFromItem(tab) is SelectorItem { ContentTemplateRoot: UIElement row })
                    await Look.Motion.SlideOut(row, _state.Settings.TabsOnTop ? 0 : -16, _state.Settings.TabsOnTop ? -8 : 0, 150);
            }
            if (HomeOf(tab) != home || !_spaces.Contains(target)) return;
            var (moved, same) = Uproot(tab, home, target);
            if (target == _space && !_space.IsLocked)
            {
                _tabs.Attach(moved, moved.IsPinned, moved.IsPinned ? _tabs.Pinned.Count : _tabs.Normal.Count);
                SyncSelection();
            }
            else
            {
                (moved.IsPinned ? target.Pinned : target.Normal).Add(moved);
                target.Selected ??= moved;
            }

            if (SpacesView.ContainerFromItem(target) is ContentPresenter { Content: not null } holder
                && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(holder) > 0
                && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(holder, 0) is UIElement button)
                _ = Look.Motion.Pop(button, 0, 0.8f);
            ShowNotice(same ? $"Moved to {target.Name}." : $"Moved to {target.Name}. It opens there with that space's sign-ins.");
            if (_tabs.Count == 0 && !_space.IsLocked) NewTab();
            _state.SessionChanged();
        }
        finally
        {
            _leaving.Remove(tab);
        }
    }
}
