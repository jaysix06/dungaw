namespace Dungaw.Wall;

/// Where a picture sits in a frame it covers: as large as it must be to fill the
/// frame, times a zoom, around a point of the picture (0..1 across and down) that
/// you moved to the middle. Never so far that the frame shows past its edge.
/// The wall and the framer in Settings both place a picture with this, so what
/// you frame is what a blank tab shows.
public static class Framing
{
    public const double MaxZoom = 4;

    /// The picture's scale, and how far into the scaled picture the frame's left
    /// and top edges fall.
    public static (double Scale, double OffX, double OffY) Place(
        int srcWidth, int srcHeight, double dstWidth, double dstHeight,
        double focusX = 0.5, double focusY = 0.5, double zoom = 1)
    {
        double scale = Math.Max(dstWidth / srcWidth, dstHeight / srcHeight) * Math.Clamp(zoom, 1, MaxZoom);
        double w = srcWidth * scale, h = srcHeight * scale;
        double offX = Math.Clamp(Math.Clamp(focusX, 0, 1) * w - dstWidth / 2, 0, Math.Max(0, w - dstWidth));
        double offY = Math.Clamp(Math.Clamp(focusY, 0, 1) * h - dstHeight / 2, 0, Math.Max(0, h - dstHeight));
        return (scale, offX, offY);
    }

    /// The point of the picture in the frame's middle, for a placement: the focus
    /// that gives it back (a focus that went past an edge comes back inside).
    public static (double X, double Y) Focus(int srcWidth, int srcHeight, double dstWidth, double dstHeight,
        double scale, double offX, double offY) =>
        ((offX + dstWidth / 2) / (srcWidth * scale), (offY + dstHeight / 2) / (srcHeight * scale));
}
