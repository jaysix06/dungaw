using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Commands;

namespace Dungaw;

// Settings › Shortcuts: every command as a card, its keys as keycaps, grouped.
public sealed partial class SettingsPanel
{
    public event Action? ShortcutsChanged;

    sealed record ShortcutRow(CommandInfo Command, SettingCard Card, KeyCapture Keys);
    readonly List<ShortcutRow> _shortcutRows = [];
    readonly List<(TextBlock Header, List<ShortcutRow> Rows)> _shortcutGroups = [];

    void OpenShortcuts()
    {
        ShortcutFilter.Text = "";
        // Made once: keys are only changed here, so the cards are always up to date.
        if (_shortcutRows.Count == 0) MakeShortcutRows();
        ShowShortcutKeywords();
        ShowConflicts();
        PeekBox.SelectedIndex = Math.Max(0, Array.IndexOf(PeekChoices, _state.Settings.PeekModifier));
        PeekGroup.Visibility = Visibility.Visible;
    }

    void MakeShortcutRows()
    {
        foreach (var group in CommandTable.Groups)
        {
            var header = new TextBlock { Text = group, Style = (Style)Application.Current.Resources["SettingGroupHeader"] };
            if (_shortcutGroups.Count == 0) header.Margin = new Thickness(2, 8, 0, 8);
            ShortcutRows.Children.Add(header);
            var rows = new List<ShortcutRow>();
            foreach (var command in CommandTable.All.Where(c => CommandTable.GroupOf(c) == group))
            {
                bool custom = _state.Settings.Shortcuts.TryGetValue(command.Id, out var keys);
                var capture = new KeyCapture(command.Title, custom ? keys! : command.DefaultKeys, custom);
                var card = new SettingCard
                {
                    Header = command.Title,
                    Content = capture,
                    MinHeight = 52,
                    Padding = new Thickness(16, 8, 12, 8),
                };
                var row = new ShortcutRow(command, card, capture);
                capture.KeysChanged += k => SaveShortcut(row, k);
                capture.ResetRequested += () => SaveShortcut(row, command.DefaultKeys.ToList());
                rows.Add(row);
                _shortcutRows.Add(row);
                ShortcutRows.Children.Add(card);
            }
            _shortcutGroups.Add((header, rows));
        }
    }

    /// The values saved for PeekBox's items, in order.
    static readonly string[] PeekChoices = ["Shift", "Ctrl+Shift", "Off"];

    void OnPeekChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PeekBox.SelectedIndex < 0) return;
        _state.Settings.PeekModifier = PeekChoices[PeekBox.SelectedIndex];
        Changed();
        ShortcutsChanged?.Invoke();
    }

    void SaveShortcut(ShortcutRow row, List<string> keys)
    {
        var command = row.Command;
        var normal = keys.Select(k => Shortcut.Parse(k)?.ToString()).OfType<string>().Distinct().ToList();
        var defaults = command.DefaultKeys.Select(k => Shortcut.Parse(k)!.ToString()).ToList();
        if (normal.SequenceEqual(defaults)) _state.Settings.Shortcuts.Remove(command.Id);
        else _state.Settings.Shortcuts[command.Id] = normal;
        row.Keys.Set(normal, _state.Settings.Shortcuts.ContainsKey(command.Id));
        Changed();
        ShowShortcutKeywords();
        ShowConflicts();
        ShortcutsChanged?.Invoke();
    }

    /// Search finds a command by its keys too.
    void ShowShortcutKeywords()
    {
        foreach (var row in _shortcutRows)
        {
            var keys = _state.Settings.Shortcuts.TryGetValue(row.Command.Id, out var custom) ? custom : row.Command.DefaultKeys.ToList();
            row.Card.Keywords = "shortcut keys " + string.Join(" ", keys);
        }
    }

    void ShowConflicts()
    {
        var clashes = CommandTable.Conflicts(_state.Settings.Shortcuts).ToList();
        ShortcutConflicts.Text = clashes.Count switch
        {
            0 => "",
            1 => $"{clashes[0].Key} does two things. The clash is marked below.",
            _ => $"{clashes.Count} key combinations do two things. The clashes are marked below.",
        };
        ShortcutConflicts.Visibility = clashes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var row in _shortcutRows)
        {
            var mine = clashes
                .Where(g => g.Any(b => b.Command.Id == row.Command.Id))
                .Select(g => $"{g.Key} also: {string.Join(", ", g.Where(b => b.Command.Id != row.Command.Id).Select(b => b.Command.Title).Distinct())}")
                .ToList();
            bool keyless = _state.Settings.Shortcuts.TryGetValue(row.Command.Id, out var custom) && custom.Count == 0;
            row.Card.Description = mine.Count > 0 ? string.Join(". ", mine) : keyless ? "No keys" : "";
            row.Card.SetWarning(mine.Count > 0);
        }
    }

    void OnShortcutFilterChanged(object sender, TextChangedEventArgs e)
    {
        var words = ShortcutFilter.Text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool any = false;
        foreach (var (header, rows) in _shortcutGroups)
        {
            bool groupShown = false;
            foreach (var row in rows)
            {
                var text = $"{row.Command.Title} {row.Card.Keywords}".ToLowerInvariant();
                bool shown = words.All(w => text.Contains(w, StringComparison.Ordinal));
                row.Card.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
                groupShown |= shown;
            }
            header.Visibility = groupShown ? Visibility.Visible : Visibility.Collapsed;
            any |= groupShown;
        }
        var peekText = $"{PeekCard.Header} {PeekCard.Keywords}".ToLowerInvariant();
        bool peekShown = words.All(w => peekText.Contains(w, StringComparison.Ordinal));
        PeekGroup.Visibility = peekShown ? Visibility.Visible : Visibility.Collapsed;
        any |= peekShown;
        ShortcutNone.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
    }
}
