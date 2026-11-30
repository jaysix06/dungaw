using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dungaw.Look;

/// Frosted glass, as Search (and Arc and Zen) have it: what is behind the
/// window shows through the column and the frame, blurred by Windows (its
/// Acrylic), under the space's colour. The page stays as opaque as it always is.
///
/// Kept active when the window isn't in front, as Search keeps it: glass that
/// turned flat grey whenever another app came forward would be a different
/// window each time.
public sealed class FrostedBackdrop : SystemBackdrop
{
    DesktopAcrylicController? _controller;
    readonly SystemBackdropConfiguration _config = new() { IsInputActive = true };
    Color _accent = Microsoft.UI.Colors.Gray;
    double _clear = 0.5;
    bool _dark;

    /// The space's colour, how much of it lies on the glass (Transparency) and
    /// whether the window is dark.
    public void Tint(Color accent, double clear, bool dark)
    {
        _accent = accent; _clear = clear; _dark = dark;
        Apply();
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(target, xamlRoot);
        if (!DesktopAcrylicController.IsSupported()) return;
        _controller = new DesktopAcrylicController { Kind = DesktopAcrylicKind.Thin };
        Apply();
        _controller.AddSystemBackdropTarget(target);
        _controller.SetSystemBackdropConfiguration(_config);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        if (_controller is null) return;
        _controller.RemoveSystemBackdropTarget(target);
        _controller.Dispose();
        _controller = null;
    }

    // The default configuration follows the window in and out of focus; this
    // one stays active, so there is nothing to take from it.
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot) { }

    void Apply()
    {
        _config.Theme = _dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;
        if (_controller is null) return;
        var ground = Grounds.Base(_dark);
        float tintOpacity = (float)Store.LookPrefs.TintOpacity(_clear);
        _controller.TintColor = Grounds.Mix(ground, _accent, _dark ? 0.4 : 0.3);
        // Light: little of the ground's own colour over the blur, so what is
        // behind the window reads through it as through frosted glass.
        _controller.TintOpacity = tintOpacity * 0.6f;
        _controller.LuminosityOpacity = 0.05f + tintOpacity * 0.45f;
        // When Windows can't draw glass (battery saver, transparency effects off).
        _controller.FallbackColor = Grounds.Mix(ground, _accent, 0.12);
    }
}

/// Clear glass: the window itself is see-through, nothing blurred, with only
/// the space's colour laid over what is behind it (as much as Transparency
/// leaves). Drawn by giving the window a translucent colour as its backdrop.
public sealed class ClearBackdrop : SystemBackdrop
{
    ICompositionSupportsSystemBackdrop? _target;
    static Windows.UI.Composition.Compositor? _compositor;
    Color _tint = Color.FromArgb(60, 0, 0, 0);

    public void Tint(Color accent, double clear, bool dark)
    {
        var colour = Grounds.Mix(Grounds.Base(dark), accent, dark ? 0.35 : 0.25);
        // Clear glass at its clearest still keeps a breath of colour, so the
        // tabs' titles read over a busy desktop.
        double alpha = 0.12 + Store.LookPrefs.TintOpacity(clear) * 0.8;
        _tint = Color.FromArgb((byte)(alpha * 255), colour.R, colour.G, colour.B);
        Apply();
    }

    nint _hwnd;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(target, xamlRoot);
        _target = target;
        _hwnd = Microsoft.UI.Win32Interop.GetWindowFromWindowId(xamlRoot.ContentIslandEnvironment.AppWindowId);
        SeeThrough(_hwnd, true);
        Apply();
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        target.SystemBackdrop = null;
        SeeThrough(_hwnd, false);
        _target = null;
    }

    /// Lets the window's own see-through pixels show what is behind it: Windows'
    /// blur-behind, turned on for a region off the window, so nothing is blurred
    /// and only the window's alpha counts.
    static void SeeThrough(nint hwnd, bool on)
    {
        if (hwnd == 0) return;
        nint region = on ? CreateRectRgn(-2, -2, -1, -1) : 0;
        var blur = new DwmBlurBehind
        {
            dwFlags = 0x1 | 0x2, // DWM_BB_ENABLE | DWM_BB_BLURREGION
            fEnable = on,
            hRgnBlur = region,
        };
        DwmEnableBlurBehindWindow(hwnd, ref blur);
        if (region != 0) DeleteObject(region);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DwmBlurBehind
    {
        public uint dwFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fEnable;
        public nint hRgnBlur;
        [MarshalAs(UnmanagedType.Bool)] public bool fTransitionOnMaximized;
    }

    [DllImport("dwmapi.dll")] static extern int DwmEnableBlurBehindWindow(nint hwnd, ref DwmBlurBehind blur);
    [DllImport("gdi32.dll")] static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint handle);

    void Apply()
    {
        if (_target is null) return;
        _compositor ??= SystemCompositor();
        _target.SystemBackdrop = _compositor.CreateColorBrush(_tint);
    }

    /// The system's compositor (the backdrop is drawn by it), which needs a
    /// Windows.System dispatcher queue on this thread.
    static Windows.UI.Composition.Compositor SystemCompositor()
    {
        if (Windows.System.DispatcherQueue.GetForCurrentThread() is null)
        {
            var options = new DispatcherQueueOptions
            {
                dwSize = Marshal.SizeOf<DispatcherQueueOptions>(),
                threadType = 2,    // DQTYPE_THREAD_CURRENT
                apartmentType = 2, // DQTAT_COM_STA
            };
            CreateDispatcherQueueController(options, out _);
        }
        return new Windows.UI.Composition.Compositor();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DispatcherQueueOptions
    {
        public int dwSize;
        public int threadType;
        public int apartmentType;
    }

    [DllImport("CoreMessaging.dll")]
    static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);
}

/// The colours the grounds share.
public static class Grounds
{
    public static Color Base(bool dark) => dark ? Color.FromArgb(255, 0x1C, 0x1C, 0x1C) : Color.FromArgb(255, 0xF3, 0xF3, 0xF3);

    /// Solid: the mode's own ground, with a touch of the space's colour.
    public static Color Solid(Color accent, bool dark) => Mix(Base(dark), accent, dark ? 0.1 : 0.07);

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
