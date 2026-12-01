using Microsoft.UI.Xaml.Input;
using Dungaw.Commands;
using Windows.System;

namespace Dungaw;

/// The keys a command has now, for tooltips and hints. Keys changed in
/// Settings › Shortcuts show here too; nothing names a key by hand.
public static class KeyHints
{
    /// The keys changed in Settings; MainWindow keeps it current.
    public static IReadOnlyDictionary<string, List<string>>? Overrides { get; set; }

    /// "Ctrl+D"; "" when the command has no key.
    public static string Of(string commandId) => CommandTable.KeyFor(commandId, Overrides);

    /// "Close (Ctrl+W)", or just "Close" when the command has no key.
    public static string With(string text, string commandId) =>
        Of(commandId) is { Length: > 0 } key ? $"{text} ({key})" : text;

    /// The window's accelerator for a shortcut.
    public static KeyboardAccelerator Accelerator(this Shortcut keys)
    {
        var mods = VirtualKeyModifiers.None;
        if (keys.Ctrl) mods |= VirtualKeyModifiers.Control;
        if (keys.Shift) mods |= VirtualKeyModifiers.Shift;
        if (keys.Alt) mods |= VirtualKeyModifiers.Menu;
        return new KeyboardAccelerator { Key = (VirtualKey)keys.VirtualKey, Modifiers = mods };
    }
}
