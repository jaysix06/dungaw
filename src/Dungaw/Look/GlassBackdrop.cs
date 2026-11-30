using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dungaw.Look;

/// The window as glass, as Search (and Arc and Zen) have it: what is behind
/// the window shows through the column and the frame, blurred by Windows
/// (its Acrylic), under the space's colour. The page stays as opaque as it
/// always is.
///
/// Kept active when the window isn't in front, as Search keeps it: glass that
/// turned flat grey whenever another app came forward would be a different
/// window each time.
public sealed class GlassBackdrop : SystemBackdrop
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
        var ground = _dark ? Color.FromArgb(255, 0x1C, 0x1C, 0x1C) : Color.FromArgb(255, 0xF3, 0xF3, 0xF3);
        // The space's colour, toned for the mode so the titles still read over it.
        var tint = Mix(ground, _accent, _dark ? 0.45 : 0.35);
        float tintOpacity = (float)Store.LookPrefs.TintOpacity(_clear);
        _controller.TintColor = tint;
        _controller.TintOpacity = tintOpacity;
        // Clearer glass lets more of what is behind through.
        _controller.LuminosityOpacity = (float)(0.15 + tintOpacity * 0.75);
        // When Windows can't draw glass (battery saver, transparency effects off).
        _controller.FallbackColor = Mix(ground, _accent, 0.12);
    }

    static Color Mix(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
