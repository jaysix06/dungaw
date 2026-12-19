using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Dungaw.Look;

namespace Dungaw;

/// Panels on live glass, as the flyouts are. The page is drawn beneath the
/// window's own drawing, where glass inside the window can't see it; a flyout
/// is a small window of its own, and Windows blurs whatever is on screen under
/// it, the page moving as it is. So each panel's card goes in a window of its
/// own too: a popup let out of the window's bounds, as large as the card and
/// where the card is, with the flyouts' frosted backdrop.
///
/// The panel itself stays as it was laid out, the size of the window, in a
/// box the card's size and shifted so the card lands in it: its card keeps its
/// place, width and margins, and the popup follows the card about.
public sealed partial class MainWindow
{
    sealed record PanelWindow(FrameworkElement Panel, Popup Window, Canvas Box);

    readonly List<PanelWindow> _panelWindows = [];

    void SetUpPanelWindows()
    {
        foreach (var panel in Panels) _panelWindows.Add(WindowFor(panel));
        Root.SizeChanged += (_, _) => { foreach (var w in _panelWindows) Fit(w); };
        // Its window doesn't follow Dungaw's by itself. Moved in one go (snapped,
        // or by the app), it is put back over Dungaw's. Dragged, Dungaw's moves
        // many times a second, and a window opened again each time flickers: it
        // goes at the first move and comes back once, when the drag ends. (Not as
        // the drag begins: a press on the strip that moves nothing hides nothing.)
        AppWindow.Changed += (_, e) =>
        {
            if (!e.DidPositionChange) return;
            if (_dragging) HidePanelWindows();
            else foreach (var w in _panelWindows) Reopen(w);
        };
        _watchDrag = WatchDrag;
        SetWindowSubclass(WinRT.Interop.WindowNative.GetWindowHandle(this), _watchDrag, 1, 0);
    }

    const uint WmEnterSizeMove = 0x0231, WmExitSizeMove = 0x0232;

