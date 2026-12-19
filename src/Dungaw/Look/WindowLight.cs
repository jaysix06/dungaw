using System.Numerics;
using Dungaw.Wall;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dungaw.Look;

/// The welcome's ground, as on the phone: a plain dark or pale wall with light
/// falling on it through a window at the top left, four panes with the frame's
/// cross between them. It brightens as the welcome opens, sways slowly, and moves
/// on a little with each step. A new theme spreads out from where it was chosen.
///
/// The light is two small pictures (LightShapes) on the composition thread, which
/// only turns, moves and fades them. With animation effects off it stands still.
public sealed partial class WindowLight : Grid
{
    static readonly Color DarkGround = Color.FromArgb(255, 0x0C, 0x0C, 0x0F), LightGround = Color.FromArgb(255, 0xDF, 0xDF, 0xE4);

    /// How bright the glow and the beam are drawn: on the pale ground it takes
    /// far more white to show as light.
    static (float Glow, float Beam) Strength(bool dark) => dark ? (0.17f, 0.20f) : (0.80f, 0.85f);

    const int SpreadMs = 820;

    readonly SolidColorBrush _ground = new(DarkGround);
    readonly Canvas _spreadHost = new() { IsHitTestVisible = false }, _lightHost = new() { IsHitTestVisible = false };

    ContainerVisual? _source, _pan, _sway;
    SpriteVisual? _glow, _beam;
    bool _dark = true;
    float _step;
    int _spread;

    static LoadedImageSurface? _glowPicture, _beamPicture;

    public WindowLight()
    {
        Background = _ground;
        Children.Add(_spreadHost);
        Children.Add(_lightHost);
        SizeChanged += (_, _) => Fit();
    }

    static Compositor C => CompositionTarget.GetCompositorForCurrentThread();

    static LoadedImageSurface Picture(int width, int height, byte[] pixels) =>
        LoadedImageSurface.StartLoadFromStream(new MemoryStream(Png.Encode(width, height, pixels)).AsRandomAccessStream());

    void Build()
    {
        if (_source is not null) return;
        _glowPicture ??= Picture(192, 192, LightShapes.Glow(192));
        _beamPicture ??= Picture(224, 640, LightShapes.Beam(224, 640));

        _glow = C.CreateSpriteVisual();
        _glow.Brush = Filled(_glowPicture);
        _beam = C.CreateSpriteVisual();
        _beam.Brush = Filled(_beamPicture);
        _sway = C.CreateContainerVisual();
        _sway.Children.InsertAtTop(_beam);
        _pan = C.CreateContainerVisual();
        _pan.Children.InsertAtTop(_sway);
        _source = C.CreateContainerVisual();
        _source.Children.InsertAtTop(_glow);
        _source.Children.InsertAtTop(_pan);
        ElementCompositionPreview.SetElementChildVisual(_lightHost, _source);
        Fit();
    }

    static CompositionSurfaceBrush Filled(LoadedImageSurface picture)
    {
        var brush = C.CreateSurfaceBrush(picture);
        brush.Stretch = CompositionStretch.Fill;
        return brush;
    }

    // ------------------------------------------------------------ where it falls

    Vector3 SourceAt(float step) => new((float)ActualWidth * (0.04f + 0.16f * step), (float)ActualHeight * -0.08f, 0);

    /// The beam's turn: it leans well to the right, across a wide window, and
    /// comes round a little as the steps go by.
    static float TurnAt(float step) => -52 + 14 * step;

    void Fit()
    {
        if (_source is null || ActualWidth <= 0 || ActualHeight <= 0) return;
        float w = (float)ActualWidth, h = (float)ActualHeight;
        float round = Math.Max(w, h) * 1.5f;
        _glow!.Size = new Vector2(round, round);
        _glow.Offset = new Vector3(-round / 2, -round / 2, 0);
        // It starts well outside, so its top edge stays out of sight however it turns.
        float wide = h * 0.72f, before = h * 0.34f, reach = MathF.Sqrt(w * w + h * h) * 1.15f + before;
        _beam!.Size = new Vector2(wide, reach);
        _beam.Offset = new Vector3(-wide / 2, -before, 0);
        _source.Offset = SourceAt(_step);
        _pan!.RotationAngleInDegrees = TurnAt(_step);
    }

    // ------------------------------------------------------------ its life

