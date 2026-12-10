using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Dungaw.Look;

namespace Dungaw;

/// The column's right edge, dragged to make it wider or narrower (Settings ›
/// Tabs and sidebar › Resize by dragging its edge). The width is kept.
public sealed partial class MainWindow
{
    const double SidebarMinWidth = 180, SidebarMaxWidth = 440, SidebarUsualWidth = 240;

    /// Where the drag started, on screen and in width; null while not dragging.
    (double X, double Width)? _gripDrag;
    bool _gripHover;

    /// The grip is there only for the full column down the side (not a strip of
    /// icons, not tabs on top, not out over the page from the edge).
    void ShowSidebarGrip(bool top, bool folded)
    {
        bool show = LookNow.ResizableSidebar && !top && !folded && !_iconsOnly && !_sidebarAtEdge;
        SidebarGrip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) _gripDrag = null;
    }

    void OnSidebarGripEntered(object sender, PointerRoutedEventArgs e)
    {
        _gripHover = true;
        Cursors.Set(SidebarGrip, InputSystemCursorShape.SizeWestEast);
        GripLine(hot: true);
    }

    void OnSidebarGripExited(object sender, PointerRoutedEventArgs e)
    {
        _gripHover = false;
        if (_gripDrag is null) GripLine(hot: false);
    }

    /// A faint line down the edge under the pointer, firmer while dragging.
    void GripLine(bool hot)
    {
        SidebarGripLine.Background = Palette.Brush(_gripDrag is not null ? "SelectedRingBrush" : "PageBorderBrush");
        Motion.FadeTo(SidebarGripLine, hot ? 1 : 0, Motion.Quick);
    }

    void OnSidebarGripPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(SidebarGrip).Properties.IsLeftButtonPressed) return;
        _gripDrag = (e.GetCurrentPoint(Root).Position.X, SidebarColumn.ActualWidth);
        SidebarGrip.CapturePointer(e.Pointer);
        GripLine(hot: true);
        e.Handled = true;
    }

    void OnSidebarGripMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_gripDrag is not { } drag) return;
        double width = Math.Round(Math.Clamp(drag.Width + e.GetCurrentPoint(Root).Position.X - drag.X, SidebarMinWidth, SidebarMaxWidth));
        if (Math.Abs(SidebarColumn.Width.Value - width) >= 1) SidebarColumn.Width = new GridLength(width);
        e.Handled = true;
    }

    void OnSidebarGripReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_gripDrag is null) return;
        SidebarGrip.ReleasePointerCapture(e.Pointer);
        EndGripDrag();
        e.Handled = true;
    }

    void OnSidebarGripCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_gripDrag is not null) EndGripDrag();
    }

    void OnSidebarGripDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        SetSidebarWidth(SidebarUsualWidth);
        e.Handled = true;
    }

    void EndGripDrag()
    {
        _gripDrag = null;
        SetSidebarWidth(SidebarColumn.Width.Value);
        GripLine(hot: _gripHover);
    }

    void SetSidebarWidth(double width)
    {
        width = Math.Clamp(width, SidebarMinWidth, SidebarMaxWidth);
        SidebarColumn.Width = new GridLength(width);
        if (Math.Abs(_state.Settings.SidebarWidth - width) < 0.5) return;
        _state.Settings.SidebarWidth = width;
        _state.SettingsChanged();
    }
}
