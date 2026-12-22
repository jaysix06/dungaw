namespace Dungaw.Store;

public sealed class SavedTab
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public bool Pinned { get; set; }
}

/// Two tabs shown side by side (indexes into their space's Tabs), and where the divider sits.
public sealed class SavedSplit
{
    public int Left { get; set; }
    public int Right { get; set; }
    public double Ratio { get; set; } = 0.5;
}

/// A named set of tabs and pins (Work, Home...), each with its own icon and colour.
public sealed class SavedSpace
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Home";
    /// A Segoe Fluent Icons glyph, as text.
    public string Icon { get; set; } = SpaceLook.Icons[0];
    /// #RRGGBB.
    public string Accent { get; set; } = SpaceLook.Accents[0];
    public List<SavedTab> Tabs { get; set; } = [];
    public int SelectedIndex { get; set; }
    public List<SavedSplit> Splits { get; set; } = [];
    /// The engine profile its pages open in: its own cookies, sign-ins and site
    /// storage. Null in a session saved before spaces had their own.
    public string? Profile { get; set; }

    /// Every tab in it is private: nothing goes into history, its tabs aren't
    /// kept for the next launch, and what sites keep is forgotten as Dungaw closes.
    public bool Private { get; set; }
    /// Asked for before its tabs are shown; null for none.
    public SpaceLock? Lock { get; set; }

    /// The profile a new space gets: one of its own, named after it.
    public static string ProfileFor(string spaceId) => "space-" + spaceId;
    /// A private space's: kept in memory only, shared by its tabs while Dungaw runs.
    public static string PrivateProfileFor(string spaceId) => "privatespace-" + spaceId;
}

/// What a space is locked with: a PIN or a password, kept only as a salted hash.
public sealed class SpaceLock
{
    public const string Pin = "pin";
    public const string Password = "password";
    const int Rounds = 120_000;

    /// "pin" or "password".
    public string Kind { get; set; } = Pin;
    public string Salt { get; set; } = "";
    public string Hash { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsPin => Kind == Pin;

    public static SpaceLock Make(string kind, string secret)
    {
        var salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        return new SpaceLock { Kind = kind, Salt = Convert.ToBase64String(salt), Hash = Convert.ToBase64String(Derive(secret, salt)) };
    }

    public bool Matches(string secret)
    {
        try
        {
            var expected = Convert.FromBase64String(Hash);
            return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                Derive(secret, Convert.FromBase64String(Salt)), expected);
        }
        catch (FormatException) { return false; }
    }

    static byte[] Derive(string secret, byte[] salt) =>
        System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(secret, salt, Rounds,
            System.Security.Cryptography.HashAlgorithmName.SHA256, 32);

    public const int ShortestPin = 4, LongestPin = 12, ShortestPassword = 4;

    /// What's wrong with a new PIN or password and its second typing, in a few
    /// words; null when it will do.
    public static string? Problem(string kind, string secret, string again)
    {
        if (kind == Pin)
        {
            if (secret.Length < ShortestPin) return $"At least {ShortestPin} digits";
            if (secret.Length > LongestPin) return $"At most {LongestPin} digits";
            if (!secret.All(char.IsAsciiDigit)) return "Digits only";
        }
        else if (secret.Length < ShortestPassword) return $"At least {ShortestPassword} characters";
        if (again != secret) return "The two don't match";
        return null;
    }
}

/// The open tabs, so they come back at launch. Private tabs are never saved.
public sealed class SessionState
{
    public List<SavedSpace> Spaces { get; set; } = [];
    public string? ActiveSpace { get; set; }

    // Before spaces: one row of tabs. Read once, moved into the first space.
    public List<SavedTab>? Tabs { get; set; }
    public int? SelectedIndex { get; set; }

    /// The spaces to restore: what was saved, or the old single row as "Home".
    public List<SavedSpace> SpacesOrMigrated()
    {
        if (Spaces.Count > 0) return Spaces;
        return [new SavedSpace { Tabs = Tabs ?? [], SelectedIndex = SelectedIndex ?? 0 }];
    }

