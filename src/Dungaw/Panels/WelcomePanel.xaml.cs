using System.Numerics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Dungaw.Address;
using Dungaw.Look;
using Dungaw.Shield;
using Dungaw.Store;
using Dungaw.Tabs;
using Dungaw.Wall;
using Windows.System;
using Windows.UI.Core;

namespace Dungaw;

/// The welcome, on Dungaw's first launch (and from Settings › About): the look,
/// the blank tab, search, Bitwarden and the blocker, a screen each. Choices are
/// saved and applied as they're made; Skip keeps what's chosen so far.
public sealed partial class WelcomePanel : UserControl
{
    AppState _state = null!;
    ShieldService _shield = null!;

    public event Action? AppearanceChanged;
    /// The ground or glass moved: only the backdrop needs doing again.
    public event Action? GlassChanged;
    public event Action? WallChanged;
    /// Seen through or skipped; the panel has hidden itself.
    public event Action? Finished;
    /// Adds Bitwarden from the Chrome Web Store and pins it, giving its name.
    public Func<Task<string>>? AddBitwarden { get; set; }
    /// Whether Bitwarden is already there (the welcome seen again).
    public Func<Task<bool>>? HasBitwarden { get; set; }

    const int Welcome = 0, LookStep = 1, WallStep = 2, SearchStep = 3, PasswordStep = 4, BlockerStep = 5, Done = 6;

    FrameworkElement[] _screens = null!;
    int _screen;
    int _move;
    bool _loading;
    bool _finishing;

    readonly ChoiceGroup _themes = new(), _grounds = new(), _pictures = new(), _effects = new(), _engines = new(), _blockers = new();
    readonly Dictionary<Effect, Image> _effectThumbs = [];
    readonly Dictionary<BlockerLevel, FrameworkElement> _shields = [];

    LookPrefs LookNow => _state.Settings.Look;
    WallPrefs WallNow => _state.Settings.Wall;

    public WelcomePanel()
    {
        InitializeComponent();
    }

    public void Initialize(AppState state, ShieldService shield)
    {
        _state = state;
        _shield = shield;
        _screens = [WelcomeScreen, LookScreen, WallScreen, SearchScreen, PasswordScreen, BlockerScreen, DoneScreen];

        foreach (var ch in AppInfo.Name)
            TitleLetters.Children.Add(new TextBlock { Text = ch.ToString(), Style = S("TitleLetter") });
        BuildThemeCards();
        BuildGroundCards();
        BuildPictureTiles();
        BuildEffectChips();
        BuildEngineCards();
        BuildBlockerCards();
        for (int i = LookStep; i <= Done; i++) Dots.Children.Add(new Border { Style = S("Dot"), Width = 8 });

        Hoverable(BeginButton, lift: 1.08f);
        Hoverable(ContinueButton, lift: 1.03f);
        Hoverable(StartButton, lift: 1.04f);
        Hoverable(AddBitwardenButton, lift: 1.03f);
        Hoverable(BackButton, lift: 1.02f);
        Hoverable(NotNowButton, lift: 1.02f);
        Hoverable(SkipButton, lift: 1.04f);

        // The card stands off the window a little.
        var shadow = new ThemeShadow();
        shadow.Receivers.Add(ShadowCatcher);
        Card.Shadow = shadow;
        Card.Translation = new Vector3(0, 0, 48);
        Snapshot.Margin = new Thickness(-1);

        Motion.Hide(Shimmer);
        Motion.Hide(BitwardenRing);
        Motion.Hide(BitwardenCheck);

        _shield.Updated += () => { if (Visibility == Visibility.Visible && _screen == BlockerStep) ShowRules(); };
        ActualThemeChanged += (_, _) =>
        {
            _wallStale = true;
            if (Visibility == Visibility.Visible && _screen == WallStep) _ = RefreshWallAsync(chips: true);
        };
    }

    Style S(string key) => (Style)Resources[key];

    void Changed()
    {
        if (!_loading) _state.SettingsChanged();
    }

    // ================================================================ opening and closing

    public void Open()
    {
        _loading = true;
        Sync();
        _loading = false;

        _move++;
        _screen = Welcome;
        _finishing = false;
        foreach (var s in _screens) s.Visibility = s == WelcomeScreen ? Visibility.Visible : Visibility.Collapsed;
        _showing.Clear();
        _hiding.Clear();
        Footer.Visibility = Visibility.Collapsed;
        SkipButton.Visibility = ContinueButton.Visibility = Visibility.Visible;
        Motion.Rest(ContinueButton);
        Motion.Rest(Footer);
        foreach (var dot in Dots.Children.OfType<Border>()) { dot.Style = S("Dot"); dot.Width = 8; dot.Opacity = 1; }
        Visibility = Visibility.Visible;

        Motion.Rest(WelcomeScreen);
        Motion.Rest(Glow);
        Motion.Place(Glow, Vector3.Zero);
        _ = Motion.FadeIn(ShadeFill, 360);
        _ = Motion.Rise(CardHost, 40);
        _ = Motion.FadeIn(SkipButton, 400, 1200);
        StartDrift();
        PlayWelcome(160);
        DispatcherQueue.TryEnqueue(() => BeginButton.Focus(FocusState.Programmatic));
    }

