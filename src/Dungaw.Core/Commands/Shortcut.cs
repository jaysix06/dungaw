namespace Dungaw.Commands;

/// A key combination written the way people read it: "Ctrl+Shift+H", "Alt+Left",
/// "Ctrl+,", "F5". Parsed once, then turned into what the window (a virtual key)
/// and pages (a KeyboardEvent.code) each understand.
public sealed record Shortcut(bool Ctrl, bool Shift, bool Alt, string Key)
{
    /// Key names as written in shortcuts, with the virtual-key code Windows sends
    /// and the KeyboardEvent.code a page sees. Letters, digits and F-keys are added below.
    static readonly Dictionary<string, (int VirtualKey, string Code)> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Tab"] = (0x09, "Tab"), ["Enter"] = (0x0D, "Enter"), ["Esc"] = (0x1B, "Escape"),
        ["Space"] = (0x20, "Space"), ["Left"] = (0x25, "ArrowLeft"), ["Up"] = (0x26, "ArrowUp"),
        ["Right"] = (0x27, "ArrowRight"), ["Down"] = (0x28, "ArrowDown"),
        ["Delete"] = (0x2E, "Delete"), ["Backspace"] = (0x08, "Backspace"),
        ["PageUp"] = (0x21, "PageUp"), ["PageDown"] = (0x22, "PageDown"),
        ["Home"] = (0x24, "Home"), ["End"] = (0x23, "End"),
        [","] = (0xBC, "Comma"), ["."] = (0xBE, "Period"), ["/"] = (0xBF, "Slash"),
        [";"] = (0xBA, "Semicolon"), ["["] = (0xDB, "BracketLeft"), ["]"] = (0xDD, "BracketRight"),
        ["-"] = (0xBD, "Minus"), ["="] = (0xBB, "Equal"), ["`"] = (0xC0, "Backquote"),
        ["'"] = (0xDE, "Quote"), ["\\"] = (0xDC, "Backslash"),
    };

    static Shortcut()
    {
        for (char c = 'A'; c <= 'Z'; c++) Named[c.ToString()] = (c, "Key" + c);
        for (char d = '0'; d <= '9'; d++) Named[d.ToString()] = (d, "Digit" + d);
        for (int f = 1; f <= 12; f++) Named["F" + f] = (0x70 + f - 1, "F" + f);
    }

    public static Shortcut? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        bool ctrl = false, shift = false, alt = false;
        var parts = text.Trim().Split('+');
        // "Ctrl++" would split into an empty last part; '+' isn't a supported key.
        var key = parts[^1].Trim();
        foreach (var raw in parts[..^1])
        {
            switch (raw.Trim().ToLowerInvariant())
            {
                case "ctrl" or "control": ctrl = true; break;
                case "shift": shift = true; break;
                case "alt": alt = true; break;
                default: return null;
            }
        }
        if (!Named.TryGetValue(key, out _)) return null;
        // Canonical spelling: "h" -> "H", "left" -> "Left".
        var canonical = Named.Keys.First(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        return new Shortcut(ctrl, shift, alt, canonical);
    }

    /// The shortcut for keys as pressed (Settings › Shortcuts records them), or null
    /// for a key shortcuts can't use.
    public static Shortcut? FromVirtualKey(int virtualKey, bool ctrl, bool shift, bool alt)
    {
        foreach (var (name, (vk, _)) in Named)
            if (vk == virtualKey) return new Shortcut(ctrl, shift, alt, name);
        return null;
    }

    public int VirtualKey => Named[Key].VirtualKey;
    public string Code => Named[Key].Code;

    /// Whether a page should be asked to pass it on. Plain keys and Shift+key are
    /// the page's own (typing); only Ctrl or Alt combinations are taken.
    public bool TakenFromPages => Ctrl || Alt;

    /// What the in-page script matches: "csa:KeyH" style, modifiers in a fixed order.
    public string PageId => (Ctrl ? "c" : "") + (Shift ? "s" : "") + (Alt ? "a" : "") + ":" + Code;

    public override string ToString() =>
        (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + Key;
}
