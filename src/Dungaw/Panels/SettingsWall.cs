using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Dungaw.Commands;
using Dungaw.Store;
using Dungaw.Tabs;
using Dungaw.Wall;
using Microsoft.Windows.Storage.Pickers;

namespace Dungaw;

/// One style in Settings › Blank tab, with its live preview.
public sealed class WallChoice : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public Effect Effect { get; init; }
    public string Name { get; init; } = "";
    WriteableBitmap? _preview;
    public WriteableBitmap? Preview
    {
        get => _preview;
        set { _preview = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Preview))); }
    }
}

public sealed record SourceChoice(string Id, string Name);

// Settings › Blank tab and Settings › Shortcuts.
public sealed partial class SettingsPanel
{
    public event Action? WallChanged;
    public event Action? ShortcutsChanged;
    public Func<nint>? WindowHandle { get; set; }

    static readonly SourceChoice[] SourceChoices =
    [
        new("none", "Nothing (plain)"),
        .. Sources.Photos.Select(b => new SourceChoice("builtin:" + b.Id, b.Name)),
        new("color", "A colour"),
        new("gradient", "A gradient"),
        new("picture", "Your picture"),
    ];

    static readonly string[] Colours = ["#1F2A44", "#2F4F4F", "#5B3A6E", "#7A2E2E", "#C9A227", "#3D8BFD", "#2F9E6E", "#E8E2D4"];
    static readonly (string Top, string Bottom)[] Gradients =
    [
        ("#1B1F4B", "#F0915A"), ("#0F2027", "#2C5364"), ("#D7F5E8", "#3BA37E"),
        ("#FFD3A5", "#FD6585"), ("#232526", "#414345"), ("#4568DC", "#B06AB3"),
    ];

    readonly List<WallChoice> _wallChoices = Effects.All.Select(e => new WallChoice { Effect = e.Effect, Name = e.Name }).ToList();
    bool _wallLoading;

    WallPrefs Wall => _state.Settings.Wall;

    void OpenWall()
    {
        _wallLoading = true;
        WallSourceBox.ItemsSource = SourceChoices;
        WallEffects.ItemsSource = _wallChoices;
        var kind = Wall.Source.StartsWith("builtin:", StringComparison.Ordinal)
            ? "builtin:" + Sources.PhotoFor(Wall.Source[8..]).Id
            : Wall.Source.Split(':')[0];
        WallSourceBox.SelectedItem = SourceChoices.FirstOrDefault(c => c.Id == kind) ?? SourceChoices[0];
        WallEffects.SelectedItem = _wallChoices.FirstOrDefault(c => c.Effect == Wall.Effect);
        WallSizeSlider.Value = Wall.Size;
        WallContrastSlider.Value = Wall.Contrast;
        WallColoredToggle.IsOn = Wall.Colored;
        WallRampBox.SelectedIndex = Wall.Ramp switch { "dots" => 1, "blocks" => 2, _ => 0 };
        _wallLoading = false;
        ShowWallParts();
        _ = RefreshPreviewsAsync();
    }

    void ShowWallParts()
    {
        var kind = (WallSourceBox.SelectedItem as SourceChoice)?.Id ?? "none";
        WallStylePanel.Visibility = Wall.IsOn ? Visibility.Visible : Visibility.Collapsed;
        WallPictureRow.Visibility = kind == "picture" ? Visibility.Visible : Visibility.Collapsed;
        // The photographer, as each photo's licence asks.
        WallCreditText.Visibility = kind.StartsWith("builtin:", StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;
        if (kind.StartsWith("builtin:", StringComparison.Ordinal))
            WallCreditText.Text = "Photo: " + Sources.PhotoFor(kind[8..]).Credit + ", from Wikimedia Commons";
        WallPictureText.Text = Wall.Source.StartsWith("picture:", StringComparison.Ordinal)
            ? Path.GetFileName(Wall.Source[8..]) : "None chosen yet";
        WallSwatches.Children.Clear();
        WallSwatches.Visibility = kind is "color" or "gradient" ? Visibility.Visible : Visibility.Collapsed;
        if (kind == "color")
            foreach (var hex in Colours)
                WallSwatches.Children.Add(Swatch(new SolidColorBrush(Space.ColorOf(hex)), "color:" + hex));
        else if (kind == "gradient")
            foreach (var (top, bottom) in Gradients)
            {
                var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
                brush.GradientStops.Add(new GradientStop { Color = Space.ColorOf(top), Offset = 0 });
                brush.GradientStops.Add(new GradientStop { Color = Space.ColorOf(bottom), Offset = 1 });
                WallSwatches.Children.Add(Swatch(brush, $"gradient:{top},{bottom}"));
            }
        bool usesColour = Wall.Effect is Effect.Characters or Effect.Halftone;
        WallColoredToggle.Visibility = usesColour ? Visibility.Visible : Visibility.Collapsed;
        WallRampBox.Visibility = Wall.Effect == Effect.Characters ? Visibility.Visible : Visibility.Collapsed;
        WallSizeSlider.Header = Wall.Effect == Effect.Characters ? "Character size"
            : Wall.Effect == Effect.Scanlines ? "Line spacing" : "Dot size";
    }

    Button Swatch(Brush fill, string source)
    {
        var b = new Button
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(6), Padding = new Thickness(0), Background = fill,
            BorderThickness = new Thickness(Wall.Source == source ? 2 : 0),
            BorderBrush = (Brush)Application.Current.Resources["ShieldBrush"],
        };
        b.Click += (_, _) => SetWallSource(source);
        return b;
    }

