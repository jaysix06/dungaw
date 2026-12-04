using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Dungaw.Store;
using Dungaw.Tabs;
using Dungaw.Wall;
using Microsoft.Windows.Storage.Pickers;

namespace Dungaw;

/// One style in Settings › Blank tab, with its live preview.
public sealed partial class WallChoice : Observable
{
    public Effect Effect { get; init; }
    public string Name { get; init; } = "";
    WriteableBitmap? _preview;
    public WriteableBitmap? Preview { get => _preview; set => Set(ref _preview, value); }
}

public sealed record SourceChoice(string Id, string Name);

// Settings › Blank tab.
public sealed partial class SettingsPanel
{
    public event Action? WallChanged;
    public Func<nint>? WindowHandle { get; set; }

    static readonly SourceChoice[] SourceChoices =
    [
        new("none", "None"),
        .. Sources.Photos.Select(b => new SourceChoice(WallPrefs.PhotoSource(b.Id), b.Name)),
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

    SourceChoice? Chosen => WallSourceBox.SelectedIndex is >= 0 and var i ? SourceChoices[i] : null;

    readonly List<WallChoice> _wallChoices = Effects.All.Select(e => new WallChoice { Effect = e.Effect, Name = e.Name }).ToList();
    bool _wallLoading;

    WallPrefs Wall => _state.Settings.Wall;

    void OpenWall()
    {
        _wallLoading = true;
        WallSourceBox.ItemsSource = SourceChoices.Select(c => c.Name).ToList();
        WallEffects.ItemsSource = _wallChoices;
        var kind = Wall.Photo is { } photo ? WallPrefs.PhotoSource(photo.Id) : Wall.Source.Split(':')[0];
        WallSourceBox.SelectedIndex = Math.Max(0, Array.FindIndex(SourceChoices, c => c.Id == kind));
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
        var kind = Chosen?.Id ?? "none";
        WallStylePanel.Visibility = Wall.IsOn ? Visibility.Visible : Visibility.Collapsed;
        WallPictureRow.Visibility = kind == "picture" ? Visibility.Visible : Visibility.Collapsed;
        // The photographer, as each photo's licence asks.
        bool photo = WallPrefs.KindOf(kind) == WallKind.Photo;
        WallCreditText.Visibility = photo ? Visibility.Visible : Visibility.Collapsed;
        if (photo) WallCreditText.Text = Sources.PhotoFor(WallPrefs.ArgumentOf(kind)).CreditLine;
        WallPictureText.Text = Wall.Kind == WallKind.Picture ? Path.GetFileName(WallPrefs.ArgumentOf(Wall.Source)) : "None chosen yet";
        WallFrameButton.Visibility = Wall.Kind == WallKind.Picture ? Visibility.Visible : Visibility.Collapsed;
        if (kind != "picture" || Wall.Kind != WallKind.Picture) ShowFramer(false);
        WallSwatches.Children.Clear();
        WallSwatches.Visibility = kind is "color" or "gradient" ? Visibility.Visible : Visibility.Collapsed;
        if (kind == "color")
            foreach (var hex in Colours)
                WallSwatches.Children.Add(Swatch(new SolidColorBrush(Look.Palette.Parse(hex)), "color:" + hex));
        else if (kind == "gradient")
            foreach (var (top, bottom) in Gradients)
            {
                var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
                brush.GradientStops.Add(new GradientStop { Color = Look.Palette.Parse(top), Offset = 0 });
                brush.GradientStops.Add(new GradientStop { Color = Look.Palette.Parse(bottom), Offset = 1 });
                WallSwatches.Children.Add(Swatch(brush, $"gradient:{top},{bottom}"));
            }
        bool usesColour = Wall.Effect is Effect.Characters or Effect.Halftone;
        WallColoredCard.Visibility = usesColour ? Visibility.Visible : Visibility.Collapsed;
        WallRampCard.Visibility = Wall.Effect == Effect.Characters ? Visibility.Visible : Visibility.Collapsed;
        WallSizeCard.Header = Wall.Effect == Effect.Characters ? "Character size"
            : Wall.Effect == Effect.Scanlines ? "Line spacing" : "Dot size";
        WallSourceExtras.Visibility = WallCreditText.Visibility == Visibility.Visible
            || WallSwatches.Visibility == Visibility.Visible || WallPictureRow.Visibility == Visibility.Visible
            || Look.Motion.IsShown(WallFramer)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    Button Swatch(Brush fill, string source)
    {
        var b = new Button
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Padding = new Thickness(0), Background = fill,
            BorderThickness = new Thickness(Wall.Source == source ? 3 : 0),
            BorderBrush = Look.Palette.Brush("SelectedRingBrush"),
        };
        b.Click += (_, _) => SetWallSource(source);
        Look.Motion.Hover(b, 1.1f, 0.9f);
        return b;
    }

    void SetWallSource(string source)
    {
        if (source != Wall.Source && WallPrefs.KindOf(source) == WallKind.Picture) Wall.ResetFraming();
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
        if (_state is null || _wallLoading || Chosen is not { } choice) return;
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
        // Framed straight away, while you're looking at it.
        ShowFramer(true);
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
}