    /// The screens show what's set now (the welcome can be seen again later).
    void Sync()
    {
        var s = _state.Settings;
        _themes.Select(s.Theme, false);
        _grounds.Select(LookNow.GroundNow, false);
        GlassClearSlider.Value = LookNow.GlassClear;
        GlassGrainSlider.Value = LookNow.GlassGrain;
        ShowGroundParts(false);

        _pictures.Select(PictureKey(WallNow.Source), false);
        _effects.Select(WallNow.Effect, false);
        ShowWallParts(false);
        PreviewImage.Source = null;
        Motion.Hide(PreviewNext);
        _wallStale = true;

        PickEngine(Omnibox.EngineById(s.SearchEngine), animate: false);
        _blockers.Select(BlockerLevels.LevelOf(s.BlockerOn, s.EnabledLists), false);
        _shownRules = 0;
        ResetBitwarden();
    }

    async void Finish(bool skipped)
    {
        if (_finishing) return;
        _finishing = true;
        _move++;
        _state.Settings.Welcomed = true;
        _state.SettingsChanged();
        _ = Motion.FadeOut(ShadeFill, skipped ? 240 : 340);
        await Motion.Leave(CardHost, skipped ? 240 : 320);
        Visibility = Visibility.Collapsed;
        StopLoops();
        Finished?.Invoke();
    }

    void StartDrift()
    {
        // Each on its own slow path and period, so together they never visibly repeat.
        Motion.Drift(Blob1, [new(0, 0, 0), new(140, 60, 0), new(60, 150, 0), new(-40, 70, 0)], 38);
        Motion.Drift(Blob2, [new(0, 0, 0), new(-120, 90, 0), new(-200, 10, 0), new(-60, -40, 0)], 46);
        Motion.Drift(Blob3, [new(0, 0, 0), new(110, -80, 0), new(220, -20, 0), new(80, 40, 0)], 52);
        Motion.Drift(Blob4, [new(0, 0, 0), new(-90, -110, 0), new(-170, -30, 0), new(-30, 30, 0)], 34);
    }

    void StopLoops()
    {
        foreach (var blob in new UIElement[] { Blob1, Blob2, Blob3, Blob4 }) Motion.Place(blob, Vector3.Zero);
        Motion.Rest(IconGlow);
        Motion.Place(Shimmer, Vector3.Zero);
        Motion.Hide(Shimmer);
        _typer?.Stop();
        _countTimer?.Stop();
    }

    // ================================================================ moving between screens

    void Continue()
    {
        if (_finishing) return;
        if (_screen == Done) Finish(skipped: false);
        else Go(_screen + 1);
    }

    async void Go(int to)
    {
        if (_finishing || to < 0 || to >= _screens.Length || to == _screen) return;
        int dir = to > _screen ? 1 : -1;
        var old = _screens[_screen];
        _screen = to;
        int move = ++_move;
        UpdateChrome();
        await Motion.SlideOut(old, -40 * dir);
        // A quicker click went somewhere else meanwhile: that move shows its own screen.
        if (move != _move)
        {
            if (old != _screens[_screen]) old.Visibility = Visibility.Collapsed;
            return;
        }
        foreach (var s in _screens) if (s != _screens[to]) s.Visibility = Visibility.Collapsed;
        Enter(to, dir);
    }

    void Enter(int i, int dir)
    {
        var screen = _screens[i];
        screen.Visibility = Visibility.Visible;
        if (screen is ScrollViewer scroller) scroller.ChangeView(null, 0, null, disableAnimation: true);
        _ = Motion.SlideIn(screen, 40 * dir);

        switch (i)
        {
            case Welcome:
                PlayWelcome(0);
                BeginButton.Focus(FocusState.Programmatic);
                return;
            case Done:
                PlayDone();
                StartButton.Focus(FocusState.Programmatic);
                return;
        }

        Motion.Stagger(ItemsOf(i), delay: 30, step: 70, distance: 14, ms: 460);
        switch (i)
        {
            case LookStep:
                Motion.Stagger(_themes.Buttons, 200, 45);
                Motion.Stagger(_grounds.Buttons, 330, 40);
                break;
            case WallStep:
                Motion.Stagger(_effects.Buttons, 240, 32);
                Motion.Stagger(_pictures.Buttons, 330, 28);
                if (_wallStale) _ = RefreshWallAsync(chips: true);
                break;
            case SearchStep:
                Motion.Stagger(_engines.Buttons, 240, 38);
                StartTyping();
                break;
            case PasswordStep:
                CheckBitwarden();
                break;
            case BlockerStep:
                Motion.Stagger(_blockers.Buttons, 220, 70, 20, 520);
                ShowRules();
                break;
        }
        ContinueButton.Focus(FocusState.Programmatic);
    }

    IEnumerable<UIElement> ItemsOf(int i) => i switch
    {
        LookStep => LookItems.Children,
        WallStep => WallItems.Children,
        SearchStep => SearchItems.Children,
        PasswordStep => PasswordItems.Children,
        BlockerStep => BlockerItems.Children,
        _ => [],
    };

    /// The footer, the dots, Skip and the colour behind, for the screen now.
    void UpdateChrome()
    {
        bool welcome = _screen == Welcome, done = _screen == Done;
        ShowOrHide(Footer, !welcome, rise: true);
        ShowOrHide(ContinueButton, !done);
        ShowOrHide(SkipButton, !done);
        if (welcome)
        {
            Motion.FadeTo(Glow, 1, 800);
            Motion.MoveTo(Glow, Vector3.Zero, 900);
        }
        else
        {
            Motion.FadeTo(Glow, 0.32f, 800);
            Motion.MoveTo(Glow, new Vector3(0, -150, 0), 1000);
        }

        for (int i = 0; i < Dots.Children.Count; i++)
        {
            var dot = (Border)Dots.Children[i];
            int step = i + LookStep;
            dot.Style = step <= _screen ? S("DotOn") : S("Dot");
            dot.Opacity = step < _screen ? 0.45 : 1;
            Motion.Animate(dot, "Width", step == _screen ? 26 : 8, 420, ease: Motion.Springy());
        }
    }