    void SetWallSource(string source)
    {
        Wall.Source = source;
        WallSaved();
        ShowWallParts();
        _ = RefreshPreviewsAsync();
    }

    void WallSaved()
    {
        Changed();
        WallChanged?.Invoke();
    }

    async Task RefreshPreviewsAsync()
    {
        if (!Wall.IsOn) return;
        bool dark = ActualTheme == ElementTheme.Dark;
        foreach (var choice in _wallChoices)
            choice.Preview = await WallRenderer.ThumbnailAsync(Wall, choice.Effect, dark);
    }

    void OnWallSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_state is null || _wallLoading || WallSourceBox.SelectedItem is not SourceChoice choice) return;
        switch (choice.Id)
        {
            case "none": SetWallSource("none"); break;
            case "color": SetWallSource("color:" + Colours[0]); break;
            case "gradient": SetWallSource($"gradient:{Gradients[0].Top},{Gradients[0].Bottom}"); break;
            case "picture":
                if (Wall.Source.StartsWith("picture:", StringComparison.Ordinal)) ShowWallParts();
                else { ShowWallParts(); OnWallPictureClick(this, new RoutedEventArgs()); }
                break;
            default: SetWallSource(choice.Id); break;
        }
    }

    async void OnWallPictureClick(object sender, RoutedEventArgs e)
    {
        // Windows App SDK's picker: the older WinRT one doesn't open in an elevated app.
        if (WindowHandle?.Invoke() is not { } hwnd || hwnd == 0) return;
        var picker = new FileOpenPicker(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd))
        {
            ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.PicturesLibrary,
        };
        foreach (var ext in new[] { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif" }) picker.FileTypeFilter.Add(ext);
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        SetWallSource("picture:" + file.Path);
    }

    void OnWallEffectChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_state is null || _wallLoading || WallEffects.SelectedItem is not WallChoice choice) return;
        Wall.Effect = choice.Effect;
        // Characters need bigger cells than dots to read.
        if (choice.Effect == Effect.Characters && Wall.Size < 6) { Wall.Size = 8; _wallLoading = true; WallSizeSlider.Value = 8; _wallLoading = false; }
        WallSaved();
        ShowWallParts();
    }

    void OnWallSizeChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_state is null || _wallLoading) return;
        Wall.Size = (int)e.NewValue;
        WallSaved();
        _ = RefreshPreviewsAsync();
    }

    void OnWallContrastChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_state is null || _wallLoading) return;
        Wall.Contrast = Math.Round(e.NewValue, 2);
        WallSaved();
        _ = RefreshPreviewsAsync();
    }

    void OnWallColoredToggled(object sender, RoutedEventArgs e)
    {
        if (_state is null || _wallLoading) return;
        Wall.Colored = WallColoredToggle.IsOn;
        WallSaved();
        _ = RefreshPreviewsAsync();
    }

    void OnWallRampChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_state is null || _wallLoading || WallRampBox.SelectedIndex < 0) return;
        Wall.Ramp = WallRampBox.SelectedIndex switch { 1 => "dots", 2 => "blocks", _ => "classic" };
        WallSaved();
        _ = RefreshPreviewsAsync();
    }

    // ------------------------------------------------------------ shortcuts

    void OpenShortcuts()
    {
        ShortcutRows.Children.Clear();
        foreach (var command in CommandTable.All)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = command.Title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var keys = _state.Settings.Shortcuts.TryGetValue(command.Id, out var custom) ? custom : command.DefaultKeys.ToList();
            var box = new TextBox { Text = string.Join(", ", keys), FontSize = 12 };
            Grid.SetColumn(box, 1);
            var reset = new Button { Content = "Reset", FontSize = 12, Visibility = custom is null ? Visibility.Collapsed : Visibility.Visible };
            Grid.SetColumn(reset, 2);
            void Commit()
            {
                var parts = box.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var parsed = parts.Select(Shortcut.Parse).ToList();
                if (parsed.Any(p => p is null))
                {
                    box.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.OrangeRed);
                    ToolTipService.SetToolTip(box, "Write keys like Ctrl+Shift+H, Alt+Left or F5.");
                    return;
                }
                box.ClearValue(Control.BorderBrushProperty);
                ToolTipService.SetToolTip(box, null);
                var normal = parsed.Select(p => p!.ToString()).ToList();
                if (normal.SequenceEqual(command.DefaultKeys.Select(k => Shortcut.Parse(k)!.ToString())))
                    _state.Settings.Shortcuts.Remove(command.Id);
                else _state.Settings.Shortcuts[command.Id] = normal;
                box.Text = string.Join(", ", normal);
                reset.Visibility = _state.Settings.Shortcuts.ContainsKey(command.Id) ? Visibility.Visible : Visibility.Collapsed;
                Changed();
                ShowConflicts();
                ShortcutsChanged?.Invoke();
            }
            box.LostFocus += (_, _) => Commit();
            box.KeyDown += (_, a) => { if (a.Key == Windows.System.VirtualKey.Enter) { Commit(); a.Handled = true; } };
            reset.Click += (_, _) => { box.Text = string.Join(", ", command.DefaultKeys); Commit(); };
            row.Children.Add(box);
            row.Children.Add(reset);
            ShortcutRows.Children.Add(row);
        }
        ShowConflicts();
    }

    void ShowConflicts()
    {
        var clashes = CommandTable.Conflicts(_state.Settings.Shortcuts)
            .Select(g => $"{g.Key} does two things: {string.Join(" and ", g.Select(b => b.Command.Title).Distinct())}.")
            .ToList();
        ShortcutConflicts.Text = string.Join("\n", clashes);
        ShortcutConflicts.Visibility = clashes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
