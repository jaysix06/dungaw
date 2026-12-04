using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Look;
using Dungaw.Tabs;
using Windows.ApplicationModel.DataTransfer;

namespace Dungaw;

/// Dragging a tab onto the page to split it: the page shows a left and a right half,
/// and the tab goes to the one it's dropped on, beside the tab in front.
public sealed partial class MainWindow
{
    /// Whether the dragged tab can go beside the tab in front.
    /// Pinned tabs too: a pinned half stays pinned, in its tile.
    /// A tab from another space too (scrolled to mid-drag): it moves here first.
    bool CanDropToSplit =>
        _draggedTab is { } dragged && !_space.IsLocked && _tabs.Selected is { } front
        && dragged != front && dragged != front.Partner;

    void ShowSplitDropZones(bool dragging)
    {
        bool show = dragging && CanDropToSplit;
        if (show) { PaintDropZone(DropLeft, false); PaintDropZone(DropRight, false); }
        Motion.Toggle(SplitDropZones, show, e => Motion.FadeIn(e, 180), 140);
    }

    void PaintDropZone(Border zone, bool hot)
    {
        zone.Background = Palette.Brush(hot ? "DropZoneHotBrush" : "DropZoneBrush");
        zone.BorderBrush = Palette.Brush(hot ? "DropZoneHotBorderBrush" : "SplitBoxBorderBrush");
        Motion.FadeTo(zone, 1, 120);
    }

    void OnDropZoneEnter(object sender, DragEventArgs e)
    {
        if (sender is Border zone && CanDropToSplit) PaintDropZone(zone, true);
    }

    void OnDropZoneLeave(object sender, DragEventArgs e)
    {
        if (sender is Border zone) PaintDropZone(zone, false);
    }

    void OnDropZoneOver(object sender, DragEventArgs e)
    {
        if (!CanDropToSplit) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = (sender as FrameworkElement)?.Tag as string == "left" ? "Show on the left" : "Show on the right";
        e.DragUIOverride.IsGlyphVisible = false;
        e.Handled = true;
    }

    void OnDropZoneDrop(object sender, DragEventArgs e)
    {
        bool left = (sender as FrameworkElement)?.Tag as string == "left";
        var dragged = _draggedTab;
        bool ok = CanDropToSplit;
        EndTabDrag();
        e.Handled = true;
        if (!ok || dragged is null || _tabs.Selected is not { } front) return;
        if (HomeOf(dragged) != _space)
        {
            // From another space: into this one's list beside the tab in front, then split.
            int at = _tabs.Normal.IndexOf(front.Partner is { IsSplitLeft: false } right ? right : front);
            dragged = BringHere(dragged, false, at < 0 ? _tabs.Normal.Count : at + 1);
            if (dragged is null) return;
            _tabs.Select(front);
        }
        // In a split already, the tab takes the place of the half it's dropped on.
        var keep = front.Partner is { } partner ? (left == front.IsSplitLeft ? partner : front) : front;
        if (keep == dragged) return;
        SplitPair(left ? dragged : keep, left ? keep : dragged, front: keep == front ? front : dragged);
    }
}
