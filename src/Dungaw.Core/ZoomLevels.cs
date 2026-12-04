namespace Dungaw;

/// A page's zoom, worked out from what the page sees: zooming in changes its
/// devicePixelRatio, which is the zoom times the display's own scale.
public static class ZoomLevels
{
    /// The steps Ctrl+Plus and Ctrl+Minus go through.
    static readonly int[] Steps = [25, 33, 50, 67, 75, 80, 90, 100, 110, 125, 150, 175, 200, 250, 300, 400, 500];

    /// The zoom in percent: the nearest step when it's that close, else rounded.
    public static int Percent(double devicePixelRatio, double displayScale)
    {
        if (!(devicePixelRatio > 0) || !(displayScale > 0)) return 100;
        double raw = devicePixelRatio / displayScale * 100;
        int nearest = Steps.MinBy(s => Math.Abs(s - raw));
        return Math.Abs(nearest - raw) <= nearest * 0.03 ? nearest : (int)Math.Round(raw);
    }
}
