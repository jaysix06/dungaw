namespace Dungaw.Wall;

/// What a panel, a field or a flyout is drawn as on each ground.
public enum GlassKind
{
    /// Solid and Mica: an opaque colour, as before glass.
    Opaque,
    /// Clear glass: what is behind, lightly blurred (just enough for text over
    /// a page to read), under a thinner sheet.
    Tint,
    /// Frosted glass: what is behind, blurred and brightened, under the colour.
    Blur,
}

/// The glass the panels, fields and flyouts are made of: what is behind them
/// blurred by 14 pixels, its colours made half again as strong, then pulled
/// toward white (light) or black (dark) so text always reads, under a sheet of
/// white (light) or near black (dark). Light mode matches a frosted card:
/// white at 42%, a bright edge brighter at the top, a soft shadow below.
/// Colours are 0xAARRGGBB.
public static class Glass
{
    public static GlassKind KindFor(string ground) => ground switch
    {
        "frosted" => GlassKind.Blur,
        "clear" => GlassKind.Tint,
        _ => GlassKind.Opaque,
    };

    /// The blur's standard deviation, in pixels: the frosted card's 14, and
    /// lighter on clear glass. (Unblurred, a page's text shows through a panel's
    /// own and neither reads.)
    public static double BlurFor(GlassKind kind) => kind == GlassKind.Tint ? 8 : 14;

    /// How much stronger the colours behind are made (1 = as they are).
    public static double Saturation(bool dark) => dark ? 1.4 : 1.5;

    /// What is behind is pulled toward white (light) or black (dark) before the
    /// sheet goes over it: each channel times scale, plus offset.
    public static (double Scale, double Offset) Lift(bool dark) => dark ? (0.7, 0) : (0.5, 0.5);

    /// The sheet's colour: white, or near black.
    public static uint Sheet(bool dark) => dark ? 0xFF1E1E22u : 0xFFFFFFFFu;

    /// How much of the sheet covers what is behind: less on clear glass.
    /// Transparency (0 = most of the space's colour, 1 = clearest) moves it a
    /// little either way.
    public static double SheetAlpha(GlassKind kind, bool dark, double clear)
    {
        if (kind == GlassKind.Opaque) return 1;
        double alpha = kind == GlassKind.Blur ? (dark ? 0.44 : 0.42) : (dark ? 0.36 : 0.32);
        alpha += (0.5 - Math.Clamp(clear, 0, 1)) * 0.2;
        return Math.Clamp(alpha, 0.2, 0.9);
    }

    /// The edge, top and bottom: bright at the top, where light would catch it.
    public static (uint Top, uint Bottom) Edge(GlassKind kind, bool dark) => kind == GlassKind.Opaque
        ? dark ? (0x26FFFFFFu, 0x26FFFFFFu) : (0x1A000000u, 0x1A000000u)
        : dark ? (0x38FFFFFFu, 0x12FFFFFFu) : (0xD9FFFFFFu, 0x8CFFFFFFu);

    /// A field's edge (the address bar): fainter than a panel's, none when opaque.
    public static (uint Top, uint Bottom) FieldEdge(GlassKind kind, bool dark) => kind == GlassKind.Opaque
        ? (0x00000000u, 0x00000000u)
        : dark ? (0x29FFFFFFu, 0x0DFFFFFFu) : (0xB3FFFFFFu, 0x66FFFFFFu);

    /// A field at rest and with the keyboard in it.
    public static (uint AtRest, uint Focused) Field(GlassKind kind, bool dark) => kind == GlassKind.Opaque
        ? dark ? (0x0FFFFFFFu, 0xFF262626u) : (0x0A000000u, 0xFFFFFFFFu)
        : dark ? (0x0FFFFFFFu, 0xB31E1E22u) : (0x59FFFFFFu, 0xC7FFFFFFu);

    // ------------------------------------------------------------ the field up top

    /// The address field above the page or in the tab bar stands out from the
    /// bar it sits on: a lighter fill than the bar, on every ground.
    public static uint BarField(GlassKind kind, bool dark, bool focused) => focused
        ? dark ? 0xE6262629u : 0xFFFFFFFFu
        : dark ? (kind == GlassKind.Opaque ? 0x1FFFFFFFu : 0x24FFFFFFu)
               : (kind == GlassKind.Opaque ? 0xD9FFFFFFu : 0x99FFFFFFu);

    /// Its edge: catching the light along the top, a fine line along the bottom.
    public static (uint Top, uint Bottom) BarFieldEdge(bool dark, bool focused) => dark
        ? focused ? (0x66FFFFFFu, 0x33FFFFFFu) : (0x40FFFFFFu, 0x17FFFFFFu)
        : focused ? (0xFFFFFFFFu, 0x40000000u) : (0xE6FFFFFFu, 0x29000000u);

    /// The glow round it: a soft shadow on light, a faint light on dark; more
    /// of it while it has the keyboard.
    public static (uint Colour, double Down, double Soft) BarGlow(bool dark, bool focused) => dark
        ? (focused ? 0x33FFFFFFu : 0x1AFFFFFFu, 0, focused ? 16 : 12)
        : (focused ? 0x38101828u : 0x24101828u, focused ? 3 : 2, focused ? 16 : 10);

    /// The shadow under a panel: its colour, how far down and how soft.
    public static (uint Colour, double Down, double Soft) Shadow(GlassKind kind, bool dark) =>
        (dark ? 0x73000000u : kind == GlassKind.Opaque ? 0x1F101828u : 0x29101828u, 18, 40);

    /// The dim behind a panel: lighter on glass, so the blur has something to show.
    public static uint Scrim(GlassKind kind, bool dark) => kind == GlassKind.Opaque
        ? dark ? 0x66000000u : 0x33000000u
        : dark ? 0x4D000000u : 0x1A000000u;

    /// The colour matrix that strengthens the colours (CSS saturate) and then
    /// lifts them: 5 rows (red, green, blue, alpha in, and a constant) of 4
    /// columns (red, green, blue, alpha out), as Direct2D's colour matrix takes it.
    public static float[] Matrix(double saturation, double scale, double offset)
    {
        double s = saturation;
        // CSS Filter Effects' saturate, as rows of what each output takes from red, green, blue.
        double[,] sat =
        {
            { 0.213 + 0.787 * s, 0.715 - 0.715 * s, 0.072 - 0.072 * s },
            { 0.213 - 0.213 * s, 0.715 + 0.285 * s, 0.072 - 0.072 * s },
            { 0.213 - 0.213 * s, 0.715 - 0.715 * s, 0.072 + 0.928 * s },
        };
        var m = new float[20];
        for (int input = 0; input < 3; input++)
            for (int output = 0; output < 3; output++)
                m[input * 4 + output] = (float)(sat[output, input] * scale);
        m[3 * 4 + 3] = 1; // alpha stays
        for (int output = 0; output < 3; output++) m[4 * 4 + output] = (float)offset;
        return m;
    }

    /// The matrix applied to one colour (0..1 channels), clamped as Direct2D clamps it.
    public static (double R, double G, double B) Apply(float[] m, double r, double g, double b)
    {
        double Out(int c) => Math.Clamp(r * m[c] + g * m[4 + c] + b * m[8 + c] + m[16 + c], 0, 1);
        return (Out(0), Out(1), Out(2));
    }

    /// A colour with another alpha.
    public static uint WithAlpha(uint colour, double alpha) =>
        ((uint)Math.Round(Math.Clamp(alpha, 0, 1) * 255) << 24) | (colour & 0x00FFFFFFu);
}