    /// The profile everyday tabs used before spaces had their own. Its sign-ins
    /// and extensions stay with the first space.
    public const string SharedProfile = "default";

    /// Gives every space without a profile one: the first keeps the shared one
    /// (and so what you were signed in to), the others get their own.
    public static void AssignProfiles(IList<SavedSpace> spaces)
    {
        bool sharedTaken = spaces.Any(s => s.Profile == SharedProfile);
        foreach (var space in spaces)
        {
            if (!string.IsNullOrEmpty(space.Profile)) continue;
            if (space.Private) { space.Profile = SavedSpace.PrivateProfileFor(space.Id); continue; }
            space.Profile = sharedTaken ? SavedSpace.ProfileFor(space.Id) : SharedProfile;
            sharedTaken = true;
        }
    }
}

/// The icons and colours a space can have.
public static class SpaceLook
{
    /// Home, briefcase, globe, heart, book, game, music, shopping, code, star, leaf, camera,
    /// then movies, travel, school, money, art, people. Glyphs of Segoe Fluent Icons.
    public static readonly string[] Icons =
    [
        "", "", "", "", "", "",
        "", "", "", "", "", "",
        "", "", "", "", "", "",
    ];

    public static readonly string[] Accents =
        ["#3D8BFD", "#2F9E6E", "#E0812B", "#D9467A", "#8A5CF6", "#16A3B8", "#C9A227", "#6B7280"];
}

public enum Theme { System, Light, Dark }

public static class Themes
{
    /// The modes to choose from, as Settings and the welcome name them.
    public static readonly IReadOnlyList<(Theme Theme, string Name)> All =
        [(Theme.System, "Same as Windows"), (Theme.Light, "Light"), (Theme.Dark, "Dark")];
}

