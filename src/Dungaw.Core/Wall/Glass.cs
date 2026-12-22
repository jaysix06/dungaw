namespace Dungaw.Wall;

/// What a field, and the edge of a panel, is drawn as on each ground.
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

/// The colours of glass for fields, panels' edges and the dim behind panels:
/// a bright edge brighter at the top, a soft shadow below. Colours are 0xAARRGGBB.
public static class Glass
{
    public static GlassKind KindFor(string ground) => ground switch
    {
        "frosted" => GlassKind.Blur,
        "clear" => GlassKind.Tint,
        _ => GlassKind.Opaque,
    };

    /// Panels, flyouts and menus: solid on a solid window, Mica on every other.
    public static bool PanelsAreMica(string ground) => ground != "solid";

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

    /// A colour with another alpha.
    public static uint WithAlpha(uint colour, double alpha) =>
        ((uint)Math.Round(Math.Clamp(alpha, 0, 1) * 255) << 24) | (colour & 0x00FFFFFFu);
}
