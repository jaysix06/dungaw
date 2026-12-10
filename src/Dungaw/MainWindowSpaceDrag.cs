using System.Numerics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Dungaw.Look;
using Dungaw.Tabs;

namespace Dungaw;

/// The spaces' buttons at the column's foot: only as many as there's room for
/// beside the extensions and settings (the rest behind "+N"), and dragged
/// sideways to put one elsewhere.
public sealed partial class MainWindow
{
    /// A space's button and the gap after it.
    const double SpaceSlot = 30;

    // ------------------------------------------------------------ as many as fit

    /// The spaces whose buttons are out of room, in order.
    readonly List<Space> _hiddenSpaces = [];

    void OnSpacesFootSizeChanged(object sender, SizeChangedEventArgs e) => FitSpaces();

    /// Fits the buttons to the room: all of them if they fit, else as many as do
    /// with "+N" for the rest. The space in front always keeps a button.
    void FitSpaces()
    {
        if (_spaceDrag is not null) return;
        double room = SpacesFoot.ColumnDefinitions[0].ActualWidth - SpacesStrip.Padding.Left - SpacesStrip.Padding.Right;
        if (room <= 0) return;
        int count = _spaces.Count;
        double newButton = SpaceSlot;
        int capacity = count;
        if (count * SpaceSlot + newButton > room)
        {
            // "+N" takes a slot and a little more for two digits.
            double overflow = SpaceSlot + (count > 10 ? 8 : 4);
            capacity = Math.Max(1, (int)Math.Floor((room - newButton - overflow) / SpaceSlot));
        }
        var shown = new HashSet<int>(Enumerable.Range(0, Math.Min(capacity, count)));
        int active = _spaces.IndexOf(_space);
        if (active >= capacity && capacity > 0)
        {
            // The space in front takes the last slot.
            shown.Remove(capacity - 1);
            shown.Add(active);
        }
        _hiddenSpaces.Clear();
        bool pending = false;
        for (int i = 0; i < count; i++)
        {
            bool show = shown.Contains(i);
            if (!show) _hiddenSpaces.Add(_spaces[i]);
            if (SpacesView.ContainerFromIndex(i) is UIElement holder)
            {
                var v = show ? Visibility.Visible : Visibility.Collapsed;
                if (holder.Visibility != v) holder.Visibility = v;
            }
            else pending = true;
        }
        SpacesOverflowText.Text = "+" + _hiddenSpaces.Count;
        SpacesOverflowButton.Visibility = _hiddenSpaces.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(SpacesOverflowButton, _hiddenSpaces.Count == 1 ? "1 more space" : $"{_hiddenSpaces.Count} more spaces");
        // A space just added has no button yet: once it does.
        if (pending) DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, FitSpaces);
    }

    /// The spaces there's no room for, in a menu: each in its colour, with its Alt key.
    void OnSpacesOverflowClick(object sender, RoutedEventArgs e) =>
        SpacesMenu(_hiddenSpaces).ShowAt(SpacesOverflowButton, new FlyoutShowOptions { Placement = FlyoutPlacementMode.Top });

    /// A menu of spaces to go to (the overflow at the foot, the space button up top).
    MenuFlyout SpacesMenu(IEnumerable<Space> spaces)
    {
        var menu = GlassLook.Dress(new MenuFlyout());
        foreach (var space in spaces)
        {
            int index = _spaces.IndexOf(space);
            var item = new MenuFlyoutItem
            {
                Text = space.Tip,
                Icon = new FontIcon { Glyph = space.Icon, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Palette.Parse(space.Accent)) },
            };
            if (space == _space) item.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            if (index is >= 0 and < 9) item.KeyboardAcceleratorTextOverride = $"Alt+{index + 1}";
            item.Click += (_, _) => SwitchSpace(space);
            menu.Items.Add(item);
        }
        return menu;
    }

    // ------------------------------------------------------------ drag to reorder

    /// A space's button being dragged: which, where the pointer started, where it
    /// would land, and whether it has moved far enough to count as a drag.
    sealed class SpaceDrag(Space space, UIElement holder, uint pointer, double startX, int from)
    {
        public Space Space { get; } = space;
        public UIElement Holder { get; } = holder;
        public uint Pointer { get; } = pointer;
        public double StartX { get; } = startX;
        public int From { get; } = from;
        public int To { get; set; } = from;
        public bool Moving { get; set; }
    }

    SpaceDrag? _spaceDrag;
    /// A drag just ended on a button: the click its release makes isn't a click.
    bool _spaceDragged;

    void SetUpSpaceDrag()
    {
        // The buttons handle the pointer themselves: listen to it anyway.
        SpacesView.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnSpacePointerPressed), true);
        SpacesView.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnSpacePointerMoved), true);
        SpacesView.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnSpacePointerReleased), true);
        SpacesView.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndSpaceDrag(drop: _spaceDrag?.Moving == true)), true);
        SpacesView.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, _) => EndSpaceDrag(drop: false)), true);
        _spaces.CollectionChanged += (_, _) => DispatcherQueue.TryEnqueue(FitSpaces);
    }

    void OnSpacePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(SpacesView);
        if (_spaceDrag is not null || !point.Properties.IsLeftButtonPressed || _spaces.Count < 2) return;
        if (e.OriginalSource is not FrameworkElement { DataContext: Space space }) return;
        int from = _spaces.IndexOf(space);
        if (from < 0 || SpacesView.ContainerFromIndex(from) is not UIElement holder) return;
        _spaceDrag = new SpaceDrag(space, holder, e.Pointer.PointerId, point.Position.X, from);
    }

    void OnSpacePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_spaceDrag is not { } drag || e.Pointer.PointerId != drag.Pointer) return;
        double dx = e.GetCurrentPoint(SpacesView).Position.X - drag.StartX;
        if (!drag.Moving)
        {
            if (Math.Abs(dx) < 6) return;
            drag.Moving = true;
            // The button raises its click on release before this hears of it: from
            // now on, that click isn't one.
            _spaceDragged = true;
            Canvas.SetZIndex(drag.Holder, 1);
            // Lifted: a touch bigger while it's carried.
            if (drag.Holder is FrameworkElement { ActualWidth: > 0 } lifted)
            {
                lifted.CenterPoint = new Vector3((float)lifted.ActualWidth / 2, (float)lifted.ActualHeight / 2, 0);
                lifted.Scale = new Vector3(1.08f);
            }
        }
        // Only among the buttons on show: the ones behind "+N" stay where they are.
        var visible = VisibleSpaceIndexes();
        int at = visible.IndexOf(drag.From);
        if (at < 0) return;
        double clamped = Math.Clamp(dx, -at * SpaceSlot, (visible.Count - 1 - at) * SpaceSlot);
        Motion.Place(drag.Holder, new Vector3((float)clamped, 0, 0));
        int target = visible[Math.Clamp(at + (int)Math.Round(clamped / SpaceSlot), 0, visible.Count - 1)];
        if (target == drag.To) return;
        drag.To = target;
        // The others make room: those between where it was and where it would land
        // shift one slot towards where it came from.
        int toAt = visible.IndexOf(target);
        for (int k = 0; k < visible.Count; k++)
        {
            if (visible[k] == drag.From || SpacesView.ContainerFromIndex(visible[k]) is not UIElement other) continue;
            float shift = k > at && k <= toAt ? -(float)SpaceSlot : k < at && k >= toAt ? (float)SpaceSlot : 0;
            Motion.MoveTo(other, new Vector3(shift, 0, 0), 260);
        }
    }

    void OnSpacePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_spaceDrag is not { } drag || e.Pointer.PointerId != drag.Pointer) return;
        EndSpaceDrag(drop: drag.Moving);
    }

    List<int> VisibleSpaceIndexes() =>
        Enumerable.Range(0, _spaces.Count)
            .Where(i => SpacesView.ContainerFromIndex(i) is UIElement { Visibility: Visibility.Visible })
            .ToList();

    /// Lets go: the space moves to where it was carried (or back, cancelled).
    void EndSpaceDrag(bool drop)
    {
        if (_spaceDrag is not { } drag) return;
        _spaceDrag = null;
        if (!drag.Moving) return;
        // A click comes with the release; past it, clicks are clicks again.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => _spaceDragged = false);
        foreach (var i in Enumerable.Range(0, _spaces.Count))
            if (SpacesView.ContainerFromIndex(i) is UIElement holder)
            {
                Motion.Place(holder, Vector3.Zero);
                Canvas.SetZIndex(holder, 0);
                holder.Scale = Vector3.One;
            }
        if (drop && drag.To != drag.From)
        {
            _spaces.Move(drag.From, drag.To);
            UpdateSwipeNeighbours();
            _state.SessionChanged();
            // The button in its new place settles with a little pop.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (SpacesView.ContainerFromItem(drag.Space) is ContentPresenter { Content: not null } holder
                    && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(holder) > 0
                    && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(holder, 0) is UIElement button)
                    _ = Motion.Pop(button, 0, 0.85f);
            });
        }
        FitSpaces();
    }
}