/// How the window looks (Settings › Appearance and the sections after it), as Search has it.
public sealed class LookPrefs
{
    /// The ground the column and the page sit on: "solid" (an opaque colour),
    /// "mica" (Windows' soft tint of the wallpaper), "frosted" (glass: what is
    /// behind the window, blurred) or "clear" (glass: what is behind the
    /// window, as it is, under the space's colour).
    public string? Ground { get; set; }
    /// Before Ground: true was frosted glass.
    public bool Glass { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string GroundNow => Ground is "solid" or "mica" or "frosted" or "clear" ? Ground : Glass ? "frosted" : "mica";
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsGlass => GroundNow is "frosted" or "clear";

    /// The grounds to choose from, with what each is.
    public static readonly IReadOnlyList<(string Id, string Name, string About)> Grounds =
    [
        ("solid", "Solid", "An opaque colour: dark grey, or on light a pale grey with a touch of the space's."),
        ("mica", "Mica", "Windows' Mica: a soft tint of your desktop picture. Nothing behind the window shows."),
        ("frosted", "Frosted glass", "What's behind the window, blurred. With Windows' transparency effects off, or battery saver on, Windows shows a plain colour instead."),
        ("clear", "Clear glass", "What's behind the window, as it is, under the space's colour. Transparency sets how much."),
    ];

    /// What the ground in use is, in a sentence.
    [System.Text.Json.Serialization.JsonIgnore]
    public string GroundAbout => Grounds.First(g => g.Id == GroundNow).About;

    public void PickGround(string id)
    {
        Ground = id;
        Glass = false;
    }
    /// Glass only: from the space's colour on the glass (0) to clear glass (1).
    public double GlassClear { get; set; } = 0.5;
    /// Glass only: a fine speckle over it, from none (0) to as much as still
    /// reads as glass (1).
    public double GlassGrain { get; set; } = 0.35;
    /// The page with a little room around it and rounded corners; off, it
    /// goes edge to edge.
    public bool PageCard { get; set; } = true;
    /// Tabs across the top: only a few pixels above and below them.
    public bool CompactTabBar { get; set; }
    /// Taller rows and larger titles in the column.
    public bool RoomyTabs { get; set; }
    /// The window's close, minimize and maximize as three dots at its top left
    /// (Mac style); off, Windows' own buttons at its top right.
    public bool MacWindowButtons { get; set; } = true;
    /// Back, forward and reload; off, the keys still work and the tabs get the room.
    public bool NavButtons { get; set; } = true;
    /// With the column folded away, the pointer at the window's left edge
    /// brings it out over the page.
    public bool SidebarAtEdge { get; set; } = true;
    /// A thin line along the page's top while it loads.
    public bool LoadingLine { get; set; } = true;
    /// A link's address in the page's corner while the pointer is on it (the
    /// engine's own status bubble). Off: nothing over the page but the page.
    public bool LinkPreview { get; set; }
    /// With Dungaw dark, pages that have no dark look of their own are darkened
    /// too (the engine's own auto dark; from the next start).
    public bool DarkenPages { get; set; }
    /// Thin scroll bars over the page that come up as it scrolls and fade
    /// when it stops (from the next start). A new name for what was
    /// FadeScrollbars (off by default), so everyone starts with them on.
    public bool ThinScrollbars { get; set; } = true;
    /// Sound played from the engine's main process, which Dungaw starts itself,
    /// not from a process of its own one level further down: apps that share a
    /// window with its sound (Discord) find it there (from the next start).
    /// Off unless chosen, since it changes how the engine starts. A new name for
    /// 1.1.9's ShareSound (on by default there), so everyone starts with it off.
    public bool ShareSoundInEngine { get; set; }
    /// Bookmarks in a row above the page; as icons only (names on hover); only
    /// on new tabs.
    public bool BookmarksBar { get; set; }
    public bool BookmarksBarIconsOnly { get; set; }
    public bool BookmarksBarNewTabOnly { get; set; }
    /// Ctrl+Q leaves the column as a narrow strip of icons instead of folding it away.
    public bool FoldToIcons { get; set; }
    /// The column's right edge can be dragged to make it wider or narrower.
    public bool ResizableSidebar { get; set; }
    /// Tabs show the site's first letter instead of its icon.
    public bool Letters { get; set; }
    /// What another tab is playing, at the foot of the column: pause it, play it
    /// again or go to it.
    public bool NowPlaying { get; set; } = true;
    /// With tabs down the side, the address field sits above the page, in the
    /// middle of the title bar; off, it is at the top of the column.
    public bool AddressAbovePage { get; set; } = true;
    /// The address field shows only the site ("github.com"), in its middle, and
    /// the whole address once it's clicked.
    public bool MinimalAddress { get; set; } = true;
    /// The address field's width above the page, or with the tabs across the top.
    public double AddressWidth { get; set; } = 320;

    /// How much of the colour lies on the glass: the most there can be and the
    /// window still reads as glass, down to none.
    public static double TintOpacity(double clear) => (1 - Math.Clamp(clear, 0, 1)) * 0.7;
    /// The grain's opacity: no further than still reads as glass, not noise.
    public static double GrainOpacity(double grain) => Math.Clamp(grain, 0, 1) * 0.11;
}

/// What the wall is a picture of.
public enum WallKind { None, Photo, Colour, Gradient, Picture }

/// The wall behind a blank tab (Settings › Blank tab).
public sealed class WallPrefs
{
    /// "none", "builtin:mountain", "color:#RRGGBB", "gradient:#RRGGBB,#RRGGBB" or "picture:C:\path".
    /// Unless chosen otherwise, Scarlet Tree through Atkinson.
    public string Source { get; set; } = PhotoSource("scarlet-tree");

    static readonly (string Prefix, WallKind Kind)[] Prefixes =
        [("builtin:", WallKind.Photo), ("color:", WallKind.Colour), ("gradient:", WallKind.Gradient), ("picture:", WallKind.Picture)];

