using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Dungaw.Commands;
using Dungaw.Look;
using Windows.System;
using Windows.UI.Core;

namespace Dungaw;

/// A command's keys in Settings › Shortcuts, as keycaps. + records a new one
/// (press the keys), clicking one records over it, right-clicking one offers to remove it.
public sealed partial class KeyCapture : StackPanel
{
    /// Keys are being recorded somewhere: the window's shortcuts stand aside.
    public static bool Recording { get; private set; }

    /// The keys after a change, in the order shown.
    public event Action<List<string>>? KeysChanged;
    public event Action? ResetRequested;

    readonly string _name;
    List<string> _keys = [];
    bool _customized;
    /// The binding being recorded over; _keys.Count when adding one; -1 when not recording.
    int _editing = -1;
    TextBlock? _prompt;
    int _justAdded = -1;

    public KeyCapture(string commandName, IEnumerable<string> keys, bool customized)
    {
        _name = commandName;
        Orientation = Orientation.Horizontal;
        Spacing = 6;
        VerticalAlignment = VerticalAlignment.Center;
        Set(keys, customized);
    }

    public void Set(IEnumerable<string> keys, bool customized)
    {
        _keys = keys.ToList();
        _customized = customized;
        Render();
    }

    void Render()
    {
        Children.Clear();
        _prompt = null;
        for (int i = 0; i < _keys.Count; i++)
            Children.Add(i == _editing ? Recorder() : Chip(i));
        if (_editing == _keys.Count) Children.Add(Recorder());
        else Children.Add(AddButton());
        if (_customized && _editing < 0)
        {
            var reset = new HyperlinkButton { Content = "Reset", FontSize = 12, Padding = new Thickness(6, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center };
            ToolTipService.SetToolTip(reset, "Back to the original keys");
            reset.Click += (_, _) => ResetRequested?.Invoke();
            Children.Add(reset);
        }
        if (_justAdded >= 0 && _justAdded < _keys.Count && Children[_justAdded] is UIElement added)
            _ = Motion.Pop(added, 0, 0.7f);
        _justAdded = -1;
    }

    static Button Bare(object content, string automationName)
    {
        var b = new Button
        {
            Content = content,
            Style = (Style)Application.Current.Resources["QuietTextButton"],
            Height = double.NaN,
            Padding = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, automationName);
        return b;
    }

    Button Chip(int index)
    {
        var text = _keys[index];
        var b = Bare(Keycaps(text), $"{_name}: {text}");
        ToolTipService.SetToolTip(b, "Click to change · Right-click to remove");
        b.Click += (_, _) => StartRecording(index);
        // Right-click: change these keys, or remove them.
        b.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            var menu = GlassLook.Dress(new MenuFlyout());
            var change = new MenuFlyoutItem { Text = "Change keys", Icon = new FontIcon { Glyph = "" } };
            change.Click += (_, _) => StartRecording(index);
            var remove = new MenuFlyoutItem { Text = "Remove " + text, Icon = new FontIcon { Glyph = "" } };
            remove.Click += (_, _) => Remove(b, index);
            menu.Items.Add(change);
            menu.Items.Add(remove);
            if (e.TryGetPosition(b, out var at)) menu.ShowAt(b, at);
            else menu.ShowAt(b);
        };
        // From the keyboard, Delete still removes the focused one.
        b.KeyDown += (_, e) =>
        {
            if (e.Key is not (VirtualKey.Delete or VirtualKey.Back)) return;
            e.Handled = true;
            Remove(b, index);
        };
        return b;
    }

    /// One binding goes: its keycaps fade and shrink away, then the row closes up.
    async void Remove(UIElement chip, int index)
    {
        if (index >= _keys.Count) return;
        var keys = _keys.ToList();
        keys.RemoveAt(index);
        await Motion.FadeOut(chip, Motion.Exit);
        KeysChanged?.Invoke(keys);
        // Keep the keyboard nearby: the next chip, or +.
        FocusAfter(index);
    }

