namespace Dungaw.Store;

public sealed class SavedTab
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public bool Pinned { get; set; }
}

/// The open tabs, so they come back at launch. Private tabs are never saved.
public sealed class SessionState
{
    public List<SavedTab> Tabs { get; set; } = [];
    public int SelectedIndex { get; set; }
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

    /// Shortcuts changed in Settings › Shortcuts: command id to its keys. Absent = defaults.
    public Dictionary<string, List<string>> Shortcuts { get; set; } = [];

    public bool BlockerOn { get; set; } = true;
    /// Ids from FilterLists.Known that are on; null means each list's default.
    public List<string>? EnabledLists { get; set; }
    public List<string> CustomListUrls { get; set; } = [];
    /// Sites (as Domains.Site gives them) where you turned the blocker off.
    public HashSet<string> BlockerOffSites { get; set; } = new(StringComparer.Ordinal);
}
