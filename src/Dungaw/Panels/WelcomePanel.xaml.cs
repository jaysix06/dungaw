using System.Numerics;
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

namespace Dungaw;

/// The welcome, on Dungaw's first launch, once more when it has something new
/// (Settings.WelcomeNow), and from Settings › About: bookmarks, the look, the blank
/// tab, search, Bitwarden and the blocker, a screen each. Choices are saved and
/// applied as they're made; Skip keeps what's chosen so far.
///
/// As on the phone, light falls through a window onto a wall behind it all, and at
/// the end the wall opens like a window. The steps are on a pane of glass over it.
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
    /// "What's new" on the last screen: the panel has finished first.
    public event Action? WhatsNewRequested;
    /// Adds Bitwarden from the Chrome Web Store and pins it, giving its name.
    public Func<Task<string>>? AddBitwarden { get; set; }
    /// Whether Bitwarden is already there (the welcome seen again).
    public Func<Task<bool>>? HasBitwarden { get; set; }

    const int Welcome = 0, BookmarkStep = 1, LookStep = 2, WallStep = 3, SearchStep = 4, PasswordStep = 5, BlockerStep = 6, Done = 7;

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
        PaneGlass.Background = new PaneBrush();
        PaneSheet.Background = _sheet;
    }

    public void Initialize(AppState state, ShieldService shield)
    {
        _state = state;
        _shield = shield;
        _screens = [WelcomeScreen, BookmarkScreen, LookScreen, WallScreen, SearchScreen, PasswordScreen, BlockerScreen, DoneScreen];

        foreach (var ch in AppInfo.Name)
            TitleLetters.Children.Add(new TextBlock { Text = ch.ToString(), Style = S("TitleLetter") });
        BuildThemeCards();
        BuildGroundCards();
        BuildPictureTiles();
        BuildEffectChips();
        BuildEngineCards();
        BuildBlockerCards();
        // A dot for each choice; the hello and the end aren't any.
        for (int i = BookmarkStep; i <= BlockerStep; i++) Dots.Children.Add(new Border { Style = S("Dot"), Width = 8 });

        Hoverable(BeginButton, lift: 1.08f);
        Hoverable(ContinueButton, lift: 1.03f);
        Hoverable(StartButton, lift: 1.04f);
        Hoverable(AddBitwardenButton, lift: 1.03f);
        Hoverable(BackButton, lift: 1.02f);
        Hoverable(NotNowButton, lift: 1.02f);
        Hoverable(SkipButton, lift: 1.04f);

        Hoverable(WhatsNewButton, lift: 1.02f);

        Snapshot.Margin = new Thickness(0);
        Motion.Hide(DoneRing);
        Motion.Hide(Shimmer);
        Motion.Hide(BitwardenRing);
        Motion.Hide(BitwardenCheck);

        _shield.Updated += () => { if (Visibility == Visibility.Visible && _screen == BlockerStep) ShowRules(); };
        PaneBrush.Failed += () => DispatcherQueue.TryEnqueue(() => TintPane(0));
        ActualThemeChanged += (_, _) =>
        {
            Relight();
            _wallStale = true;
            if (Visibility == Visibility.Visible && _screen == WallStep) _ = RefreshWallAsync(chips: true);
        };
    }

    /// A style of the welcome's own, or one shared by the app (Design.xaml).
    Style S(string key) => (Style)(Resources.TryGetValue(key, out var own) ? own : Application.Current.Resources[key]);

    void Changed()
    {
        if (!_loading) _state.SettingsChanged();
    }

    // ================================================================ opening and closing

    /// atLaunch: it's there before the window behind it is seen, rather than fading in over it.
    /// whatsNew: the version whose notes the last screen offers, after an update.
    public void Open(bool atLaunch = false, string? whatsNew = null)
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
        Dots.Visibility = Visibility.Visible;
        Motion.Rest(Dots);
        BackAgain.Visibility = _state.Settings.UsedBefore && _state.Settings.WelcomeDue ? Visibility.Visible : Visibility.Collapsed;
        WhatsNewButton.Content = $"What's new in {whatsNew}";
        WhatsNewButton.Visibility = whatsNew is null ? Visibility.Collapsed : Visibility.Visible;
        Visibility = Visibility.Visible;
        _ = FindSourcesAsync();

        Motion.Rest(WelcomeScreen);
        bool dark = ActualTheme == ElementTheme.Dark;
        foreach (var leaf in Leaves)
        {
            leaf.Clip = null;
            Motion.Rest(leaf);
            leaf.Open(dark, 1800);
        }
        LeftSeam.Visibility = RightSeam.Visibility = Visibility.Collapsed;
        TintPane(0);
        if (atLaunch) Motion.Rest(Shade); else _ = Motion.FadeIn(Shade, 360);
        _ = Motion.Rise(CardHost, 60);
        _ = Motion.FadeIn(SkipButton, 400, 1200);
        PlayWelcome(200);
        DispatcherQueue.TryEnqueue(() => BeginButton.Focus(FocusState.Programmatic));
    }

    /// The screens show what's set now (the welcome can be seen again later).
    void Sync()
    {
        var s = _state.Settings;
        BookmarksBarSwitch.IsOn = LookNow.BookmarksBar;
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
        _state.Settings.SeeWelcome();
        _state.SettingsChanged();
        // What's on the pane goes, and the pane with it; then the wall opens in the
        // middle, like a window, onto Dungaw.
        await Motion.Leave(CardHost, skipped ? 200 : 280);
        CardHost.Opacity = 0;
        await OpenLeavesAsync(skipped ? 620 : 900);
        Visibility = Visibility.Collapsed;
        CardHost.Opacity = 1;
        StopLoops();
        Finished?.Invoke();
        if (_thenWhatsNew) WhatsNewRequested?.Invoke();
        _thenWhatsNew = false;
    }

    bool _thenWhatsNew;

    void OnWhatsNewClick(object sender, RoutedEventArgs e)
    {
        _thenWhatsNew = true;
        Finish(skipped: false);
    }

    void StopLoops()
    {
        foreach (var leaf in Leaves) leaf.Stop();
        Motion.Rest(IconGlow);
        Motion.Place(Shimmer, Vector3.Zero);
        Motion.Hide(Shimmer);
        _typer?.Stop();
        _countTimer?.Stop();
    }

    // ================================================================ the wall and the pane

    WindowLight[] Leaves => [LeftLeaf, RightLeaf];

    /// Each half of the wall, with the light on it, slides off its own side.
    async Task OpenLeavesAsync(int ms)
    {
        if (!Motion.On) return;
        double w = Shade.ActualWidth, h = Shade.ActualHeight, scale = XamlRoot?.RasterizationScale ?? 1;
        // On a whole pixel, so no line shows where they meet.
        double middle = Math.Round(w / 2 * scale) / scale;
        LeftLeaf.Clip = new RectangleGeometry { Rect = new(0, 0, middle, h) };
        RightLeaf.Clip = new RectangleGeometry { Rect = new(middle, 0, Math.Max(0, w - middle), h) };
        LeftSeam.Visibility = RightSeam.Visibility = Visibility.Visible;
        float far = (float)w / 2 + 2;
        _ = Motion.Part(LeftLeaf, -far, ms);
        _ = Motion.Part(LeftSeam, -far, ms);
        _ = Motion.Part(RightSeam, far, ms);
        await Motion.Part(RightLeaf, far, ms);
    }

    readonly SolidColorBrush _sheet = new();

    /// The tint over the glass: a breath of white, more of it on light; or a solid
    /// sheet where Windows doesn't draw glass.
    void TintPane(int ms)
    {
        bool dark = ActualTheme == ElementTheme.Dark;
        uint colour = PaneBrush.CanDraw ? dark ? 0x12FFFFFFu : 0x8CFFFFFFu : dark ? 0xFF1B1B1Fu : 0xFFF6F6F8u;
        PaneGrain.Visibility = PaneBrush.CanDraw ? Visibility.Visible : Visibility.Collapsed;
        var to = GlassLook.Colour(colour);
        if (ms <= 0 || !Motion.On) { _tinting?.Stop(); _tinting = null; _sheet.Color = to; return; }
        var fade = new Microsoft.UI.Xaml.Media.Animation.ColorAnimation { To = to, Duration = TimeSpan.FromMilliseconds(ms) };
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(fade, _sheet);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(fade, "Color");
        _tinting = new Microsoft.UI.Xaml.Media.Animation.Storyboard { Children = { fade } };
        _tinting.Begin();
    }

    Microsoft.UI.Xaml.Media.Animation.Storyboard? _tinting;

    /// Where the theme was chosen, on the wall: the new one spreads from there.
    Windows.Foundation.Point? _spreadFrom;

    /// Light or dark changed, here or in Windows: the wall, the light and the pane with it.
    void Relight()
    {
        if (Visibility != Visibility.Visible) return;
        bool dark = ActualTheme == ElementTheme.Dark;
        LeftLeaf.Change(dark, _spreadFrom);
        RightLeaf.Change(dark, null);
        _spreadFrom = null;
        TintPane(520);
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
            case BookmarkStep:
                Motion.Stagger(SourceRows.Children, 220, 60);
                break;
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
        BookmarkStep => BookmarkItems.Children,
        LookStep => LookItems.Children,
        WallStep => WallItems.Children,
        SearchStep => SearchItems.Children,
        PasswordStep => PasswordItems.Children,
        BlockerStep => BlockerItems.Children,
        _ => [],
    };

    /// The footer, the dots, Skip and the light behind, for the screen now.
    void UpdateChrome()
    {
        bool welcome = _screen == Welcome, done = _screen == Done;
        ShowOrHide(Footer, !welcome, rise: true);
        ShowOrHide(ContinueButton, !done);
        ShowOrHide(SkipButton, !done);
        ShowOrHide(Dots, !done);
        foreach (var leaf in Leaves) leaf.MoveTo(_screen / (double)Done);

        for (int i = 0; i < Dots.Children.Count; i++)
        {
            var dot = (Border)Dots.Children[i];
            int step = i + BookmarkStep;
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
        bool alt = KeyCapture.IsDown(VirtualKey.Menu);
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
        _ = Motion.FadeUp(BackAgain, delay + 380 + i * 38 + 240, 10, 560);
        _ = Motion.Pop(BeginButton, delay + 980, 0.5f, 0.5f, 55);
        _ = Motion.FadeIn(BeginHint, 500, delay + 1300);
    }

    async Task BloomAsync(int delay)
    {
        await Motion.Pop(IconGlow, delay, 0.5f, 1f, 150);
        if (Visibility == Visibility.Visible && _screen == Welcome) Motion.Breathe(IconGlow, 1.07f, 7);
    }

    // ================================================================ 2. bookmarks

    /// Reads a browser's bookmarks, or a file's, and keeps the new ones.
    public Func<string, Task<ImportResult>>? ImportBookmarks { get; set; }
    /// Asks for a bookmarks file; null when none was chosen.
    public Func<Task<string?>>? PickBookmarksFile { get; set; }

    int _finding;

    /// The browsers on this computer with bookmarks to bring, a row each, and a row for a file.
    async Task FindSourcesAsync()
    {
        int finding = ++_finding;
        SourceRows.Children.Clear();
        BookmarkLead.Text = "Looking for other browsers on this computer…";
        List<(BookmarkSource Source, int Count)> found;
        try { found = await Task.Run(CountSources); }
        catch (Exception e) { App.WriteCrash(e); found = []; }
        // Opened again meanwhile: that one fills the rows.
        if (finding != _finding) return;
        BookmarkLead.Text = found.Count > 0
            ? "From the other browsers on this computer. Dungaw only reads their files, and skips pages you have already."
            : "No other browser with bookmarks was found on this computer. You can bring them in from a file instead.";
        foreach (var (source, count) in found)
        {
            var row = new ImportRow(this, source.Name, Words.Count(count, "bookmark"), "Import", BrowserGlyph(source.Name));
            row.Chosen += () => _ = ImportIntoAsync(row, () => Task.FromResult<string?>(source.Path));
            SourceRows.Children.Add(row.Card);
            _ = ShowBrowserIconAsync(row, source.Name);
        }
        var file = new ImportRow(this, "From a file", "The file any browser exports, Firefox's included.", "Choose…",
            new FontIcon { Glyph = "\uE8E5", FontSize = 16, Style = S("MutedIcon") });
        file.Chosen += () => _ = ImportIntoAsync(file, PickBookmarksFile ?? (() => Task.FromResult<string?>(null)));
        SourceRows.Children.Add(file.Card);
        if (_screen == BookmarkStep) Motion.Stagger(SourceRows.Children, 0, 60);
    }

    static List<(BookmarkSource, int)> CountSources()
    {
        var all = new List<(BookmarkSource, int)>();
        foreach (var source in BookmarkImport.FindSources(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)))
        {
            // One that can't be read, or has nothing in it, isn't offered.
            try { if (BookmarkImport.FromFile(source.Path).Count is > 0 and var count) all.Add((source, count)); }
            catch (Exception e) when (BookmarkImport.IsUnreadable(e)) { App.Debug($"import: {source.Name}: {e.Message}"); }
        }
        return all;
    }

    async Task ImportIntoAsync(ImportRow row, Func<Task<string?>> pick)
    {
        if (row.Busy || ImportBookmarks is null) return;
        row.Busy = true;
        try
        {
            if (await pick() is not { } path) return;
            row.Work();
            var result = await ImportBookmarks(path);
            if (result.Found == 0) row.Again("Try again", BookmarkImport.Outcome(0, 0));
            else row.Finish(BookmarkImport.Outcome(result.Found, result.Added));
        }
        catch (Exception e)
        {
            if (!BookmarkImport.IsUnreadable(e)) App.WriteCrash(e);
            row.Again("Try again", "Couldn't read the bookmarks there.");
        }
        finally { row.Busy = false; }
    }

    void OnBookmarksBarToggled(object sender, RoutedEventArgs e)
    {
        if (_loading || _state is null || LookNow.BookmarksBar == BookmarksBarSwitch.IsOn) return;
        LookNow.BookmarksBar = BookmarksBarSwitch.IsOn;
        Changed();
        AppearanceChanged?.Invoke();
    }

    /// The browser's own icon in place of its letter, from where Windows says it is.
    static async Task ShowBrowserIconAsync(ImportRow row, string name)
    {
        if (BrowserPath(name) is { } exe && await FileIcons.OwnAsync(exe, picture: false) is { } icon)
            row.Icon = new Image { Source = icon, Width = 24, Height = 24 };
    }

    UIElement BrowserGlyph(string name) =>
        new TextBlock { Text = Tab.LetterOf(name), FontWeight = Microsoft.UI.Text.FontWeights.Bold, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Style = S("CardTitle") };

    /// Where Windows has the browser (its App Paths), by the name its bookmarks go by ("Chrome — Work").
    static string? BrowserPath(string name)
    {
        var exe = name.Split(" — ")[0] switch
        {
            "Chrome" => "chrome.exe", "Edge" => "msedge.exe", "Brave" => "brave.exe", "Vivaldi" => "vivaldi.exe",
            "Opera" or "Opera GX" => "opera.exe",
            // Helium's program goes by Chrome's name, so the folder tells them apart.
            "Helium" => "chrome.exe", _ => null,
        };
        if (exe is null) return null;
        var folder = name.StartsWith("Helium", StringComparison.Ordinal) ? @"\imput\Helium\" : @"\Google\Chrome";
        foreach (var root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        {
            try
            {
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                if (key?.GetValue(null) is string path && File.Exists(path.Trim('"'))
                    && (exe != "chrome.exe" || path.Contains(folder, StringComparison.OrdinalIgnoreCase)))
                    return path.Trim('"');
            }
            catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    /// A place to import from: its icon, its name, what's there (then what came of
    /// it), and a button that gathers into a ring while it works and ends as a check.
    sealed class ImportRow
    {
        const double Wide = 108, High = 38;

        readonly Border _icon;
        readonly TextBlock _note, _label;
        readonly Button _button;
        readonly ProgressRing _ring;
        readonly Microsoft.UI.Xaml.Shapes.Path _check;
        bool _done;

        public Border Card { get; }
        public bool Busy { get; set; }
        public event Action? Chosen;
        public UIElement Icon { set => _icon.Child = value; }

        public ImportRow(WelcomePanel panel, string name, string note, string action, UIElement icon)
        {
            _icon = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Child = icon };
            _icon.Style = panel.S("Tile");
            _note = new TextBlock { Text = note, Style = panel.S("CardNote") };
            _label = new TextBlock { Text = action, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _ring = new ProgressRing { Width = 18, Height = 18, IsActive = false, Style = panel.S("OnInkRing") };
            _check = (Microsoft.UI.Xaml.Shapes.Path)Microsoft.UI.Xaml.Markup.XamlReader.Load(
                """<Path xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Data="M 1,7 L 5,11.5 L 14,1.5" StrokeThickness="2.4" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" HorizontalAlignment="Center" VerticalAlignment="Center" StrokeDashArray="9" StrokeDashOffset="9" />""");
            _check.Style = panel.S("OnInkStroke");
            _button = new Button
            {
                Style = panel.S("PillAccentButton"), Width = Wide, Height = High, CornerRadius = new CornerRadius(High / 2), Padding = new Thickness(0),
                FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Content = new Grid { Children = { _label, _ring, _check } },
            };
            AutomationProperties.SetName(_button, $"{action.TrimEnd('…')}: {name}");
            Motion.Hide(_ring);
            Motion.Hide(_check);
            Hoverable(_button, lift: 1.04f);
            _button.Click += (_, _) => { if (!_done) Chosen?.Invoke(); };

            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
            words.Children.Add(new TextBlock { Text = name, Style = panel.S("CardTitle") });
            words.Children.Add(_note);
            // The button's room is kept while it's only a ring.
            var place = new Grid { Width = Wide, Children = { _button } };
            var row = new Grid { ColumnSpacing = 14 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(words, 1);
            Grid.SetColumn(place, 2);
            row.Children.Add(_icon);
            row.Children.Add(words);
            row.Children.Add(place);
            Card = new Border { Style = panel.S("CardSurface"), Padding = new Thickness(14, 12, 14, 12), Child = row };
        }

        public void Work()
        {
            _ = Motion.FadeOut(_label, 120);
            Motion.Animate(_button, "Width", High, 320);
            _ring.IsActive = true;
            _ = Motion.FadeIn(_ring, 200, 160);
        }

        public void Finish(string note)
        {
            _done = true;
            StopRing();
            AutomationProperties.SetName(_button, note);
            Motion.Rest(_check);
            Motion.Pulse(_button, 1.12f);
            Motion.Animate(_check, "StrokeDashOffset", 0, 460, from: 9, delay: 160);
            Say(note);
        }

        public void Again(string action, string note)
        {
            StopRing();
            _label.Text = action;
            Motion.Animate(_button, "Width", Wide, 360, ease: Motion.Springy());
            _ = Motion.FadeIn(_label, 220, 140);
            Motion.Shake(_button);
            Say(note);
        }

        void StopRing()
        {
            _ring.IsActive = false;
            Motion.Hide(_ring);
        }

        void Say(string note)
        {
            _note.Text = note;
            _ = Motion.FadeUp(_note, 0, 6, 320);
        }
    }

    // ================================================================ 3. look

    void BuildThemeCards()
    {
        foreach (var (theme, name) in Themes.All)
        {
            var content = new StackPanel { Spacing = 10, Padding = new Thickness(10, 10, 10, 12) };
            var mini = MiniWindow.ForTheme(theme, 172, 104);
            content.Children.Add(mini);
            content.Children.Add(new TextBlock { Text = name, Style = S("CardTitle"), HorizontalAlignment = HorizontalAlignment.Center });
            var choice = MakeCard(content, theme, 192, double.NaN, name);
            choice.Button.Click += (_, _) => PickTheme(theme, choice.Button);
            _themes.Add(choice);
            ThemeCards.Children.Add(choice.Button);
        }
    }

    async void PickTheme(Theme theme, FrameworkElement from)
    {
        _themes.Select(theme, true);
        if (_state.Settings.Theme == theme) return;
        // The new mode spreads over the wall from the card chosen, while what's on
        // the pane cross-fades from the old mode to the new rather than snapping.
        await SnapshotCardAsync();
        _spreadFrom = from.TransformToVisual(LeftLeaf)
            .TransformPoint(new Windows.Foundation.Point(from.ActualWidth / 2, from.ActualHeight / 2));
        _state.Settings.Theme = theme;
        Changed();
        AppearanceChanged?.Invoke();
        Relight();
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

    void BuildGroundCards()
    {
        foreach (var (id, name, _) in LookPrefs.Grounds)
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
        LookNow.PickGround(id);
        Changed();
        GlassChanged?.Invoke();
        ShowGroundParts(true);
    }

    async void ShowGroundParts(bool animate)
    {
        var text = LookNow.GroundAbout;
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

    // ================================================================ 4. new tab

    bool _wallStale = true;
    int _wallRequest;

    void BuildPictureTiles()
    {
        var none = new Grid();
        none.Children.Add(new FontIcon { Glyph = "", FontSize = 14, Style = S("MutedIcon") });
        AddPictureTile(none, "none", "None");
        foreach (var photo in Sources.Photos)
        {
            var image = new Image
            {
                Source = new BitmapImage(new Uri($"ms-appx:///Assets/Walls/{photo.Id}.jpg")) { DecodePixelWidth = 180 },
                Stretch = Stretch.UniformToFill,
            };
            AddPictureTile(new Border { CornerRadius = new CornerRadius(12), Child = image }, WallPrefs.PhotoSource(photo.Id), photo.Name);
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
        const int across = 4;
        int i = 0;
        for (int c = 0; c < across; c++) EffectChips.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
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
            if (EffectChips.RowDefinitions.Count <= i / across) EffectChips.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(choice.Button, i / across);
            Grid.SetColumn(choice.Button, i % across);
            EffectChips.Children.Add(choice.Button);
            i++;
        }
    }

    /// The tile a saved source belongs to: a built-in photo by its id now, or none.
    static string PictureKey(string source) =>
        WallPrefs.KindOf(source) == WallKind.Photo ? WallPrefs.PhotoSource(Sources.PhotoFor(WallPrefs.ArgumentOf(source)).Id)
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
        PreviewCredit.Text = WallNow.Photo?.CreditLine ?? (WallNow.Kind == WallKind.Picture ? "Your picture" : "");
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

    // ================================================================ 5. search

    const string Query = "quiet browsers";
    Microsoft.UI.Dispatching.DispatcherQueueTimer? _typer;

    static readonly Dictionary<string, string> EngineNotes = new()
    {
        ["duckduckgo"] = "Says it doesn't keep or track your searches.",
        ["google"] = "Google's own search.",
        ["bing"] = "Microsoft's search.",
        ["startpage"] = "Google's results, through Startpage.",
        ["brave"] = "Brave's own index.",
        ["ecosia"] = "Bing's results, with Ecosia's ads.",
        ["kagi"] = "Paid, with no ads.",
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
        g.Children.Add(new TextBlock { Text = Tab.LetterOf(name), FontWeight = Microsoft.UI.Text.FontWeights.Bold, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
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

    // ================================================================ 6. passwords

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
        if (has && !_bitwardenAdded) ShowBitwardenAdded(animate: true, "Already added. Its button is at the foot of the sidebar.");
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
            ShowBitwardenAdded(animate: true, "Added. Sign in from its button at the foot of the sidebar.");
        }
        catch (Exception ex)
        {
            await Motion.FadeOut(BitwardenRing, 120);
            BitwardenRing.IsActive = false;
            BitwardenLabel.Text = "Try again";
            Motion.Animate(AddBitwardenButton, "Width", 172, 380, ease: Motion.Springy());
            _ = Motion.FadeIn(BitwardenLabel, 220, 160);
            Motion.Shake(AddBitwardenButton);
            App.Debug("bitwarden: " + ex.Message);
            var why = ex is Extensions.CrxException ? ex.Message + " " : "";
            ShowBitwardenStatus($"Couldn't add it. {why}You can add it later from Extensions in the ⋮ menu.");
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

    // ================================================================ 7. blocker

    Microsoft.UI.Dispatching.DispatcherQueueTimer? _countTimer;
    int _shownRules;

    void BuildBlockerCards()
    {
        var levels = new (BlockerLevel Level, string Name, string Text)[]
        {
            (BlockerLevel.Off, "Off", "Nothing is blocked."),
            (BlockerLevel.Standard, "Standard", "Ads and trackers, with the lists uBlock Origin uses."),
            (BlockerLevel.Strict, "Strict", "Also cookie banners, newsletter pop-ups and other annoyances. Now and then a site may need the blocker off."),
        };
        int column = 0;
        foreach (var (level, name, text) in levels)
        {
            BlockerCards.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var shield = new Grid { Width = 50, Height = 50, HorizontalAlignment = HorizontalAlignment.Left };
            if (level == BlockerLevel.Strict) shield.Children.Add(new Ellipse { Style = S("ShieldFill") });
            else if (level == BlockerLevel.Standard) shield.Children.Add(new Ellipse { Style = S("ShieldSoftFill") });
            else shield.Children.Add(new Ellipse { Style = S("OutlineRing") });
            shield.Children.Add(new FontIcon
            {
                Glyph = "", FontSize = 20,
                Style = S(level switch { BlockerLevel.Strict => "OnAccentIcon", BlockerLevel.Standard => "ShieldIcon", _ => "MutedIcon" }),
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

    // ================================================================ 8. all set

    void PlayDone()
    {
        FillRecap();
        DoneCheck.StrokeDashOffset = 9;
        _ = Motion.Pop(DoneBadge, 80, 0.4f, 0.55f, 60);
        Motion.Animate(DoneCheck, "StrokeDashOffset", 0, 520, from: 9, delay: 380);
        Motion.Ring(DoneRing, 2.1f, 1200, 300);
        var items = DoneItems.Children.Where(c => c != DoneBadge && c != Recap && c != StartButton && c != WhatsNewButton).ToList();
        Motion.Stagger(items, 260, 80, 12, 480);
        int end = Motion.Stagger(Recap.Children, 520, 70, 10, 420);
        _ = Motion.Pop(StartButton, end - 160, 0.7f, 0.6f, 55);
        _ = Motion.FadeIn(WhatsNewButton, 360, end);
    }

    void FillRecap()
    {
        Recap.Children.Clear();
        Recap.RowDefinitions.Clear();
        var s = _state.Settings;
        int kept = _state.Bookmarks.All.Count;
        RecapLine("\uE728", kept == 0 ? "No bookmarks yet" : Words.Count(kept, "bookmark"));
        var theme = Themes.All.First(t => t.Theme == s.Theme).Name;
        var ground = LookNow.GroundNow switch { "solid" => "a solid window", "frosted" => "frosted glass", "clear" => "clear glass", _ => "Mica" };
        RecapLine("", $"{theme}, on {ground}");
        RecapLine("", WallRecap());
        RecapLine("", $"Searching with {Omnibox.EngineById(s.SearchEngine).Name}");
        RecapLine("", _bitwardenAdded ? "Bitwarden, at the foot of the sidebar" : "No password manager yet");
        RecapLine("", BlockerLevels.LevelOf(s.BlockerOn, s.EnabledLists) switch
        {
            BlockerLevel.Off => "The blocker is off",
            BlockerLevel.Strict => "Blocking ads, trackers and annoyances",
            _ => "Blocking ads and trackers",
        });
    }

    string WallRecap()
    {
        if (!WallNow.IsOn) return "Nothing behind a blank tab";
        var picture = WallNow.Kind switch
        {
            WallKind.Photo => WallNow.Photo!.Name,
            WallKind.Picture => "Your picture",
            WallKind.Gradient => "A gradient",
            _ => "A colour",
        };
        if (WallNow.Effect == Effect.None) return $"{picture} behind a blank tab";
        var effect = Effects.All.First(e => e.Effect == WallNow.Effect).Name.ToLowerInvariant();
        return $"{picture}, {effect}, behind a blank tab";
    }

    void RecapLine(string glyph, string text)
    {
        var icon = new Grid { Width = 30, Height = 30 };
        icon.Children.Add(new Ellipse { Style = S("AccentSoftFill") });
        icon.Children.Add(new FontIcon { Glyph = glyph, FontSize = 13, Style = S("AccentIcon") });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = text, Style = S("RecapText") });
        // Two across.
        int at = Recap.Children.Count;
        if (at % 2 == 0) Recap.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(row, at / 2);
        Grid.SetColumn(row, at % 2);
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
        Motion.Hover(b, lift, 0.97f);
        if (wash is null) return;
        b.PointerEntered += (_, _) => Motion.FadeTo(wash, 1, 160);
        b.PointerExited += (_, _) => Motion.FadeTo(wash, 0, 260);
        b.PointerCanceled += (_, _) => Motion.FadeTo(wash, 0, 260);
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
