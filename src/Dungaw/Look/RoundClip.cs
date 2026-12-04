using System.Numerics;
using Microsoft.UI.Composition;

namespace Dungaw.Look;

/// Round corners cut on a composition visual: what is drawn in it shows only
/// inside a width × height rectangle with corners of the given radius. The cut
/// is hard (pixel by pixel), not smoothed like XAML's own round corners.
public static class RoundClip
{
    public static void Set(Visual visual, float width, float height, float radius)
    {
        if (width <= 0 || height <= 0) return;
        if (visual.Clip is CompositionGeometricClip { Geometry: CompositionRoundedRectangleGeometry shape })
        {
            shape.Size = new Vector2(width, height);
            shape.CornerRadius = new Vector2(radius);
            return;
        }
        var compositor = visual.Compositor;
        var round = compositor.CreateRoundedRectangleGeometry();
        round.Size = new Vector2(width, height);
        round.CornerRadius = new Vector2(radius);
        visual.Clip = compositor.CreateGeometricClip(round);
    }
}