    Button AddButton()
    {
        var b = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 11 },
            Width = 30, Height = 28, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, $"Add keys for {_name}");
        ToolTipService.SetToolTip(b, "Add keys");
        b.Click += (_, _) => StartRecording(_keys.Count);
        return b;
    }

    /// One key combination as keycaps: Ctrl, Shift, K.
    public static UIElement Keycaps(string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        var parts = Shortcut.Parse(text) is { } s
            ? new[] { s.Ctrl ? "Ctrl" : null, s.Shift ? "Shift" : null, s.Alt ? "Alt" : null, s.Key }.OfType<string>()
            : [text];
        foreach (var part in parts) row.Children.Add(Keycap(part));
        return row;
    }

    static Border Keycap(string text) => new()
    {
        Style = (Style)Application.Current.Resources["Keycap"],
        Child = new TextBlock { Text = text, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center },
    };

    // ------------------------------------------------------------ recording

    Button Recorder()
    {
        _prompt = new TextBlock { Text = "Press keys…", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var caret = new Border { Width = 1.5, Height = 14, Background = Palette.Brush("TextBrush", ActualTheme), VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { _prompt, caret } };
        var b = new Button
        {
            Content = content,
            MinHeight = 28,
            Padding = new Thickness(10, 3, 10, 3),
            CornerRadius = (CornerRadius)Application.Current.Resources["ControlCorner"],
            BorderBrush = Palette.Brush("SelectedRingBrush", ActualTheme),
            BorderThickness = new Thickness(1.5),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, $"Recording keys for {_name}. Press the keys, or Esc to cancel.");
        b.PreviewKeyDown += OnRecorderKeyDown;
        b.LostFocus += (_, _) => { if (_editing >= 0) StopRecording(); };
        b.Loaded += (_, _) =>
        {
            b.Focus(FocusState.Programmatic);
            Motion.Blink(caret);
            _ = Motion.Pop(b, 0, 0.85f);
        };
        return b;
    }

    void StartRecording(int index)
    {
        _editing = index;
        Recording = true;
        Render();
    }

    void StopRecording()
    {
        _editing = -1;
        Recording = false;
        Render();
    }

    /// Whether a key (Ctrl, Shift, Alt…) is held down right now.
    public static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    static readonly VirtualKey[] Modifiers =
    [
        VirtualKey.Control, VirtualKey.LeftControl, VirtualKey.RightControl,
        VirtualKey.Shift, VirtualKey.LeftShift, VirtualKey.RightShift,
        VirtualKey.Menu, VirtualKey.LeftMenu, VirtualKey.RightMenu,
        VirtualKey.LeftWindows, VirtualKey.RightWindows,
    ];

    void OnRecorderKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Every key is the recording's: nothing moves focus, closes Settings or runs a command.
        e.Handled = true;
        if (Modifiers.Contains(e.Key)) return;
        if (e.Key == VirtualKey.Escape)
        {
            int was = _editing;
            StopRecording();
            FocusAfter(was);
            return;
        }
        bool ctrl = IsDown(VirtualKey.Control), shift = IsDown(VirtualKey.Shift), alt = IsDown(VirtualKey.Menu);
        var shortcut = Shortcut.FromVirtualKey((int)e.Key, ctrl, shift, alt);
        if (shortcut is null) { Refuse("That key can't be a shortcut"); return; }
        bool functionKey = shortcut.Key.Length > 1 && shortcut.Key[0] == 'F' && char.IsDigit(shortcut.Key[1]);
        if (!ctrl && !alt && !functionKey) { Refuse("Add Ctrl or Alt"); return; }

        var keys = _keys.ToList();
        var text = shortcut.ToString();
        int at = _editing;
        if (at < keys.Count) keys[at] = text;
        else if (!keys.Contains(text)) keys.Add(text);
        else at = keys.IndexOf(text);
        _editing = -1;
        Recording = false;
        _justAdded = at;
        KeysChanged?.Invoke(keys);
        FocusAfter(at);
    }

    void FocusAfter(int index) => DispatcherQueue.TryEnqueue(() =>
    {
        if (Children.Count > 0 && Children[Math.Clamp(index, 0, Children.Count - 1)] is Control c)
            c.Focus(FocusState.Keyboard);
    });

    async void Refuse(string why)
    {
        if (_prompt is not { } prompt) return;
        prompt.Text = why;
        if (prompt.Parent is UIElement content) Motion.Shake(content);
        await Task.Delay(1400);
        if (_prompt == prompt) prompt.Text = "Press keys…";
    }
}