    readonly Dictionary<UIElement, int> _showing = [];
    readonly HashSet<UIElement> _hiding = [];

    /// Shows (popping, or rising into place) or fades away; a later call wins over
    /// an earlier one still fading.
    async void ShowOrHide(UIElement e, bool show, bool rise = false)
    {
        int ticket = _showing[e] = _showing.GetValueOrDefault(e) + 1;
        if (show)
        {
            if (e.Visibility == Visibility.Visible && !_hiding.Contains(e)) return;
            _hiding.Remove(e);
            e.Visibility = Visibility.Visible;
            if (rise) await Motion.FadeUp(e, 160, 10, 380);
            else await Motion.Pop(e, 120, 0.85f, 0.7f);
        }
        else if (e.Visibility == Visibility.Visible)
        {
            _hiding.Add(e);
            await Motion.FadeOut(e, 160);
            if (_showing[e] != ticket) return;
            _hiding.Remove(e);
            e.Visibility = Visibility.Collapsed;
        }
    }

    void OnContinueClick(object sender, RoutedEventArgs e) => Continue();
    void OnBackClick(object sender, RoutedEventArgs e) => Go(_screen - 1);
    void OnSkipClick(object sender, RoutedEventArgs e) => Finish(skipped: true);
    void OnStartClick(object sender, RoutedEventArgs e) => Finish(skipped: false);

    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool alt = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);
        switch (e.Key)
        {
            case VirtualKey.Enter:
                Continue();
                e.Handled = true;
                break;
            case VirtualKey.Left when alt:
                Go(_screen - 1);
                e.Handled = true;
                break;
            case VirtualKey.Escape:
                // A stray Esc doesn't skip the welcome; Skip does.
                e.Handled = true;
                break;
        }
    }

    // ================================================================ 1. welcome

    void PlayWelcome(int delay)
    {
        _ = BloomAsync(delay);
        _ = Motion.Pop(WelcomeIcon, delay + 140, 0.72f, 0.55f, 60);
        int i = 0;
        foreach (var letter in TitleLetters.Children) _ = Motion.FadeUp(letter, delay + 380 + i++ * 38, 16, 560);
        _ = Motion.FadeUp(Slogan, delay + 380 + i * 38 + 140, 10, 560);
        _ = Motion.Pop(BeginButton, delay + 980, 0.5f, 0.5f, 55);
        _ = Motion.FadeIn(BeginHint, 500, delay + 1300);
    }

    async Task BloomAsync(int delay)
    {
        await Motion.Pop(IconGlow, delay, 0.5f, 1f, 150);
        if (Visibility == Visibility.Visible && _screen == Welcome) Motion.Breathe(IconGlow, 1.07f, 7);
    }

    // ================================================================ 2. look

    void BuildThemeCards()
    {
        foreach (var (theme, name) in new[] { (Theme.System, "Same as Windows"), (Theme.Light, "Light"), (Theme.Dark, "Dark") })
        {
            var content = new StackPanel { Spacing = 10, Padding = new Thickness(10, 10, 10, 12) };
            var mini = new Grid { Width = 172, Height = 104, CornerRadius = new CornerRadius(8) };
            if (theme == Theme.System)
            {
                var light = MiniWindow(false);
                var dark = MiniWindow(true);
                light.Clip = new RectangleGeometry { Rect = new(0, 0, 86, 104) };
                dark.Clip = new RectangleGeometry { Rect = new(86, 0, 86, 104) };
                mini.Children.Add(light);
                mini.Children.Add(dark);
            }
            else mini.Children.Add(MiniWindow(theme == Theme.Dark));
            content.Children.Add(mini);
            content.Children.Add(new TextBlock { Text = name, Style = S("CardTitle"), HorizontalAlignment = HorizontalAlignment.Center });
            var choice = MakeCard(content, theme, 192, double.NaN, name);
            choice.Button.Click += (_, _) => PickTheme(theme);
            _themes.Add(choice);
            ThemeCards.Children.Add(choice.Button);
        }
    }

    /// A window in a few strokes: its frame, a column of tabs and a page.
    Grid MiniWindow(bool dark)
    {
        string mode = dark ? "Dark" : "Light";
        var g = new Grid();
        g.Children.Add(new Border { Style = S("MiniFrame" + mode) });
        var tabs = new StackPanel { Spacing = 6, Margin = new Thickness(10, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        foreach (var w in new[] { 34, 26, 30, 22 })
            tabs.Children.Add(new Border { Style = S("MiniLine" + mode), Height = 4, Width = w, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left });
        g.Children.Add(tabs);
        var lines = new StackPanel { Spacing = 6, Margin = new Thickness(12, 14, 12, 0) };
        foreach (var w in new[] { 60, 90, 76 })
            lines.Children.Add(new Border { Style = S("MiniLine" + mode), Height = 4, Width = w, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left });
        g.Children.Add(new Border { Style = S("MiniPage" + mode), Margin = new Thickness(54, 10, 8, 8), CornerRadius = new CornerRadius(5), Child = lines });
        return g;
    }

    async void PickTheme(Theme theme)
    {
        _themes.Select(theme, true);
        if (_state.Settings.Theme == theme) return;
        // The card cross-fades from the old mode to the new rather than snapping;
        // the window behind changes for real.
        await SnapshotCardAsync();
        _state.Settings.Theme = theme;
        Changed();
        AppearanceChanged?.Invoke();
        await Task.Delay(30);
        await Motion.FadeOut(Snapshot, 300);
        Snapshot.Visibility = Visibility.Collapsed;
        Snapshot.Source = null;
    }

    async Task SnapshotCardAsync()
    {
        if (!Motion.On) return;
        try
        {
            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(Card);
            Snapshot.Source = bitmap;
            Snapshot.Visibility = Visibility.Visible;
            Motion.Rest(Snapshot);
        }
        catch (Exception e) when (e is ArgumentException or System.Runtime.InteropServices.COMException) { }
    }

    static readonly (string Id, string Name)[] Grounds =
        [("solid", "Solid"), ("mica", "Mica"), ("frosted", "Frosted glass"), ("clear", "Clear glass")];

    void BuildGroundCards()
    {
        foreach (var (id, name) in Grounds)
        {
            var content = new StackPanel { Spacing = 9, Padding = new Thickness(8, 8, 8, 11) };
            content.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8), Width = 148, Height = 92,
                Child = new Image { Source = new BitmapImage(new Uri($"ms-appx:///Assets/Look/ground-{id}.png")), Stretch = Stretch.UniformToFill },
            });
            content.Children.Add(new TextBlock { Text = name, Style = S("CardTitle"), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center });
            var choice = MakeCard(content, id, 164, double.NaN, name);
            choice.Button.Click += (_, _) => PickGround(id);
            _grounds.Add(choice);
            GroundCards.Children.Add(choice.Button);
        }
    }

    void PickGround(string id)
    {
        _grounds.Select(id, true);
        if (LookNow.GroundNow == id) return;
        LookNow.Ground = id;
        LookNow.Glass = false;
        Changed();
        GlassChanged?.Invoke();
        ShowGroundParts(true);
    }

    async void ShowGroundParts(bool animate)
    {
        var text = LookNow.GroundNow switch
        {
            "solid" => "An opaque colour, the mode's own with a touch of the space's.",
            "frosted" => "What's behind the window, blurred, as through frosted glass. If Windows' transparency effects are off (Settings › Personalization › Colors) or battery saver is on, Windows shows it as a plain colour.",
            "clear" => "What's behind the window, as it is, with only the space's colour over it. Transparency sets how much.",
            _ => "Windows' Mica: a soft tint of your wallpaper. Nothing behind the window shows.",
        };
        bool glass = LookNow.IsGlass;
        if (!animate)
        {
            GroundHint.Text = text;
            GlassOptions.Visibility = glass ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        if (glass && GlassOptions.Visibility != Visibility.Visible)
        {
            GlassOptions.Visibility = Visibility.Visible;
            _ = Motion.FadeUp(GlassOptions, 80, 10, 360);
        }
        else if (!glass && GlassOptions.Visibility == Visibility.Visible)
        {
            _ = HideGlassAsync();
        }
        if (GroundHint.Text == text) return;
        await Motion.FadeOut(GroundHint, 110);
        GroundHint.Text = text;
        _ = Motion.FadeUp(GroundHint, 0, 6, 300);
    }

    async Task HideGlassAsync()
    {
        await Motion.FadeOut(GlassOptions, 160);
        if (!LookNow.IsGlass) GlassOptions.Visibility = Visibility.Collapsed;
        else Motion.Rest(GlassOptions);
    }

    void OnGlassSliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        // Also fires while the panel is built, before Initialize.
        if (_loading || _state is null) return;
        LookNow.GlassClear = GlassClearSlider.Value;
        LookNow.GlassGrain = GlassGrainSlider.Value;
        Changed();
        GlassChanged?.Invoke();
    }

    // ================================================================ 3. new tab

    bool _wallStale = true;
    int _wallRequest;

    void BuildPictureTiles()
    {
        var none = new Grid();
        none.Children.Add(new FontIcon { Glyph = "", FontSize = 14, Style = S("MutedIcon") });
        AddPictureTile(none, "none", "Nothing");
        foreach (var photo in Sources.Photos)
        {
            var image = new Image
            {
                Source = new BitmapImage(new Uri($"ms-appx:///Assets/Walls/{photo.Id}.jpg")) { DecodePixelWidth = 180 },
                Stretch = Stretch.UniformToFill,
            };
            AddPictureTile(new Border { CornerRadius = new CornerRadius(12), Child = image }, "builtin:" + photo.Id, photo.Name);
        }
    }

    void AddPictureTile(UIElement content, string source, string name)
    {
        var choice = MakeCard(content, source, 78, 54, name, badge: 18, radius: 12);
        ToolTipService.SetToolTip(choice.Button, name);
        choice.Button.Click += (_, _) => PickPicture(source);
        _pictures.Add(choice);
        PictureTiles.Children.Add(choice.Button);
    }

    void BuildEffectChips()
    {
        int i = 0;
        for (int c = 0; c < 3; c++) EffectChips.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var (effect, name) in Effects.All)
        {
            var image = new Image { Stretch = Stretch.UniformToFill };
            var content = new StackPanel { Spacing = 5, Padding = new Thickness(6, 6, 6, 7) };
            content.Children.Add(new Border { CornerRadius = new CornerRadius(7), Width = 88, Height = 50, Style = S("Tile"), Child = image });
            content.Children.Add(new TextBlock { Text = name, Style = S("CardTitle"), FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center });
            var choice = MakeCard(content, effect, 100, double.NaN, name, badge: 16, radius: 11);
            choice.Button.Click += (_, _) => PickEffect(effect);
            _effects.Add(choice);
            _effectThumbs[effect] = image;
            if (EffectChips.RowDefinitions.Count <= i / 3) EffectChips.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(choice.Button, i / 3);
            Grid.SetColumn(choice.Button, i % 3);
            EffectChips.Children.Add(choice.Button);
            i++;
        }
    }

    /// The tile a saved source belongs to: a built-in photo by its id now, or none.
    static string PictureKey(string source) =>
        source.StartsWith("builtin:", StringComparison.Ordinal) ? "builtin:" + Sources.PhotoFor(source[8..]).Id
        : source.Length == 0 ? "none" : source;

    void PickPicture(string source)
    {
        _pictures.Select(source, true);
        if (PictureKey(WallNow.Source) == source) return;
        WallNow.Source = source;
        Changed();
        WallChanged?.Invoke();
        ShowWallParts(true);
        _ = RefreshWallAsync(chips: true);
    }

    void PickEffect(Effect effect)
    {
        _effects.Select(effect, true);
        if (WallNow.Effect == effect) return;
        WallNow.Effect = effect;
        Changed();
        WallChanged?.Invoke();
        _ = RefreshWallAsync(chips: false);
    }

    void ShowWallParts(bool animate)
    {
        bool on = WallNow.IsOn;
        EffectChips.IsHitTestVisible = on;
        foreach (var b in _effects.Buttons) b.IsTabStop = on;
        if (animate) Motion.FadeTo(EffectChips, on ? 1 : 0.35f, 300);
        else EffectChips.Opacity = on ? 1 : 0.35;
        EffectHint.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        var s = WallNow.Source;
        PreviewCredit.Text = s.StartsWith("builtin:", StringComparison.Ordinal)
            ? "Photo: " + Sources.PhotoFor(s[8..]).Credit + ", from Wikimedia Commons"
            : s.StartsWith("picture:", StringComparison.Ordinal) ? "Your picture" : "";
    }

    /// The big preview, drawn at its real pixel size as the blank tab will be, and
    /// (with chips) each style's thumbnail over the picture now.
    async Task RefreshWallAsync(bool chips)
    {
        int request = ++_wallRequest;
        _wallStale = false;
        bool dark = ActualTheme == ElementTheme.Dark;
        var prefs = WallNow;
        if (!prefs.IsOn)
        {
            await Motion.FadeOut(PreviewImage, 240);
            if (request != _wallRequest) return;
            PreviewImage.Source = null;
            Motion.Rest(PreviewImage);
            foreach (var image in _effectThumbs.Values) image.Source = null;
            return;
        }

        StartShimmer();
        double scale = XamlRoot?.RasterizationScale ?? 1;
        double width = PreviewPage.ActualWidth > 8 ? PreviewPage.ActualWidth : 330;
        double height = PreviewPage.ActualHeight > 8 ? PreviewPage.ActualHeight : 216;
        int w = (int)Math.Round(width * scale), h = (int)Math.Round(height * scale);
        WriteableBitmap? big = null;
        try
        {
            if (await WallRenderer.SourceAsync(prefs, w, h) is { } source)
            {
                var style = prefs.StyleFor(dark);
                var pixels = await Task.Run(() => Effects.Apply(source, style));
                big = WallRenderer.ToBitmap(pixels);
            }
        }
        catch (Exception e) { App.WriteCrash(e); }
        if (request != _wallRequest) return;
        StopShimmer();

        PreviewNext.Source = big;
        await Motion.FadeIn(PreviewNext, 320);
        if (request != _wallRequest) return;
        PreviewImage.Source = big;
        Motion.Rest(PreviewImage);
        Motion.Hide(PreviewNext);

        if (!chips) return;
        int tw = (int)Math.Round(88 * scale), th = (int)Math.Round(50 * scale);
        int i = 0;
        foreach (var (effect, image) in _effectThumbs)
        {
            WriteableBitmap? thumb;
            try { thumb = await WallRenderer.ThumbnailAsync(prefs, effect, dark, tw, th); }
            catch (Exception e) { App.WriteCrash(e); return; }
            if (request != _wallRequest) return;
            image.Source = thumb;
            _ = Motion.FadeIn(image, 300, 20 * i++);
        }
    }

    void StartShimmer()
    {
        float w = (float)Math.Max(PreviewPage.ActualWidth, 200);
        _ = Motion.FadeIn(Shimmer, 160);
        Motion.Sweep(Shimmer, -140, w, 950);
    }

    async void StopShimmer()
    {
        await Motion.FadeOut(Shimmer, 220);
        Motion.Place(Shimmer, new Vector3(-140, 0, 0));
    }

    // ================================================================ 4. search

    const string Query = "quiet browsers";
    Microsoft.UI.Dispatching.DispatcherQueueTimer? _typer;

    static readonly Dictionary<string, string> EngineNotes = new()
    {
        ["duckduckgo"] = "Private. Doesn't track your searches.",
        ["google"] = "The largest index of the web.",
        ["bing"] = "Microsoft's search.",
        ["startpage"] = "Google's results, without the tracking.",
        ["brave"] = "Its own index. No tracking.",
        ["ecosia"] = "Its ad income plants trees.",
        ["kagi"] = "Paid. No ads, no tracking.",
    };

    static ImageSource? EngineIcon(string id) =>
        File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Engines", id + ".png"))
            ? new BitmapImage(new Uri($"ms-appx:///Assets/Engines/{id}.png"))
            : null;

    void BuildEngineCards()
    {
        for (int c = 0; c < 4; c++) EngineCards.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int i = 0;
        foreach (var engine in Omnibox.Engines)
        {
            var content = new StackPanel { Spacing = 4, Padding = new Thickness(16, 16, 16, 14) };
            UIElement icon = EngineIcon(engine.Id) is { } source
                ? new Image { Source = source, Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Left }
                : Monogram(engine.Name);
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = engine.Name, Style = S("CardTitle"), Margin = new Thickness(0, 8, 0, 0) });
            content.Children.Add(new TextBlock { Text = EngineNotes.GetValueOrDefault(engine.Id, ""), Style = S("CardNote") });
            var choice = MakeCard(content, engine.Id, 182, 120, engine.Name);
            choice.Button.Click += (_, _) => PickEngine(engine, animate: true);
            _engines.Add(choice);
            if (EngineCards.RowDefinitions.Count <= i / 4) EngineCards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(choice.Button, i / 4);
            Grid.SetColumn(choice.Button, i % 4);
            EngineCards.Children.Add(choice.Button);
            i++;
        }
    }

    UIElement Monogram(string name)
    {
        var g = new Grid { Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Left };
        g.Children.Add(new Ellipse { Style = S("AccentSoftFill") });
        g.Children.Add(new TextBlock { Text = name[..1], FontWeight = Microsoft.UI.Text.FontWeights.Bold, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return g;
    }

    async void PickEngine(SearchEngine engine, bool animate)
    {
        _engines.Select(engine.Id, animate);
        bool same = _state.Settings.SearchEngine == engine.Id && MockSearchWith.Text.Length > 0;
        _state.Settings.SearchEngine = engine.Id;
        Changed();
        if (same) return;
        MockEngineIcon.Source = EngineIcon(engine.Id);
        if (!animate)
        {
            MockSearchWith.Text = $"Search with {engine.Name}";
            return;
        }
        _ = Motion.Pop(MockEngineIcon, 0, 0.4f, 0.5f, 50);
        await Motion.SlideOut(MockSearchWith, 0, -8, 130);
        if (_state.Settings.SearchEngine != engine.Id) return;
        MockSearchWith.Text = $"Search with {engine.Name}";
        _ = Motion.FadeUp(MockSearchWith, 0, 8, 280);
    }

    /// The address field types a search, a letter at a time, after a breath.
    void StartTyping()
    {
        _typer?.Stop();
        Motion.Blink(MockCaret);
        if (!Motion.On) { MockQuery.Text = Query; return; }
        MockQuery.Text = "";
        int i = 0, wait = 8;
        _typer = DispatcherQueue.CreateTimer();
        _typer.Interval = TimeSpan.FromMilliseconds(62);
        _typer.Tick += (t, _) =>
        {
            if (wait-- > 0) return;
            if (i >= Query.Length) { t.Stop(); return; }
            MockQuery.Text = Query[..++i];
        };
        _typer.Start();
    }

    // ================================================================ 5. passwords

    bool _bitwardenAdded, _bitwardenBusy, _bitwardenChecked;

    void ResetBitwarden()
    {
        _bitwardenAdded = _bitwardenBusy = _bitwardenChecked = false;
        AddBitwardenButton.Width = 172;
        BitwardenLabel.Text = "Add Bitwarden";
        Motion.Rest(BitwardenLabel);
        BitwardenRing.IsActive = false;
        Motion.Hide(BitwardenRing);
        Motion.Hide(BitwardenCheck);
        BitwardenCheck.StrokeDashOffset = 9;
        NotNowButton.Visibility = Visibility.Visible;
        Motion.Rest(NotNowButton);
        BitwardenStatus.Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(AddBitwardenButton, "Add Bitwarden");
    }

    async void CheckBitwarden()
    {
        if (_bitwardenChecked || _bitwardenAdded || HasBitwarden is null) return;
        _bitwardenChecked = true;
        bool has;
        try { has = await HasBitwarden(); }
        catch (Exception) { return; }
        if (has && !_bitwardenAdded) ShowBitwardenAdded(animate: true, "Already added. It's in the sidebar, beside the puzzle button.");
    }

    async void OnAddBitwardenClick(object sender, RoutedEventArgs e)
    {
        if (_bitwardenBusy || _bitwardenAdded || AddBitwarden is null) return;
        _bitwardenBusy = true;
        // The button gathers itself into a ring while it works.
        _ = Motion.FadeOut(BitwardenLabel, 120);
        Motion.Animate(AddBitwardenButton, "Width", 44, 360);
        BitwardenRing.IsActive = true;
        _ = Motion.FadeIn(BitwardenRing, 220, 200);
        ShowBitwardenStatus("Downloading it and checking its signature…");
        try
        {
            await AddBitwarden();
            ShowBitwardenAdded(animate: true, "Added and pinned to the sidebar. Sign in from its button there.");
        }
        catch (Exception ex)
        {
            await Motion.FadeOut(BitwardenRing, 120);
            BitwardenRing.IsActive = false;
            BitwardenLabel.Text = "Try again";
            Motion.Animate(AddBitwardenButton, "Width", 172, 380, ease: Motion.Springy());
            _ = Motion.FadeIn(BitwardenLabel, 220, 160);
            Motion.Shake(AddBitwardenButton);
            ShowBitwardenStatus("Couldn't add it: " + ex.Message + " You can add it later from the puzzle button.");
        }
        _bitwardenBusy = false;
    }

    async void ShowBitwardenAdded(bool animate, string status)
    {
        _bitwardenAdded = true;
        AutomationProperties.SetName(AddBitwardenButton, "Bitwarden added");
        Motion.Hide(BitwardenLabel);
        if (animate) Motion.Animate(AddBitwardenButton, "Width", 44, 300);
        else AddBitwardenButton.Width = 44;
        _ = Motion.FadeOut(BitwardenRing, 140);
        BitwardenRing.IsActive = false;
        Motion.Rest(BitwardenCheck);
        Motion.Pulse(AddBitwardenButton, 1.12f);
        Motion.Animate(BitwardenCheck, "StrokeDashOffset", 0, 460, from: 9, delay: 120);
        ShowBitwardenStatus(status);
        if (NotNowButton.Visibility == Visibility.Visible)
        {
            await Motion.FadeOut(NotNowButton, 160);
            NotNowButton.Visibility = Visibility.Collapsed;
        }
    }

    async void ShowBitwardenStatus(string text)
    {
        if (BitwardenStatus.Visibility == Visibility.Visible)
        {
            await Motion.FadeOut(BitwardenStatus, 100);
        }
        BitwardenStatus.Text = text;
        BitwardenStatus.Visibility = Visibility.Visible;
        _ = Motion.FadeUp(BitwardenStatus, 0, 8, 320);
    }

    // ================================================================ 6. blocker

    Microsoft.UI.Dispatching.DispatcherQueueTimer? _countTimer;
    int _shownRules;

    void BuildBlockerCards()
    {
        var levels = new (BlockerLevel Level, string Name, string Text)[]
        {
            (BlockerLevel.Off, "Off", "Pages as their sites send them. Nothing is blocked."),
            (BlockerLevel.Standard, "Standard", "Ads and trackers, with the lists uBlock Origin uses. Pages look as they should."),
            (BlockerLevel.Strict, "Strict", "Also cookie banners, newsletter pop-ups and other annoyances. Now and then a page may need the shield."),
        };
        int column = 0;
        foreach (var (level, name, text) in levels)
        {
            BlockerCards.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var shield = new Grid { Width = 50, Height = 50, HorizontalAlignment = HorizontalAlignment.Left };
            if (level == BlockerLevel.Strict) shield.Children.Add(new Ellipse { Style = S("AccentFill") });
            else if (level == BlockerLevel.Standard) shield.Children.Add(new Ellipse { Style = S("AccentSoftFill") });
            else shield.Children.Add(new Ellipse { Style = S("OutlineRing") });
            shield.Children.Add(new FontIcon
            {
                Glyph = "", FontSize = 20,
                Style = S(level switch { BlockerLevel.Strict => "OnAccentIcon", BlockerLevel.Standard => "AccentIcon", _ => "MutedIcon" }),
            });
            var content = new StackPanel { Spacing = 6, Padding = new Thickness(22, 22, 22, 20) };
            content.Children.Add(shield);
            content.Children.Add(new TextBlock { Text = name, Style = S("CardTitle"), FontSize = 17, Margin = new Thickness(0, 12, 0, 0) });
            content.Children.Add(new TextBlock { Text = text, Style = S("CardNote"), FontSize = 13, LineHeight = 19 });
            var choice = MakeCard(content, level, 250, 214, name);
            choice.Button.Click += (_, _) => PickBlocker(level);
            _blockers.Add(choice);
            _shields[level] = shield;
            Grid.SetColumn(choice.Button, column++);
            BlockerCards.Children.Add(choice.Button);
        }
    }

    async void PickBlocker(BlockerLevel level)
    {
        _blockers.Select(level, true);
        Motion.Pulse(_shields[level], level == BlockerLevel.Strict ? 1.22f : 1.12f);
        var s = _state.Settings;
        if (BlockerLevels.LevelOf(s.BlockerOn, s.EnabledLists) == level) return;
        s.BlockerOn = level != BlockerLevel.Off;
        s.EnabledLists = BlockerLevels.ListsFor(level, s.EnabledLists);
        Changed();
        if (level == BlockerLevel.Off) { ShowRules(); return; }
        RulesCount.Text = "Reading the lists…";
        try
        {
            await _shield.RefreshAsync(force: false);
            await _shield.RebuildAsync();
        }
        catch (Exception e) { App.WriteCrash(e); }
        ShowRules();
    }

    /// How many rules are in use, counting up (or down) to the number.
    void ShowRules()
    {
        if (!_state.Settings.BlockerOn)
        {
            _countTimer?.Stop();
            _shownRules = 0;
            RulesCount.Text = "Nothing is blocked.";
            return;
        }
        if (_shield.IsBuilding) { RulesCount.Text = "Reading the lists…"; return; }
        var stats = _shield.Rules.Stats;
        CountTo(stats.NetworkRules + stats.CosmeticRules);
    }

    void CountTo(int target)
    {
        _countTimer?.Stop();
        if (!Motion.On || _shownRules == target)
        {
            _shownRules = target;
            RulesCount.Text = RulesText(target);
            return;
        }
        int from = _shownRules;
        var start = DateTime.UtcNow;
        _countTimer = DispatcherQueue.CreateTimer();
        _countTimer.Interval = TimeSpan.FromMilliseconds(16);
        _countTimer.Tick += (t, _) =>
        {
            double p = Math.Min(1, (DateTime.UtcNow - start).TotalMilliseconds / 700);
            double eased = 1 - Math.Pow(1 - p, 3);
            _shownRules = (int)Math.Round(from + (target - from) * eased);
            RulesCount.Text = RulesText(_shownRules);
            if (p >= 1) t.Stop();
        };
        _countTimer.Start();
    }

    static string RulesText(int rules) => $"{rules:N0} rules in use";

    // ================================================================ 7. all set

    void PlayDone()
    {
        FillRecap();
        DoneCheck.StrokeDashOffset = 9;
        _ = Motion.Pop(DoneBadge, 80, 0.4f, 0.55f, 60);
        Motion.Animate(DoneCheck, "StrokeDashOffset", 0, 520, from: 9, delay: 380);
        var items = DoneItems.Children.Where(c => c != DoneBadge && c != Recap && c != StartButton).ToList();
        Motion.Stagger(items, 260, 80, 12, 480);
        int end = Motion.Stagger(Recap.Children, 520, 70, 10, 420);
        _ = Motion.Pop(StartButton, end - 160, 0.7f, 0.6f, 55);
    }

    void FillRecap()
    {
        Recap.Children.Clear();
        var s = _state.Settings;
        var theme = s.Theme switch { Theme.Light => "Light", Theme.Dark => "Dark", _ => "Light or dark with Windows" };
        var ground = LookNow.GroundNow switch { "solid" => "a solid window", "frosted" => "frosted glass", "clear" => "clear glass", _ => "Mica" };
        RecapLine("", $"{theme}, on {ground}");
        RecapLine("", WallRecap());
        RecapLine("", $"Searching with {Omnibox.EngineById(s.SearchEngine).Name}");
        RecapLine("", _bitwardenAdded ? "Bitwarden, pinned to the sidebar" : "No password manager yet");
        RecapLine("", BlockerLevels.LevelOf(s.BlockerOn, s.EnabledLists) switch
        {
            BlockerLevel.Off => "The blocker is off",
            BlockerLevel.Strict => "Blocking ads, trackers and annoyances",
            _ => "Blocking ads and trackers",
        });
    }

    string WallRecap()
    {
        var s = WallNow.Source;
        if (!WallNow.IsOn) return "A plain blank tab";
        var picture = s.StartsWith("builtin:", StringComparison.Ordinal) ? Sources.PhotoFor(s[8..]).Name
            : s.StartsWith("picture:", StringComparison.Ordinal) ? "Your picture"
            : s.StartsWith("gradient:", StringComparison.Ordinal) ? "A gradient" : "A colour";
        if (WallNow.Effect == Effect.None) return $"{picture} behind new tabs";
        var effect = Effects.All.First(e => e.Effect == WallNow.Effect).Name.ToLowerInvariant();
        return $"{picture}, {effect}, behind new tabs";
    }

    void RecapLine(string glyph, string text)
    {
        var icon = new Grid { Width = 30, Height = 30 };
        icon.Children.Add(new Ellipse { Style = S("AccentSoftFill") });
        icon.Children.Add(new FontIcon { Glyph = glyph, FontSize = 13, Style = S("AccentIcon") });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = text, Style = S("RecapText") });
        Recap.Children.Add(row);
    }

    // ================================================================ choice cards

    /// A card to choose: a surface, its content, a wash on hover, and the ring and
    /// check badge that come with being chosen.
    Choice MakeCard(UIElement content, object value, double width, double height, string name, double badge = 22, double radius = 14)
    {
        var corner = new CornerRadius(radius);
        var hover = new Border { Style = S("CardHover"), CornerRadius = corner };
        var ring = new Border { Style = S("CardRing"), CornerRadius = corner };
        var check = new Grid
        {
            Width = badge, Height = badge, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, badge * 0.32, badge * 0.32, 0),
        };
        check.Children.Add(new Ellipse { Style = S("AccentFill") });
        check.Children.Add(new FontIcon { Glyph = "", FontSize = badge * 0.5, Style = S("OnAccentIcon") });
        var grid = new Grid { Width = width };
        if (!double.IsNaN(height)) grid.Height = height;
        grid.Children.Add(new Border { Style = S("CardSurface"), CornerRadius = corner });
        grid.Children.Add(hover);
        grid.Children.Add(content);
        grid.Children.Add(ring);
        grid.Children.Add(check);
        var button = new Button { Style = S("BareButton"), Content = grid, CornerRadius = corner };
        AutomationProperties.SetName(button, name);
        Motion.Hide(hover);
        Motion.Hide(ring);
        Motion.Hide(check);
        Hoverable(button, hover, 1.025f);
        return new Choice(button, ring, check, value);
    }

    /// Springs up a touch under the pointer and down when pressed; washes the card if it has one.
    static void Hoverable(Button b, UIElement? wash = null, float lift = 1.02f)
    {
        b.PointerEntered += (_, _) => { Motion.SpringScale(b, lift); if (wash is not null) Motion.FadeTo(wash, 1, 160); };
        b.PointerExited += (_, _) => { Motion.SpringScale(b, 1); if (wash is not null) Motion.FadeTo(wash, 0, 260); };
        b.PointerCanceled += (_, _) => { Motion.SpringScale(b, 1); if (wash is not null) Motion.FadeTo(wash, 0, 260); };
        b.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => Motion.SpringScale(b, 0.97f, 0.7f, 40)), true);
        b.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => Motion.SpringScale(b, lift)), true);
    }

    sealed record Choice(Button Button, Border Ring, Grid Badge, object Value)
    {
        public bool On { get; set; }
    }

    /// Cards of which one is chosen.
    sealed class ChoiceGroup
    {
        readonly List<Choice> _items = [];
        public IEnumerable<Button> Buttons => _items.Select(c => c.Button);

        public void Add(Choice c) => _items.Add(c);

        public void Select(object value, bool animate)
        {
            foreach (var c in _items)
            {
                bool on = Equals(c.Value, value);
                if (animate && on == c.On) continue;
                c.On = on;
                if (!animate)
                {
                    if (on) { Motion.Rest(c.Ring); Motion.Rest(c.Badge); }
                    else { Motion.Hide(c.Ring); Motion.Hide(c.Badge); }
                }
                else if (on)
                {
                    _ = Motion.FadeIn(c.Ring, 220);
                    _ = Motion.Pop(c.Badge, 40, 0.2f, 0.5f, 50);
                }
                else
                {
                    _ = Motion.FadeOut(c.Ring, 180);
                    _ = Motion.Unpop(c.Badge);
                }
            }
        }
    }
}
