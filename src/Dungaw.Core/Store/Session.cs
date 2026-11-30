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
}

/// The icons and colours a space can have.
public static class SpaceLook
{
    /// Home, briefcase, globe, heart, book, game, music, shopping, code, star, leaf, camera.
    public static readonly string[] Icons =
        ["", "", "", "", "", "", "", "", "", "", "", ""];

    public static readonly string[] Accents =
        ["#3D8BFD", "#2F9E6E", "#E0812B", "#D9467A", "#8A5CF6", "#16A3B8", "#C9A227", "#6B7280"];
}

public enum Theme { System, Light, Dark }

public sealed class ReaderPrefs
{
    public string Font { get; set; } = "serif";
    public int Size { get; set; } = 19;
    public string Width { get; set; } = "medium";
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
    public Theme Theme { get; set; } = Theme.System;
    public bool TabsOnTop { get; set; }
    public bool SidebarFolded { get; set; }
    public double SidebarWidth { get; set; } = 240;
    public WindowPlacement? Window { get; set; }
    /// When the updater last asked for a newer version (it asks once a day).
    public DateTime? LastUpdateCheck { get; set; }

    /// Reading mode: "serif" or "sans", text size in pixels, "narrow" | "medium" | "wide".
    public ReaderPrefs Reader { get; set; } = new();

    /// A tab not looked at for this many minutes sleeps: its page is let go, and
    /// reloads when chosen. 0 = never.
    public int SleepAfterMinutes { get; set; } = 30;

    /// Held while clicking a link to peek at it: "Shift" or "Ctrl+Shift". (Not Alt: in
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
}