    public static WallKind KindOf(string source)
    {
        foreach (var (prefix, kind) in Prefixes)
            if (source.StartsWith(prefix, StringComparison.Ordinal)) return kind;
        return WallKind.None;
    }

    /// What follows the kind in a source: a photo's id, a colour, "top,bottom" or a path.
    public static string ArgumentOf(string source) => source.IndexOf(':') is var i and >= 0 ? source[(i + 1)..] : "";

    /// The source for one of the bundled photos.
    public static string PhotoSource(string id) => "builtin:" + id;

    [System.Text.Json.Serialization.JsonIgnore]
    public WallKind Kind => KindOf(Source);

    /// The bundled photo shown, or null for any other kind (a retired one's id gives the one nearest it).
    [System.Text.Json.Serialization.JsonIgnore]
    public Wall.Sources.Photo? Photo => Kind == WallKind.Photo ? Wall.Sources.PhotoFor(ArgumentOf(Source)) : null;
    public Wall.Effect Effect { get; set; } = Wall.Effect.Atkinson;
    public int Size { get; set; } = 4;
    public double Contrast { get; set; } = 1.0;
    /// Characters and halftone in the picture's colours (true) or ink on paper.
    public bool Colored { get; set; } = true;
    public string Ramp { get; set; } = "classic";
    /// Your picture's framing (Settings › Blank tab): the point of it in the middle
    /// of the page, 0..1 across and down, and how far it's zoomed in (1 fills the page).
    public double PictureX { get; set; } = 0.5;
    public double PictureY { get; set; } = 0.5;
    public double PictureZoom { get; set; } = 1;

    /// A new picture starts centred and filling the page.
    public void ResetFraming() => (PictureX, PictureY, PictureZoom) = (0.5, 0.5, 1);

    public string InkLight { get; set; } = "#2A2A2E";
    public string PaperLight { get; set; } = "#F4F1EA";
    public string InkDark { get; set; } = "#E8E6DF";
    public string PaperDark { get; set; } = "#121214";

    public bool IsOn => Source != "none" && Source.Length > 0;

    /// The wall exactly as settings files held it before there was one by default:
    /// off, with nothing about it ever changed.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeverChosen => Source == "none" && Effect == Wall.Effect.None && Size == 4 && Contrast == 1
        && Colored && Ramp == "classic";

    /// The style to draw with, or the same with another effect (for the previews).
    /// Diffused and Atkinson are light dots on dark in either theme: the light
    /// theme's dark ink would turn the picture into its negative.
    public Wall.WallStyle StyleFor(bool dark, Wall.Effect? effect = null)
    {
        var drawn = effect ?? Effect;
        dark |= drawn is Wall.Effect.FloydSteinberg or Wall.Effect.Atkinson;
        return new(drawn, Size, Contrast, Colored, Ramp, dark ? InkDark : InkLight, dark ? PaperDark : PaperLight);
    }

    /// A key that changes whenever the picture would.
    public string CacheKey(bool dark) =>
        $"{Source}|{Effect}|{Size}|{Contrast:0.00}|{Colored}|{Ramp}|{(dark ? InkDark + PaperDark : InkLight + PaperLight)}"
        + (Kind == WallKind.Picture ? $"|{PictureX:0.0000},{PictureY:0.0000},{PictureZoom:0.000}" : "");
}

public sealed class ReaderPrefs
{
    public string Font { get; set; } = "serif";
    public int Size { get; set; } = 19;
    public string Width { get; set; } = "medium";
}

/// Settings › Downloads: which downloads Dungaw fetches itself, over several
/// connections, instead of leaving them to the page engine.
public sealed class DownloadPrefs
{
    public const int FewestConnections = 1, MostConnections = 32;

