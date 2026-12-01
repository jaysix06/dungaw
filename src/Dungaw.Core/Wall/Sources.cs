namespace Dungaw.Wall;

/// The set backgrounds: photographs from Wikimedia Commons' Featured pictures,
/// bundled in Assets/Walls (credits in CREDITS.md there), and the plain colours
/// and gradients, drawn at any size.
public static class Sources
{
    public sealed record Photo(string Id, string Name, string Credit)
    {
        /// The photographer and licence, as each photo's licence asks to be shown.
        public string CreditLine => $"Photo: {Credit}, from Wikimedia Commons";
    }

    public static readonly IReadOnlyList<Photo> Photos =
    [
        new("aurora", "Aurora", "Stephan Sprinz, CC BY 4.0"),
        new("lake", "Mountain lake", "Vyacheslav Argenberg, CC BY 4.0"),
        new("winter", "Winter mountains", "Radek Kucharski, CC BY 4.0"),
        new("glacier", "Glacier", "Vyacheslav Argenberg, CC BY 4.0"),
        new("waves", "Breaking waves", "Christian Ferrer, CC BY 4.0"),
        new("beach", "Beach sunset", "Christian Ferrer, CC BY 4.0"),
        new("lavender", "Lavender field", "Wilfredor, CC0"),
        new("city", "City at night", "Wilfredor, CC0"),
    ];

    /// A built-in id, as saved, to the photo it is now: the scenes Dungaw once
    /// drew in code come back as the photo nearest them.
    public static Photo PhotoFor(string id) =>
        Photos.FirstOrDefault(p => p.Id == id) ?? id switch
        {
            "hills" => Photos[1],
            "sea" => Photos[5],
            "bloom" => Photos[6],
            _ => Photos[0],
        };

    public static Pixels Solid(string hex, int width, int height)
    {
        var p = new Pixels(width, height);
        Array.Fill(p.Data, Pixels.Parse(hex));
        return p;
    }

    /// Top colour to bottom colour.
    public static Pixels Gradient(string topHex, string bottomHex, int width, int height)
    {
        uint top = Pixels.Parse(topHex), bottom = Pixels.Parse(bottomHex);
        var p = new Pixels(width, height);
        for (int y = 0; y < height; y++)
        {
            var c = Pixels.Mix(top, bottom, height == 1 ? 0 : (double)y / (height - 1));
            Array.Fill(p.Data, c, y * width, width);
        }
        return p;
    }
}
