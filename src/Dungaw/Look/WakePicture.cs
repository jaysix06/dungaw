using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Dungaw.Look;

/// A sleeping tab's picture, laid over its page while the page is made again.
/// It comes in sharp, as the page was last seen, and softens into a blur: what's
/// there isn't the page yet. Once the page has loaded, the picture dissolves into
/// it (more blur, a little larger, fading) as the page settles to its size below.
/// Clicks go through it to the page.
public sealed partial class WakePicture : Grid
{
    /// The blur while the page loads, and as the picture goes (standard deviations, in pixels).
    const float Waiting = 14, Gone = 36;
    /// Softening as it comes in, and dissolving as it goes.
    const int SoftenMs = 300, DissolveMs = 440;

    /// What can be animated on the brush. A real array: a collection expression
    /// passed as IEnumerable makes a list type WinRT can't be handed.
    static readonly string[] BlurLive = ["Blur.BlurAmount"];

    readonly SpriteVisual _sprite;
    readonly LoadedImageSurface _surface;
    readonly CompositionEffectBrush? _blur;
    readonly float _radius;

    public WakePicture(byte[] jpeg, float radius)
    {
        IsHitTestVisible = false;
        _radius = radius;
        var compositor = ElementCompositionPreview.GetElementVisual(this).Compositor;

        var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        // Not disposed: that would close the stream under it, before the picture is read.
        var write = stream.AsStreamForWrite();
        write.Write(jpeg);
        write.Flush();
        stream.Seek(0);
        _surface = LoadedImageSurface.StartLoadFromStream(stream);
        _surface.LoadCompleted += (_, e) =>
        {
            stream.Dispose();
            if (e.Status == LoadedImageSourceLoadStatus.Success) Soften();
        };

        var picture = compositor.CreateSurfaceBrush(_surface);
        // As big as the page, the top kept where it was if the page's shape changed since.
        picture.Stretch = CompositionStretch.UniformToFill;
        picture.HorizontalAlignmentRatio = 0.5f;
        picture.VerticalAlignmentRatio = 0;

        _sprite = compositor.CreateSpriteVisual();
        try
        {
            var graph = new GaussianBlurEffect(new CompositionEffectSourceParameter("Picture"), 0) { Name = "Blur" };
            _blur = compositor.CreateEffectFactory(graph, BlurLive).CreateBrush();
            _blur.SetSourceParameter("Picture", picture);
            _sprite.Brush = _blur;
        }
        catch (Exception e)
        {
            // No effects (a remote session, a basic display driver): the picture as it is.
            App.Debug($"wake picture without blur: {e.Message}");
            _sprite.Brush = picture;
        }
        ElementCompositionPreview.SetElementChildVisual(this, _sprite);

        SizeChanged += (_, e) => Fit((float)e.NewSize.Width, (float)e.NewSize.Height);
        Unloaded += (_, _) =>
        {
            ElementCompositionPreview.SetElementChildVisual(this, null);
            _sprite.Dispose();
            _blur?.Dispose();
            picture.Dispose();
            _surface.Dispose();
        };
    }

    void Fit(float width, float height)
    {
        _sprite.Size = new Vector2(width, height);
        _sprite.CenterPoint = new Vector3(width / 2, height / 2, 0);
        RoundClip.Set(_sprite, width, height, _radius);
    }

    /// From sharp to the waiting blur. (With Windows' animation effects off, at once.)
    void Soften() =>
        _blur?.StartAnimation("Blur.BlurAmount", Motion.Scalar("Blur.BlurAmount", 0, Waiting, SoftenMs, 0, Motion.Out()));

    /// The page is ready: the picture dissolves into it.
    public Task DissolveAsync()
    {
        if (_blur is not null)
        {
            // From wherever the softening has got to: a page that loads at once cuts it short.
            var blur = Motion.Scalar("Blur.BlurAmount", 0, Gone, DissolveMs, 0, Motion.Out());
            blur.InsertExpressionKeyFrame(0, "this.StartingValue");
            _blur.StartAnimation("Blur.BlurAmount", blur);
        }
        _sprite.StartAnimation("Scale", Motion.Vector("Scale", Vector3.One, new(1.035f, 1.035f, 1), DissolveMs, 0, Motion.Drawer()));
        _sprite.StartAnimation("Opacity", Motion.Scalar("Opacity", 1, 0, DissolveMs, 0, Motion.Out()));
        return Motion.Done(0, DissolveMs);
    }

    /// How long the page below takes to settle as the picture dissolves.
    public const int SettleMs = DissolveMs;
}