    /// Dungaw takes over downloads it can fetch faster.
    public bool Faster { get; set; } = true;
    /// Only files over OverMegabytes; off, all files.
    public bool OnlyOver { get; set; }
    public int OverMegabytes { get; set; } = 20;
    public int Connections { get; set; } = 8;
    public bool LimitSpeed { get; set; }
    public double LimitMegabytesPerSecond { get; set; } = 5;
    /// Every download asks where to save it first (the panel "Download using Dungaw" opens).
    /// Off, downloads go straight to Downloads (or the folder chosen for their kind).
    public bool AskWhere { get; set; }
    /// Where each kind of file is saved (Transfers.FileKind's name → folder), as
    /// "Always save … here" chose; a kind not in it goes to Downloads.
    public Dictionary<string, string> Folders { get; set; } = [];
    /// The last few folders saved to, newest first.
    public List<string> RecentFolders { get; set; } = [];
    public const int RecentKept = 5;

    /// A folder was saved to: it comes first in the list.
    public void Used(string folder)
    {
        RecentFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        RecentFolders.Insert(0, folder);
        if (RecentFolders.Count > RecentKept) RecentFolders.RemoveRange(RecentKept, RecentFolders.Count - RecentKept);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public int ConnectionsNow => Math.Clamp(Connections, FewestConnections, MostConnections);
    [System.Text.Json.Serialization.JsonIgnore]
    public long OverBytes => Math.Max(0, OverMegabytes) * 1024L * 1024;
    /// Bytes a second, or null for no limit.
    [System.Text.Json.Serialization.JsonIgnore]
    public double? LimitBytesPerSecond => LimitSpeed && LimitMegabytesPerSecond > 0 ? LimitMegabytesPerSecond * 1024 * 1024 : null;
}

/// Settings › Connection: how Dungaw (and only Dungaw) reaches the web. The page
/// engine reads these as it starts, so a change takes effect at the next start.
public sealed class ConnectionPrefs
{
    /// One of Network.SecureDns.All's ids: "off", "cloudflare", "malware" or "family".
    public string SecureDns { get; set; } = "off";
    /// One of Network.Routes: "direct", "warp" or "proxy".
    public string Route { get; set; } = "direct";
    /// For the "proxy" route: as typed ("socks5://host:1080", "host:8080").
    public string ProxyAddress { get; set; } = "";
    /// Where Cloudflare WARP listens in its proxy mode (127.0.0.1:port).
    public int WarpPort { get; set; } = Network.Warp.DefaultPort;

    public ConnectionPrefs Copy() => (ConnectionPrefs)MemberwiseClone();

    /// Whether the engine would start differently with these than with other.
    public bool SameAs(ConnectionPrefs other) =>
        Network.SecureDns.For(SecureDns).Id == Network.SecureDns.For(other.SecureDns).Id
        && Network.Routes.Of(Route) == Network.Routes.Of(other.Route)
        && (Network.Routes.Of(Route) != Network.Routes.Proxy || ProxyAddress.Trim() == other.ProxyAddress.Trim())
        && (Network.Routes.Of(Route) != Network.Routes.Warp || WarpPort == other.WarpPort);
}

public sealed class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
}

public sealed class Settings
{
    public string SearchEngine { get; set; } = "duckduckgo";
    /// The search engine suggests searches as you type (what you type is sent to it).
    public bool SearchSuggestions { get; set; } = true;
    public Theme Theme { get; set; } = Theme.System;
    public bool TabsOnTop { get; set; }
    public bool SidebarFolded { get; set; }
    public double SidebarWidth { get; set; } = 240;
    public WindowPlacement? Window { get; set; }
    /// When the updater last asked for a newer version (it asks once a day).
    public DateTime? LastUpdateCheck { get; set; }
    /// A welcome was seen through (or skipped), whichever it was.
    public bool Welcomed { get; set; }
    /// The welcome there is now. Raise it when the welcome has something new that
    /// everyone should see: it then shows once more, to everyone.
    /// 1: the first. 2: bookmarks from other browsers (1.1.25).
    public const int WelcomeNow = 2;
    /// The welcome last seen through (or skipped); 0 for none, or one from before they were counted.
    public int WelcomeSeen { get; set; }
    /// It shows at launch: until it's seen through or skipped, so closing Dungaw halfway
    /// brings it back next time.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool WelcomeDue => WelcomeSeen < WelcomeNow;
    /// Someone who has used Dungaw before, not new to it.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool UsedBefore => Welcomed || SeenVersion is not null;

