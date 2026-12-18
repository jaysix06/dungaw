using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Dungaw;

/// The window's own buttons, as Settings › Appearance › Window buttons says:
/// Mac style, three dots at the top left (Look/TrafficLights), which ask Windows
/// for the same things its buttons would, so closing, minimizing and maximizing
/// animate and behave the same (closing saves the same way); or Windows style,
/// Windows' own three at the top right.
public sealed partial class MainWindow
{
    const int WmSysCommand = 0x0112;
    const int ScClose = 0xF060, ScMinimize = 0xF020, ScMaximize = 0xF030, ScRestore = 0xF120;

    /// Where back, forward and reload (or the first tab) begin from the window's
    /// left edge: just past the dots, or at the edge's usual gap without them.
    const double WindowButtonsInset = 8, WindowButtonsRoom = 72;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PostMessage(nint hwnd, int message, nint wParam, nint lParam);

    void SetUpWindowButtons()
    {
        WindowButtons.CloseRequested += () => SysCommand(ScClose);
        WindowButtons.MinimizeRequested += () => SysCommand(ScMinimize);
        WindowButtons.ZoomRequested += () => SysCommand(IsMaximized ? ScRestore : ScMaximize);
        Activated += (_, e) =>
        {
            _windowActive = e.WindowActivationState != WindowActivationState.Deactivated;
            WindowButtons.IsWindowActive = _windowActive;
            AddressOnActivated();
        };
        AppWindow.Changed += (_, e) =>
        {
            if (e.DidPresenterChange || e.DidSizeChange) WindowButtons.IsMaximized = IsMaximized;
        };
        WindowButtons.IsMaximized = IsMaximized;
    }

    bool IsMaximized => AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };

    bool MacWindowButtons => _state.Settings.Look.MacWindowButtons;

    void SysCommand(int command) =>
        PostMessage(WinRT.Interop.WindowNative.GetWindowHandle(this), WmSysCommand, command, 0);

    /// One style or the other, and what sits beside the buttons made room for them.
    /// Mac style: the dots at the top left, centred in the 36 high row beside the
    /// side, or on the tabs when they run across the top; Windows' buttons hidden
    /// (the strip above the page still drags the window, and the edge still resizes
    /// it; taking the title bar away altogether, with SetBorderAndTitleBar, closes
    /// the window some seconds later). Windows style: its buttons, 32 high, and
    /// back, forward and reload centred on them.
    void PlaceWindowButtons(bool top)
    {
        bool mac = MacWindowButtons;
        AppWindow.TitleBar.PreferredHeightOption = mac ? TitleBarHeightOption.Collapsed : TitleBarHeightOption.Standard;
        WindowButtons.Visibility = mac ? Visibility.Visible : Visibility.Collapsed;
        WindowButtons.Margin = new Thickness(WindowButtonsInset, top ? TopStrip.Height - 34 : 0, 0, 0);

        double left = mac ? WindowButtonsRoom : WindowButtonsInset;
        // Centred in the 36 high row with the dots; on Windows' 32 high buttons without.
        var nav = new Thickness(0, 0, 0, mac ? 0 : 4);
        NavButtons.Margin = new Thickness(left - Sidebar.Padding.Left, nav.Top, 0, nav.Bottom);
        FoldedNavSlot.Padding = new Thickness(left, 0, 0, 0);
        FoldedNavButtons.Margin = nav;
        TopStrip.Padding = new Thickness(left, TopStrip.Padding.Top, 0, 0);
        // The title in the middle of the strip, short of Windows' buttons when they're there.
        PageTitleText.Margin = mac ? new Thickness(24, 0, 24, 0) : new Thickness(12, 0, 150, 0);

        // Windows' buttons come or go: the room kept for them follows.
        FitTopBarSoon();
        DispatcherQueue.TryEnqueue(SizeTitleAddress);
    }
}
