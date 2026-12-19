namespace Dungaw.Wall;

/// The set backgrounds: pictures that may be shared freely, bundled in
/// Assets/Walls (credits in CREDITS.md there), and the plain colours and
/// gradients, drawn at any size.
public static class Sources
{
    public sealed record Photo(string Id, string Name, string Credit, string From)
    {
        /// The artist and licence, as the pictures' licences ask to be shown.
        public string CreditLine => $"By {Credit}, from {From}";
    }

    public static readonly IReadOnlyList<Photo> Photos =
    [
        new("scarlet-tree", "Scarlet Tree", "axo1otl, CC BY-SA 4.0", "KDE Plasma"),
        new("point-of-view", "Point of View", "David Revoy, CC BY 4.0", "peppercarrot.com"),
        new("autumn-run", "Autumn Run", "David Revoy, CC BY 4.0", "peppercarrot.com"),
        new("komona-sunset", "Komona sunset", "David Revoy, CC BY 4.0", "peppercarrot.com"),
        new("mountain", "Mountain", "Andy Betts, CC BY-SA 4.0", "KDE Plasma"),
        new("great-wave", "The Great Wave", "Katsushika Hokusai, restored by Bivano, CC0", "Wikimedia Commons"),
        new("junks", "Junks in Inatori Bay", "Takahashi Shōtei, public domain", "Wikimedia Commons"),
        new("red-sunset", "Red Sunset on the Dnieper", "Arkhip Kuindzhi, public domain", "Wikimedia Commons"),
    ];

    /// A built-in id, as saved, to the picture it is now: the photos before 1.1.25,
    /// and the scenes Dungaw once drew in code, come back as the picture nearest them.
    public static Photo PhotoFor(string id) =>
        Find(id) ?? Find(id switch
        {
            "lake" or "winter" or "glacier" => "mountain",
            "waves" or "sea" => "great-wave",
            "beach" => "komona-sunset",
            "lavender" or "bloom" or "hills" => "autumn-run",
            "aurora" => "point-of-view",
            "city" => "junks",
            _ => "",
        }) ?? Photos[0];

    static Photo? Find(string id) => Photos.FirstOrDefault(p => p.Id == id);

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
