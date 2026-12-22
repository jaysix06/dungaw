using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Media;

namespace Dungaw.Look;

/// The welcome's glass: what the window itself draws behind the element, blurred.
/// (A page is drawn beneath the window's own drawing, where this can't see it; the
/// welcome has its own ground and light behind it instead.) The tint over it is a
/// plain colour laid on top, so it can change without making this again.
public sealed partial class PaneBrush : XamlCompositionBrushBase
{
    /// The blur's standard deviation, in pixels: enough that the light's edges
    /// go soft, and little enough that it still reads as light through a window.
    const float Softness = 22;

    static readonly Windows.UI.ViewManagement.UISettings Ui = new();
    static CompositionEffectFactory? _factory;
    /// The blur couldn't be built on this machine: no glass, a solid pane instead.
    static bool _broken;

    /// Whether glass can be drawn: Windows' transparency effects are on (they go
    /// off with battery saver), and the blur has built so far.
    public static bool CanDraw => !_broken && Ui.AdvancedEffectsEnabled;

    /// Raised when the blur turns out not to build: whoever laid a tint over the
    /// glass makes it solid.
    public static event Action? Failed;

    public PaneBrush() => FallbackColor = Microsoft.UI.Colors.Transparent;

    protected override void OnConnected()
    {
        if (CompositionBrush is not null || !CanDraw) return;
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        try
        {
            _factory ??= compositor.CreateEffectFactory(
                new GaussianBlurEffect(new CompositionEffectSourceParameter("Backdrop"), Softness));
            var brush = _factory.CreateBrush();
            brush.SetSourceParameter("Backdrop", compositor.CreateBackdropBrush());
            CompositionBrush = brush;
        }
        catch (Exception e)
        {
            _broken = true;
            App.WriteCrash(new InvalidOperationException("Glass: the welcome's blur couldn't be built; its pane is solid.", e));
            Failed?.Invoke();
        }
    }

    protected override void OnDisconnected()
    {
        var old = CompositionBrush;
        CompositionBrush = null;
        Retire(old);
    }

    /// A brush that has just left the screen goes once the compositor has
    /// finished with it, not in the middle of the frame that swapped it out.
    static void Retire(CompositionBrush? old)
    {
        if (old is null) return;
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (queue is null || !queue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => old.Dispose())) old.Dispose();
    }
}