    public void SeeWelcome()
    {
        Welcomed = true;
        WelcomeSeen = WelcomeNow;
    }
    /// The version whose "What's new" was last seen; a newer one shows it again.
    public string? SeenVersion { get; set; }
    /// The one-time hint on how to work a split view was shown.
    public bool SplitHintShown { get; set; }

    /// Reading mode: "serif" or "sans", text size in pixels, "narrow" | "medium" | "wide".
    public ReaderPrefs Reader { get; set; } = new();

    /// Settings › Downloads.
    public DownloadPrefs Downloads { get; set; } = new();

    /// Settings › Connection.
    public ConnectionPrefs Connection { get; set; } = new();

    /// Extensions with their own button at the foot of the sidebar (by id), in order.
    public List<string> PinnedExtensions { get; set; } = [];
    /// Extensions loaded from a folder you're working on (id to folder), for Reload.
    public Dictionary<string, string> UnpackedExtensions { get; set; } = [];

    /// The wall behind a blank tab.
    public WallPrefs Wall { get; set; } = new();

    /// How the window looks (Settings › Appearance and the sections after it).
    public LookPrefs Look { get; set; } = new();

    /// A tab not looked at for this many minutes sleeps: its page is let go, and
    /// reloads when chosen. 0 = never.
    public int SleepAfterMinutes { get; set; } = 30;

    /// A tab out of sight for a minute is frozen: its page stays as it was, but its
    /// scripts stop and its memory is let go, until it's shown again.
    public bool FreezeTabs { get; set; } = true;

    /// Held while clicking a link to peek at it: "Shift", "Ctrl+Shift" or "Off" (Settings ›
    /// Shortcuts › Peek at a link). (Not Alt: in
    /// WinUI's WebView2 a click reaches the page without the Alt key.)
    public string PeekModifier { get; set; } = "Shift";

    /// Shortcuts changed in Settings › Shortcuts: command id to its keys. Absent = defaults.
    public Dictionary<string, List<string>> Shortcuts { get; set; } = [];

    public bool BlockerOn { get; set; } = true;
    /// Ids from FilterLists.Known that are on; null means each list's default.
    public List<string>? EnabledLists { get; set; }
    public List<string> CustomListUrls { get; set; } = [];
    /// Sites (as Domains.Site gives them) where you turned the blocker off.
    public HashSet<string> BlockerOffSites { get; set; } = new(StringComparer.Ordinal);

    /// Which of the one-time changes below this file has had.
    public int Revision { get; set; }
    public const int CurrentRevision = 3;

    /// Lists added to the defaults in revision 2, which choices saved before then
    /// couldn't have turned off.
    public static readonly IReadOnlyList<string> ListsAddedIn2 = ["ublock-badware", "ublock-unbreak", "urlhaus"];

    /// Settings saved by an older version, brought up to date once: a changed
    /// default only reaches people who never chose otherwise if it's applied to
    /// the copy every settings file already holds. True if anything changed.
    public bool Upgrade()
    {
        if (Revision >= CurrentRevision) return false;
        // 1: downloads go straight to the Downloads folder instead of asking each time.
        if (Revision < 1) Downloads.AskWhere = false;
        // 2: the lists uBlock has on by default that Dungaw lacked, on for those
        // who chose their lists (Strict, or by hand) too.
        if (Revision < 2 && EnabledLists is { } lists)
            foreach (var id in ListsAddedIn2)
                if (!lists.Contains(id)) lists.Add(id);
        // 3: the wall behind a blank tab is on by default, for those who never touched it.
        if (Revision < 3 && Wall.NeverChosen) Wall = new WallPrefs();
        Revision = CurrentRevision;
        return true;
    }
}
