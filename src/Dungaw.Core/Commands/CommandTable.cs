namespace Dungaw.Commands;

/// One thing a shortcut can do.
/// TypingKeys: the keys also mean something while typing in a text field (Ctrl+Shift+V
/// pastes plain text there), so the command waits until focus isn't in one.
public sealed record CommandInfo(string Id, string Title, string[] DefaultKeys, bool TypingKeys = false);

/// Every command and its keys, in one table: the window's shortcuts and the
/// script that passes them on from inside pages are both built from it, and
/// Settings › Shortcuts lets each be changed.
/// Keys follow Search's, with Ctrl for Cmd; where Windows or Chromium already
/// owns a key, the Windows habit is the first key and Search's the second.
public static class CommandTable
{
    public static readonly IReadOnlyList<CommandInfo> All =
    [
        new("address", "Go to the address bar", ["Ctrl+L"]),
        new("switcher", "Switch to a tab", ["Ctrl+K"]),
        new("newtab", "New tab", ["Ctrl+T"]),
        new("private", "New private tab", ["Ctrl+Shift+N"]),
        new("close", "Close tab", ["Ctrl+W"]),
        new("reopen", "Reopen closed tab", ["Ctrl+Shift+T"]),
        new("next", "Next tab", ["Ctrl+Tab"]),
        new("previous", "Previous tab", ["Ctrl+Shift+Tab"]),
        new("duplicate", "Duplicate tab", ["Ctrl+Shift+D"]),
        new("mutetab", "Mute or unmute tab", ["Ctrl+M"]),
        new("bookmark", "Bookmark this page (or remove the bookmark)", ["Ctrl+D", "Ctrl+Shift+B"]),
        new("bookmarks", "Bookmarks", ["Ctrl+Shift+O"]),
        new("downloads", "Downloads", ["Ctrl+J", "Ctrl+Shift+J"]),
        new("copyurl", "Copy address", ["Ctrl+Alt+C"]),
        new("pasteandgo", "Paste and go", ["Ctrl+Shift+V"], TypingKeys: true),
        new("back", "Back", ["Alt+Left", "Ctrl+["]),
        new("forward", "Forward", ["Alt+Right", "Ctrl+]"]),
        new("reload", "Reload", ["Ctrl+R", "F5"]),
        new("reloadorigin", "Reload without the cache", ["Ctrl+Shift+R", "Ctrl+F5", "Shift+F5"]),
        new("history", "History", ["Ctrl+Y", "Ctrl+H"]),
        new("settings", "Settings", ["Ctrl+,"]),
        new("layout", "Tabs in the sidebar or across the top", ["Ctrl+Shift+S"]),
        new("fold", "Fold the sidebar away", ["Ctrl+Q"]),
        new("save", "Save page", ["Ctrl+S"]),
        new("inspect", "Inspect (developer tools)", ["Ctrl+Shift+C", "F12"]),
        new("reader", "Reading mode", ["Ctrl+Alt+R"]),
        new("pip", "Float the video", ["Ctrl+Shift+P"]),
        new("hide", "Hide something on this site", ["Ctrl+Shift+H"]),
        new("hidden", "What's hidden here", ["Ctrl+Shift+U"]),
        new("nextspace", "Next space", ["Ctrl+Alt+PageDown"]),
        new("previousspace", "Previous space", ["Ctrl+Alt+PageUp"]),
        new("newspace", "New space", ["Ctrl+Alt+Shift+N"]),
        new("split", "Split view with a new tab", ["Ctrl+Alt+\\"]),
        new("unsplit", "Close split view", ["Ctrl+Alt+Shift+U"]),
        new("swapsplit", "Swap the sides of a split view", ["Ctrl+Alt+Shift+S"]),
        new("leftpane", "Go to the left side of a split view", ["Ctrl+Alt+Left"]),
        new("rightpane", "Go to the right side of a split view", ["Ctrl+Alt+Right"]),
        new("space1", "Go to space 1", ["Alt+1"]),
        new("space2", "Go to space 2", ["Alt+2"]),
        new("space3", "Go to space 3", ["Alt+3"]),
        new("space4", "Go to space 4", ["Alt+4"]),
        new("space5", "Go to space 5", ["Alt+5"]),
        new("space6", "Go to space 6", ["Alt+6"]),
        new("space7", "Go to space 7", ["Alt+7"]),
        new("space8", "Go to space 8", ["Alt+8"]),
        new("space9", "Go to space 9", ["Alt+9"]),
        new("tab1", "Go to tab 1", ["Ctrl+1"]),
        new("tab2", "Go to tab 2", ["Ctrl+2"]),
        new("tab3", "Go to tab 3", ["Ctrl+3"]),
        new("tab4", "Go to tab 4", ["Ctrl+4"]),
        new("tab5", "Go to tab 5", ["Ctrl+5"]),
        new("tab6", "Go to tab 6", ["Ctrl+6"]),
        new("tab7", "Go to tab 7", ["Ctrl+7"]),
        new("tab8", "Go to tab 8", ["Ctrl+8"]),
        new("tab9", "Go to the last tab", ["Ctrl+9"]),
    ];

    public static CommandInfo? Find(string id) => All.FirstOrDefault(c => c.Id == id);

    /// The heading a command sits under in Settings › Shortcuts, in the order shown.
    public static readonly IReadOnlyList<string> Groups = ["Tabs", "Navigation", "Page", "Panels and window", "Spaces and split", "Jump to"];

    public static string GroupOf(CommandInfo command) => command.Id switch
    {
        "newtab" or "private" or "close" or "reopen" or "next" or "previous" or "duplicate" or "mutetab" or "switcher" => "Tabs",
        "address" or "back" or "forward" or "reload" or "reloadorigin" or "copyurl" or "pasteandgo" => "Navigation",
        "bookmark" or "save" or "inspect" or "reader" or "pip" or "hide" or "hidden" => "Page",
        "bookmarks" or "downloads" or "history" or "settings" or "layout" or "fold" => "Panels and window",
        "nextspace" or "previousspace" or "newspace" or "split" or "unsplit" or "swapsplit" or "leftpane" or "rightpane" => "Spaces and split",
        _ => "Jump to",
    };

    /// The keys in effect: overrides (from Settings) where present, else defaults.
    /// Keys that don't parse are skipped.
    public static IEnumerable<(CommandInfo Command, Shortcut Keys)> Bindings(
        IReadOnlyDictionary<string, List<string>>? overrides = null)
    {
        foreach (var command in All)
        {
            IEnumerable<string> keys = overrides is not null && overrides.TryGetValue(command.Id, out var custom)
                ? custom
                : command.DefaultKeys;
            foreach (var text in keys)
                if (Shortcut.Parse(text) is { } shortcut)
                    yield return (command, shortcut);
        }
    }

    /// The first key a command has now, as written ("Ctrl+D"); "" when it has none.
    public static string KeyFor(string id, IReadOnlyDictionary<string, List<string>>? overrides = null) =>
        Bindings(overrides).Where(b => b.Command.Id == id).Select(b => b.Keys.ToString()).FirstOrDefault() ?? "";

    /// Shortcuts bound to more than one command, for Settings to flag.
    public static IEnumerable<IGrouping<string, (CommandInfo Command, Shortcut Keys)>> Conflicts(
        IReadOnlyDictionary<string, List<string>>? overrides = null) =>
        Bindings(overrides).GroupBy(b => b.Keys.ToString()).Where(g => g.Select(b => b.Command.Id).Distinct().Count() > 1);
}
