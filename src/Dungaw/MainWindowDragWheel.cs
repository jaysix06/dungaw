using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace Dungaw;

/// While a tab is dragged, scrolling over the side (the wheel, or two fingers on
/// a touchpad, up and down or sideways) goes to the next or previous space, so the
/// tab can be dropped there (MainWindowSpaces).
///
/// A drag holds the mouse: no wheel reaches the window until it's dropped. So for
/// the length of the drag Dungaw listens to the wheel itself, with a low-level
/// mouse hook on its own thread, and takes only the turns over its own side.
public sealed partial class MainWindow
{
    /// A space was changed mid-drag: the drop is the column's to place, not the list's.
    bool _dragSwitched;

    nint _wheelHook;
    LowLevelMouseProc? _wheelProc; // kept, so the collector leaves it while Windows holds it
    int _wheelSum;
    DateTime _wheelNext;

    /// One notch of a wheel; a touchpad sends many small turns that add up to it.
    const int Notch = 120;
    /// At most one space a beat, so a long flick doesn't fly past the one you want.
    const int WheelBeatMs = 380;

    void StartTabDrag()
    {
        _dragSwitched = false;
        _wheelSum = 0;
        // In case the last drag ended without the list saying so.
        TabsView.CanReorderItems = PinnedView.CanReorderItems = true;
        if (_wheelHook != 0) return;
        _wheelProc = OnLowLevelMouse;
        _wheelHook = SetWindowsHookEx(WH_MOUSE_LL, _wheelProc, GetModuleHandle(null), 0);
    }

    /// The drag is over (dropped anywhere, or cancelled): the list reorders by itself again.
    void EndTabDrag()
    {
        _draggedTab = null;
        ShowPinDropZone(false);
        ShowSplitDropZones(false);
        StopWheel();
        if (_dragSwitched) DispatcherQueue.TryEnqueue(() => TabsView.CanReorderItems = PinnedView.CanReorderItems = true);
        _dragSwitched = false;
    }

    void StopWheel()
    {
        if (_wheelHook != 0) UnhookWindowsHookEx(_wheelHook);
        _wheelHook = 0;
    }

    nint OnLowLevelMouse(int code, nint message, nint data)
    {
        if (code < 0 || message is not (WM_MOUSEWHEEL or WM_MOUSEHWHEEL)) return CallNextHookEx(_wheelHook, code, message, data);
        // Let go of the button without a drop reaching us (dropped outside the window): done.
        if (_draggedTab is null || (GetAsyncKeyState(VK_LBUTTON) & 0x8000) == 0)
        {
            DispatcherQueue.TryEnqueue(() => { if (_wheelHook != 0) EndTabDrag(); });
            return CallNextHookEx(_wheelHook, code, message, data);
        }
        var info = Marshal.PtrToStructure<MouseHookInfo>(data);
        if (!OverSide(info.Point)) return CallNextHookEx(_wheelHook, code, message, data);

        // Down or right is the next space; up or left the previous.
        int delta = (short)(info.MouseData >> 16);
        _wheelSum += message == WM_MOUSEHWHEEL ? delta : -delta;
        if (Math.Abs(_wheelSum) >= Notch)
        {
            int step = Math.Sign(_wheelSum);
            _wheelSum = 0;
            if (DateTime.UtcNow >= _wheelNext)
            {
                _wheelNext = DateTime.UtcNow.AddMilliseconds(WheelBeatMs);
                DispatcherQueue.TryEnqueue(() => SwitchSpaceMidDrag(step));
            }
        }
        return 1; // the page under the side doesn't scroll as well
    }

    /// Whether a point on screen is over the side, as it stands (a strip of icons included).
    bool OverSide(NativePoint screen)
    {
        if (Sidebar.Visibility != Visibility.Visible || Sidebar.ActualWidth <= 0 || Root.XamlRoot is not { } root) return false;
        var origin = new NativePoint();
        ClientToScreen(WinRT.Interop.WindowNative.GetWindowHandle(this), ref origin);
        double scale = root.RasterizationScale;
        var r = Sidebar.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, Sidebar.ActualWidth, Sidebar.ActualHeight));
        double x = (screen.X - origin.X) / scale, y = (screen.Y - origin.Y) / scale;
        return x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
    }

    void SwitchSpaceMidDrag(int step)
    {
        if (_draggedTab is null || _spaces.Count < 2) return;
        // The column's tabs change under the drag: the list mustn't reorder by its old rows.
        TabsView.CanReorderItems = PinnedView.CanReorderItems = false;
        _dragSwitched = true;
        SwitchSpaceBy(step);
        ShowPinDropZone(true);
        ShowSplitDropZones(true);
    }

    // ------------------------------------------------------------ Windows

    delegate nint LowLevelMouseProc(int code, nint message, nint data);

    [StructLayout(LayoutKind.Sequential)]
    struct MouseHookInfo
    {
        public NativePoint Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    const int WH_MOUSE_LL = 14, VK_LBUTTON = 0x01;
    const nint WM_MOUSEWHEEL = 0x020A, WM_MOUSEHWHEEL = 0x020E;

    [DllImport("user32.dll", SetLastError = true)]
    static extern nint SetWindowsHookEx(int idHook, LowLevelMouseProc proc, nint module, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint GetModuleHandle(string? name);
}
