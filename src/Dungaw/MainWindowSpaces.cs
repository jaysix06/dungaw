using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Tabs;
using Windows.ApplicationModel.DataTransfer;

namespace Dungaw;

/// Two things the column does as Search has it: a sideways swipe over the tabs
/// goes to the next or previous space, and a tab dragged among the pinned ones is
/// pinned (one dragged back down among the tabs, unpinned).
public sealed partial class MainWindow
{
    // ------------------------------------------------------------ swipe between spaces

    // The swiper is a sideways scroller three columns wide: the previous space,
    // this one, the next. A swipe (two fingers on a touchpad, a finger on a touch
    // screen, a sideways wheel) snaps to a neighbour, which then becomes the space
    // in the middle. The tab list inside scrolls up and down as before; sideways
    // movement is handed out to the swiper.

    bool _recentering;

    void OnSpaceSwiperSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double width = e.NewSize.Width;
        if (width <= 0) return;
        SwipePrevious.Width = SpacePage.Width = SwipeNext.Width = width;
        RecenterSwiper();
    }

    /// The space in front back in the middle, without moving anything on screen.
    void RecenterSwiper()
    {
        double offset = SwipePrevious.Visibility == Visibility.Visible ? SpaceSwiper.ActualWidth : 0;
        if (Math.Abs(SpaceSwiper.HorizontalOffset - offset) < 0.5) return;
        _recentering = true;
        SpaceSwiper.ChangeView(offset, null, null, disableAnimation: true);
        _recentering = false;
    }

    void OnSpaceSwiperViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (e.IsIntermediate || _recentering || _spaces.Count < 2) return;
        double width = SpaceSwiper.ActualWidth, offset = SpaceSwiper.HorizontalOffset;
        if (width <= 0) return;
        int step = offset < width * 0.5 ? -1 : offset > width * 1.5 ? 1 : 0;
        if (step != 0) SwitchSpaceBy(step);
        RecenterSwiper();
    }

    /// The neighbours either side, as a swipe shows them coming; with one space
    /// there is nothing to swipe to.
    void UpdateSwipeNeighbours()
    {
        bool many = _spaces.Count > 1;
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
        icon.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Space.ColorOf(space.Accent));
        name.Text = space.Name;
    }

    // ------------------------------------------------------------ drag to pin

    /// While a tab is dragged: somewhere to drop it to pin it, even with nothing pinned yet.
    void ShowPinDropZone(bool dragging) =>
        PinDropZone.Visibility = dragging && _draggedTab is { IsPinned: false } && _tabs.Pinned.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;

    void OnPinDragOver(object sender, DragEventArgs e)
    {
        if (_draggedTab is not { IsPinned: false }) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = "Pin";
        e.Handled = true;
    }

    void OnPinDrop(object sender, DragEventArgs e)
    {
        if (_draggedTab is not { IsPinned: false } tab) return;
        int at = ReferenceEquals(sender, PinnedView) ? DropIndex(PinnedView, e, across: true) : _tabs.Pinned.Count;
        _draggedTab = null;
        ShowPinDropZone(false);
        _tabs.SetPinned(tab, true, at);
        SyncSelection();
        e.Handled = true;
    }

    void OnTabsDragOver(object sender, DragEventArgs e)
    {
        if (_draggedTab is not { IsPinned: true }) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = "Unpin";
        e.Handled = true;
    }

    void OnTabsDrop(object sender, DragEventArgs e)
    {
        if (_draggedTab is not { IsPinned: true } tab) return;
        int at = DropIndex(TabsView, e, across: false);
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
}