    /// From the start: the ground at once, the light coming up over it. ms: how
    /// long that takes (0 for at once).
    public void Open(bool dark, int ms)
    {
        Build();
        _spread++;
        ElementCompositionPreview.SetElementChildVisual(_spreadHost, null);
        _dark = dark;
        _ground.Color = dark ? DarkGround : LightGround;
        _step = 0;
        Fit();
        Brighten(ms, from: 0);
        Sway();
    }

    void Brighten(int ms, float? from = null)
    {
        var (glow, beam) = Strength(_dark);
        Fade(_glow!, glow, ms, from);
        Fade(_beam!, beam, ms, from);
    }

    static void Fade(Visual v, float to, int ms, float? from)
    {
        if (!Motion.On || ms <= 0) { v.Opacity = to; return; }
        var a = C.CreateScalarKeyFrameAnimation();
        if (from is { } f) a.InsertKeyFrame(0, f);
        else a.InsertExpressionKeyFrame(0, "this.StartingValue");
        a.InsertKeyFrame(1, to, Motion.Out());
        a.Duration = TimeSpan.FromMilliseconds(ms);
        v.StartAnimation("Opacity", a);
    }

    void Sway()
    {
        if (!Motion.On || !PaneBrush.CanDraw) { _sway!.RotationAngleInDegrees = 0; return; }
        var a = C.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0, 0);
        a.InsertKeyFrame(0.25f, 2.6f, Motion.InOut());
        a.InsertKeyFrame(0.75f, -2.6f, Motion.InOut());
        a.InsertKeyFrame(1, 0, Motion.InOut());
        a.Duration = TimeSpan.FromSeconds(26);
        a.IterationBehavior = AnimationIterationBehavior.Forever;
        _sway!.StartAnimation("RotationAngleInDegrees", a);
    }

    /// The welcome has gone: nothing is left moving.
    public void Stop()
    {
        if (_sway is null) return;
        _sway.StopAnimation("RotationAngleInDegrees");
        _sway.RotationAngleInDegrees = 0;
    }

    /// How far through the welcome it is (0..1): the light moves on.
    public void MoveTo(double step)
    {
        _step = (float)Math.Clamp(step, 0, 1);
        if (_source is null) return;
        if (!Motion.On) { Fit(); return; }
        var move = C.CreateVector3KeyFrameAnimation();
        move.InsertKeyFrame(1, SourceAt(_step), Motion.Drawer());
        move.Duration = TimeSpan.FromMilliseconds(1600);
        _source.StartAnimation("Offset", move);
        var turn = C.CreateScalarKeyFrameAnimation();
        turn.InsertKeyFrame(1, TurnAt(_step), Motion.Drawer());
        turn.Duration = TimeSpan.FromMilliseconds(1600);
        _pan!.StartAnimation("RotationAngleInDegrees", turn);
    }

    /// Light or dark was chosen: the new ground spreads out from a point in this
    /// element (from), or is there at once.
    public async void Change(bool dark, Windows.Foundation.Point? from)
    {
        if (dark == _dark) return;
        _dark = dark;
        int turn = ++_spread;
        var to = dark ? DarkGround : LightGround;
        Brighten(SpreadMs);
        if (from is not { } at || !Motion.On)
        {
            ElementCompositionPreview.SetElementChildVisual(_spreadHost, null);
            _ground.Color = to;
            return;
        }
        float w = (float)ActualWidth, h = (float)ActualHeight, x = (float)at.X, y = (float)at.Y;
        float far = new Vector2(Math.Max(x, w - x), Math.Max(y, h - y)).Length();
        var circle = C.CreateEllipseGeometry();
        circle.Center = new Vector2(x, y);
        var shape = C.CreateSpriteShape(circle);
        shape.FillBrush = C.CreateColorBrush(to);
        var visual = C.CreateShapeVisual();
        visual.Size = new Vector2(w, h);
        visual.Shapes.Add(shape);
        ElementCompositionPreview.SetElementChildVisual(_spreadHost, visual);
        var grow = C.CreateVector2KeyFrameAnimation();
        grow.InsertKeyFrame(0, Vector2.Zero);
        grow.InsertKeyFrame(1, new Vector2(far), Motion.Drawer());
        grow.Duration = TimeSpan.FromMilliseconds(SpreadMs);
        circle.StartAnimation("Radius", grow);
        await Task.Delay(SpreadMs + 40);
        // Chosen again meanwhile: that one finishes it.
        if (turn != _spread) return;
        _ground.Color = to;
        ElementCompositionPreview.SetElementChildVisual(_spreadHost, null);
    }
}
