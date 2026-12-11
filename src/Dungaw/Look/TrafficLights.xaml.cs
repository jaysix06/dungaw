using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;

namespace Dungaw.Look;

/// Close, minimize, and maximize or restore, as three dots at the window's top
/// left, in place of Windows' own buttons. The window says what each one does
/// (MainWindowCaption), whether it is in front, and whether it is maximized.
public sealed partial class TrafficLights
{
    bool _active = true, _hover;

    public event Action? CloseRequested, MinimizeRequested, ZoomRequested;

    public TrafficLights()
    {
        InitializeComponent();
        AutomationProperties.SetName(CloseButton, "Close");
        AutomationProperties.SetName(MinimizeButton, "Minimize");
        AutomationProperties.SetName(ZoomButton, "Maximize");
        Dots.PointerEntered += (_, _) => SetHover(true);
        Dots.PointerExited += (_, _) => SetHover(false);
        Dots.PointerCanceled += (_, _) => SetHover(false);
        Dots.PointerCaptureLost += OnCaptureLost;
    }

    /// In front, the dots are in colour; behind another window, grey until the pointer comes.
    public bool IsWindowActive
    {
        set
        {
            if (_active == value) return;
            _active = value;
            // Minimized or left by a click elsewhere: the pointer isn't over them any more.
            if (!value) _hover = false;
            Show();
        }
    }

    /// Maximized, the green dot restores (its corners point in) instead.
    public bool IsMaximized
    {
        set
        {
            ZoomOut.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            ZoomIn.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(ZoomButton, value ? "Restore" : "Maximize");
        }
    }

    void OnCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        // A press that ended off the dots.
        var point = e.GetCurrentPoint(Dots).Position;
        if (point.X < 0 || point.Y < 0 || point.X > Dots.ActualWidth || point.Y > Dots.ActualHeight) SetHover(false);
    }

    void SetHover(bool on)
    {
        if (_hover == on) return;
        _hover = on;
        Show();
    }

    void Show()
    {
        float colour = _active || _hover ? 1 : 0, marks = _hover ? 1 : 0;
        foreach (var dot in new UIElement[] { CloseColour, MinimizeColour, ZoomColour }) Motion.FadeTo(dot, colour, 180);
        foreach (var mark in new UIElement[] { CloseMark, MinimizeMark, ZoomMark }) Motion.FadeTo(mark, marks, 140);
    }

    void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
    void OnMinimizeClick(object sender, RoutedEventArgs e) => MinimizeRequested?.Invoke();
    void OnZoomClick(object sender, RoutedEventArgs e) => ZoomRequested?.Invoke();
}