    delegate nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data);

    [System.Runtime.InteropServices.DllImport("comctl32.dll")]
    static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);

    [System.Runtime.InteropServices.DllImport("comctl32.dll")]
    static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);

    /// Kept for as long as the window: Windows calls it, which the collector can't see.
    SubclassProc? _watchDrag;

    /// Dungaw's window is being dragged, or resized, by hand.
    bool _dragging;

    /// Windows' own word for a drag's beginning and end. (InputNonClientPointerSource's
    /// events tell of the strip only, not of the edges the window is resized by.)
    nint WatchDrag(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == WmEnterSizeMove) _dragging = true;
        else if (message == WmExitSizeMove)
        {
            _dragging = false;
            // Once Windows is done with the move, not from inside its message.
            DispatcherQueue.TryEnqueue(() => { if (!_dragging) ReturnPanelWindows(); });
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    /// The panels' windows are away until the drag ends.
    bool _panelWindowsAway;

    void HidePanelWindows()
    {
        if (_panelWindowsAway) return;
        _panelWindowsAway = true;
        foreach (var w in _panelWindows) w.Window.IsOpen = false;
    }

    /// Back where they belong, those whose panel still shows (one may have been
    /// closed, or opened, with the keyboard meanwhile).
    void ReturnPanelWindows()
    {
        if (!_panelWindowsAway) return;
        _panelWindowsAway = false;
        foreach (var w in _panelWindows) Show(w);
    }

    PanelWindow WindowFor(FrameworkElement panel)
    {
        int at = Root.Children.IndexOf(panel);
        Root.Children.RemoveAt(at);
        var box = new Canvas();
        box.Children.Add(panel);
        var window = new Popup
        {
            // Rounded as the card is: the window's glass takes the corners of what it holds.
            Child = new Border { Child = box },
            ShouldConstrainToRootBounds = false,
            IsLightDismissEnabled = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        Grid.SetColumnSpan(window, Grid.GetColumnSpan(panel));
        Grid.SetRowSpan(window, Grid.GetRowSpan(panel));
        Root.Children.Insert(at, window);
        var w = new PanelWindow(panel, window, box);
        panel.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Show(w));
        // A panel puts the keyboard in itself as it opens, before its window has
        // its content (which takes a moment): then it goes nowhere. Once in, the
        // keyboard goes to where the panel meant it, its first field or row.
        box.Loaded += (_, _) => TakeKeyboard(w);
        // The card moves or changes size: the window with it.
        panel.SizeChanged += (_, _) => Place(w);
        panel.LayoutUpdated += (_, _) => { if (window.IsOpen) Place(w); };
        return w;
    }

    /// Open while its panel shows.
    void Show(PanelWindow w)
    {
        bool shown = w.Panel.Visibility == Visibility.Visible;
        if (!shown) { w.Window.IsOpen = false; return; }
        if (_panelWindowsAway) return; // ReturnPanelWindows opens it.
        w.Box.RequestedTheme = Root.RequestedTheme;
        Fit(w);
        Dress(w);
        w.Window.IsOpen = true;
        Place(w);
    }

    /// Closed and opened again where it belongs, the way a window that has
    /// moved is followed (its offsets, the same, would leave it where it was).
    void Reopen(PanelWindow w)
    {
        if (!w.Window.IsOpen) return;
        w.Window.IsOpen = false;
        w.Window.IsOpen = true;
        Place(w);
    }

    void TakeKeyboard(PanelWindow w)
    {
        if (!w.Window.IsOpen || w.Box.XamlRoot is not { } root) return;
        if (FocusManager.GetFocusedElement(root) is DependencyObject focused && Holds(w.Box, focused)) return;
        if (FocusManager.FindFirstFocusableElement(w.Panel) is UIElement first)
            (first as Control)?.Focus(FocusState.Programmatic);
    }

    static bool Holds(DependencyObject parent, DependencyObject e)
    {
        for (var at = e; at is not null; at = VisualTreeHelper.GetParent(at))
            if (at == parent) return true;
        return false;
    }

    /// The panel laid out at the window's size, as it was in it.
    void Fit(PanelWindow w)
    {
        w.Panel.Width = Root.ActualWidth;
        w.Panel.Height = Root.ActualHeight;
    }

    void Dress(PanelWindow w)
    {
        if (GlassOf(w.Panel) is not Border card) return;
        GlassLook.DressPanel(w.Window, card);
        if (w.Window.Child is Border frame) frame.CornerRadius = card.CornerRadius;
        // Its shadow is drawn on a layer beside it, which a window the card's size
        // would cut off at its edges: none here.
        if (ShadowLayerOf(card) is { } shadow) shadow.Opacity = 0;
    }

    /// The layer GlassShadow draws the card's shadow on, put beside the card.
    static UIElement? ShadowLayerOf(FrameworkElement card) =>
        card.Parent is Grid { Children: [Canvas shadow, _] } ? shadow : null;

    /// The window over the card, the card's size; the panel shifted so its card is in it.
    void Place(PanelWindow w)
    {
        if (!w.Window.IsOpen) return;
        var card = GlassOf(w.Panel);
        if (card.ActualWidth <= 0 || card.ActualHeight <= 0) return;
        var at = card.TransformToVisual(w.Panel)
            .TransformBounds(new Windows.Foundation.Rect(0, 0, card.ActualWidth, card.ActualHeight));
        if (w.Box.Width != at.Width || w.Box.Height != at.Height)
        {
            w.Box.Width = at.Width;
            w.Box.Height = at.Height;
        }
        if (Canvas.GetLeft(w.Panel) != -at.X) Canvas.SetLeft(w.Panel, -at.X);
        if (Canvas.GetTop(w.Panel) != -at.Y) Canvas.SetTop(w.Panel, -at.Y);
        if (w.Window.HorizontalOffset != at.X) w.Window.HorizontalOffset = at.X;
        if (w.Window.VerticalOffset != at.Y) w.Window.VerticalOffset = at.Y;
    }

    /// A panel coming in: its card fades in where it stands, as a flyout does,
    /// while its rows rise in (EnterPanel). The card can't rise as the other
    /// cards do: the glass is its window's, so a card moving inside it would
    /// leave glass bare, and moving the window frame by frame closes Dungaw
    /// (WinUI's access denied, out of reach of any catch).
    static Task EnterPanelWindow(UIElement panel) => Motion.FadeIn(panel, 280);

    /// A panel going: its card fades out, then its window closes with it.
    static Task LeavePanelWindow(UIElement panel) => Motion.FadeOut(panel, Motion.Exit);

    /// The panels' windows dressed again for a new ground, colour or theme.
    void RedressPanelWindows()
    {
        foreach (var w in _panelWindows)
        {
            w.Box.RequestedTheme = Root.RequestedTheme;
            if (w.Window.IsOpen) Dress(w);
        }
    }

    /// The glass of a panel: its card (the panel itself fills the window).
    /// (GlassShadow puts a card that is all its panel holds into a grid of its own,
    /// after its shadow's layer: the card is the grid's last.)
    static FrameworkElement GlassOf(FrameworkElement panel) => panel switch
    {
        UserControl { Content: Grid { Children: [Canvas, FrameworkElement card] } } => card,
        UserControl { Content: FrameworkElement card } => card,
        _ => panel,
    };
}
