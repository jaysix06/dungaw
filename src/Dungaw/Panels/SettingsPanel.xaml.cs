using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Dungaw.Address;
using Dungaw.Look;
using Dungaw.Shield;
using Dungaw.Store;
using Dungaw.Tabs;
using Windows.System;

namespace Dungaw;

/// Ctrl+,: the few things worth choosing, a card each.
public sealed partial class SettingsPanel : UserControl
{
    AppState _state = null!;
    ShieldService _shield = null!;
    Pages _pages = null!;
    Updates.Updater _updater = null!;
    bool _loading;

    public event Action? Dismissed;
    public event Action? AppearanceChanged;
    /// Glass's transparency or grain moved: only the backdrop needs doing again.
    public event Action? GlassChanged;
    public event Action? RestartToUpdateRequested;

    public SettingsPanel()
    {
        InitializeComponent();
        Look.GlassLook.Dress(ClearHistoryFlyout);
        Look.GlassLook.Dress(ClearDataFlyout);
        Selection.BoldSelected(SectionList);
        BuildThemeChoices();
        ActualThemeChanged += (_, _) => { if (_state is not null) ShowBlocker(animate: false); };
    }

    public void Initialize(AppState state, ShieldService shield, Pages pages, Updates.Updater updater)
    {
        _state = state;
        _shield = shield;
        _pages = pages;
        _updater = updater;
        // Names, not the engines: a list bound by property name doesn't survive
        // the app being compiled ahead of time.
        EngineBox.ItemsSource = Omnibox.Engines.Select(e => e.Name).ToList();
        _shield.Updated += () => { if (Visibility == Visibility.Visible) ShowRules(); };
        _updater.Changed += ShowUpdate;
        ShowUpdate();
        AboutName.Text = AppInfo.Name;
        VersionText.Text = $"{AppInfo.Name} {_updater.CurrentVersion}";
        LogRecorder.Changed += () => DispatcherQueue.TryEnqueue(ShowRecording);
        ShowRecording();
        DataFolderCard.Description = "Everything Dungaw keeps (tabs, history, bookmarks, settings, cookies, saved passwords and extensions) is in " + AppInfo.DataFolder + ".";
    }

    void ShowUpdate()
    {
        var u = _updater;
        UpdateText.Text = u.State switch
        {
            Updates.UpdateState.NotInstalled =>
                $"Version {u.CurrentVersion}, run from a build folder. Installed copies update themselves.",
            Updates.UpdateState.Checking => $"Version {u.CurrentVersion}. Looking for a newer one…",
            Updates.UpdateState.Downloading => $"Downloading the new version… {u.Progress}%",
            Updates.UpdateState.Ready =>
                $"Version {u.ReadyVersion} is ready. It takes over the next time you open {AppInfo.Name}, or restart now.",
            Updates.UpdateState.Failed => $"Version {u.CurrentVersion}. Couldn't check for updates; it will try again later.",
            _ => _state.Settings.LastUpdateCheck is { } t
                ? $"Version {u.CurrentVersion}, the newest. Checked {Words.Ago(t, DateTime.UtcNow)}."
                : $"Version {u.CurrentVersion}.",
        };
        CheckUpdatesButton.Visibility = u.IsInstalled && u.State != Updates.UpdateState.Ready
            ? Visibility.Visible : Visibility.Collapsed;
        CheckUpdatesButton.IsEnabled = u.State is not (Updates.UpdateState.Checking or Updates.UpdateState.Downloading);
        RestartUpdateButton.Visibility = u.State == Updates.UpdateState.Ready ? Visibility.Visible : Visibility.Collapsed;
    }

    /// About › Show the welcome again.
    public event Action? WelcomeRequested;
    void OnWelcomeClick(object sender, RoutedEventArgs e) => WelcomeRequested?.Invoke();

    /// About › What's new: the release notes, this version's first.
    public event Action? WhatsNewRequested;

    /// Settings › Bookmarks bar › Import bookmarks: the window lists the browsers found.
    public event Action<FrameworkElement>? ImportBookmarksRequested;
    void OnImportBookmarksClick(object sender, RoutedEventArgs e) => ImportBookmarksRequested?.Invoke(ImportBookmarksButton);
    void OnWhatsNewClick(object sender, RoutedEventArgs e) => WhatsNewRequested?.Invoke();

    void OnCheckUpdatesClick(object sender, RoutedEventArgs e) => _ = _updater.CheckAsync(evenIfRecent: true);
    void OnRestartUpdateClick(object sender, RoutedEventArgs e) => RestartToUpdateRequested?.Invoke();

    async void OnOpenDataFolderClick(object sender, RoutedEventArgs e) =>
        await Launcher.LaunchFolderPathAsync(AppInfo.DataFolder);

    /// The data folder with crash.log picked out, ready to attach to a message.
    async void OnShowCrashLogClick(object sender, RoutedEventArgs e)
    {
        var options = new FolderLauncherOptions();
        try { options.ItemsToSelect.Add(await Windows.Storage.StorageFile.GetFileFromPathAsync(App.CrashLogPath)); }
        catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException) { }
        await Launcher.LaunchFolderPathAsync(AppInfo.DataFolder, options);
    }

    // ---------------------------------------------------------------- Record a log

    Microsoft.UI.Dispatching.DispatcherQueueTimer? _recordingClock;

    void OnRecordClick(object sender, RoutedEventArgs e)
    {
        if (LogRecorder.Recording) { LogRecorder.Stop(); return; }
        var s = _state.Settings;
        double scale = XamlRoot?.RasterizationScale ?? 1;
        LogRecorder.Start(
            $"look: {s.Look.GroundNow}, theme {s.Theme}, tabs {(s.TabsOnTop ? "on top" : s.SidebarFolded ? "at the side, folded" : "at the side")}, " +
            $"screen scale {scale * 100:0}%, connection {s.Connection.Route}");
    }

    /// For the panel check: Record (or Stop) pressed, as a tester would.
    internal void CheckRecording(bool on) { if (on != LogRecorder.Recording) OnRecordClick(RecordButton, new RoutedEventArgs()); }

    /// The data folder's logs, with the latest recording picked out.
    async void OnShowRecordingClick(object sender, RoutedEventArgs e)
    {
        var options = new FolderLauncherOptions();
        try
        {
            if (LogRecorder.FilePath is { } path)
                options.ItemsToSelect.Add(await Windows.Storage.StorageFile.GetFileFromPathAsync(path));
        }
        catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException) { }
        await Launcher.LaunchFolderPathAsync(LogRecorder.Folder, options);
    }

    /// Recording or not, and for how long; the recording's file once one is made.
    void ShowRecording()
    {
        bool on = LogRecorder.Recording;
        RecordButton.Content = on ? "Stop" : "Record";
        ShowRecordingButton.Visibility = !on && LogRecorder.FilePath is not null ? Visibility.Visible : Visibility.Collapsed;
        if (on != (RecordingMark.Visibility == Visibility.Visible))
        {
            RecordingMark.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) Look.Motion.Breathe(RecordingDot, 1.35f, 2);
        }
        RecordingTime.Text = LogRecorder.Elapsed.ToString(LogRecorder.Elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
        if (on && _recordingClock is null)
        {
            _recordingClock = DispatcherQueue.CreateTimer();
            _recordingClock.Interval = TimeSpan.FromSeconds(1);
            _recordingClock.Tick += (_, _) => ShowRecording();
            _recordingClock.Start();
        }
        else if (!on && _recordingClock is not null)
        {
            _recordingClock.Stop();
            _recordingClock = null;
        }
    }

    public void Open()
    {
        _loading = true;
        var s = _state.Settings;
        CrashLogCard.Visibility = File.Exists(App.CrashLogPath) ? Visibility.Visible : Visibility.Collapsed;
        ShowKeyHints();
        EngineBox.SelectedIndex = Omnibox.Engines.ToList().IndexOf(Omnibox.EngineById(s.SearchEngine));
        SuggestionsToggle.IsOn = s.SearchSuggestions;
        ThemeChoice.SelectedIndex = (int)s.Theme;
        TabsOnTopToggle.IsOn = s.TabsOnTop;
        OpenLook();
        SleepBox.SelectedIndex = Array.IndexOf(SleepChoices, s.SleepAfterMinutes) is var i and >= 0 ? i : 2;
        FreezeToggle.IsOn = s.FreezeTabs;
        BlockerToggle.IsOn = s.BlockerOn;
        ShowBlocker(animate: false);
        ShowLists();
        ShowOffSites();
        ShowRules();
        OpenWall();
        OpenShortcuts();
        OpenDownloads();
        OpenConnection();
        _loading = false;
        SearchBox.Text = "";
        BuildIndex();
        Visibility = Visibility.Visible;
        // Back to the section you were last in.
        var section = SectionList.Items.OfType<ListViewItem>().FirstOrDefault(i => (string)i.Tag == _section)
            ?? (ListViewItem)SectionList.Items[0];
        SectionList.SelectedItem = section;
        ShowSection(_section, force: true);
        DispatcherQueue.TryEnqueue(() => section.Focus(FocusState.Programmatic));
    }

    /// Descriptions that name a key, with the keys in effect.
    void ShowKeyHints()
    {
        static string Sentence(string key, string text) => key.Length > 0 ? string.Format(text, key) : "";
        TabsOnTopCard.Description = "Instead of in the sidebar." + Sentence(KeyHints.Of("layout"), " {0} switches between the two.");
        SidebarEdgeCard.Description = "With the sidebar folded away" + Sentence(KeyHints.Of("fold"), " ({0})") +
            ", it comes back when the pointer reaches the window's left edge.";
        FoldIconsCard.Description = "Folding leaves a strip of icons instead of hiding the sidebar.";
    }

    void Changed()
    {
        if (!_loading) _state.SettingsChanged();
    }

    void OnEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || EngineBox.SelectedIndex < 0) return;
        _state.Settings.SearchEngine = Omnibox.Engines[EngineBox.SelectedIndex].Id;
        Changed();
    }

    void OnSuggestionsToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _state.Settings.SearchSuggestions = SuggestionsToggle.IsOn;
        Changed();
    }

    static readonly int[] SleepChoices = [0, 15, 30, 60, 120];

    void OnSleepChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SleepBox.SelectedIndex < 0) return;
        _state.Settings.SleepAfterMinutes = SleepChoices[SleepBox.SelectedIndex];
        Changed();
    }

    void OnFreezeToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _state.Settings.FreezeTabs = FreezeToggle.IsOn;
        Changed();
    }

    void OnTabsOnTopToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _state.Settings.TabsOnTop = TabsOnTopToggle.IsOn;
        Changed();
        AppearanceChanged?.Invoke();
    }

    // ------------------------------------------------------------ downloads

    void OpenDownloads()
    {
        var d = _state.Settings.Downloads;
        if (ConnectionsBox.Items.Count == 0)
            for (int n = DownloadPrefs.FewestConnections; n <= DownloadPrefs.MostConnections; n++) ConnectionsBox.Items.Add(n);
        AskWhereToggle.IsOn = d.AskWhere;
        FasterDownloadsToggle.IsOn = d.Faster;
        DownloadsForBox.SelectedIndex = d.OnlyOver ? 1 : 0;
        OverMegabytesBox.Value = Math.Max(1, d.OverMegabytes);
        ConnectionsBox.SelectedItem = d.ConnectionsNow;
        LimitSpeedToggle.IsOn = d.LimitSpeed;
        LimitSpeedBox.Value = d.LimitMegabytesPerSecond;
        ShowDownloadParts(animate: false);
    }

    void ShowDownloadParts(bool animate)
    {
        var d = _state.Settings.Downloads;
        Reveal(FasterDownloadsOptions, d.Faster, animate);
        Reveal(LimitSpeedOptions, d.LimitSpeed, animate);
        OverMegabytesParts.Visibility = d.OnlyOver ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnDownloadsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var d = _state.Settings.Downloads;
        d.AskWhere = AskWhereToggle.IsOn;
        d.Faster = FasterDownloadsToggle.IsOn;
        d.OnlyOver = DownloadsForBox.SelectedIndex == 1;
        if (ConnectionsBox.SelectedItem is int connections) d.Connections = connections;
        d.LimitSpeed = LimitSpeedToggle.IsOn;
        ShowDownloadParts(animate: true);
        DownloadsChanged();
    }

    void OnDownloadsChanged(object sender, SelectionChangedEventArgs e) => OnDownloadsChanged(sender, (RoutedEventArgs)e);

    void OnDownloadsNumberChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading) return;
        var d = _state.Settings.Downloads;
        // Cleared or nonsense: back to what it was.
        if (double.IsNaN(sender.Value))
        {
            sender.Value = sender == OverMegabytesBox ? d.OverMegabytes : d.LimitMegabytesPerSecond;
            return;
        }
        if (sender == OverMegabytesBox) d.OverMegabytes = (int)Math.Round(sender.Value);
        else d.LimitMegabytesPerSecond = Math.Round(sender.Value, 1);
        DownloadsChanged();
    }

    void DownloadsChanged()
    {
        Changed();
        // A new limit holds downloads already running at once.
        _pages.Downloads.ApplySettings();
    }

    // ------------------------------------------------------------ sections

    string _section = "General";

    sealed record SectionInfo(string Tag, string Title, string Subtitle);

    static readonly SectionInfo[] SectionInfos =
    [
        new("General", "General", "Searching, and how tabs rest."),
        new("Appearance", "Appearance", "Light or dark, and what the window sits on."),
        new("Tabs", "Tabs and sidebar", "How tabs and the sidebar look and fold away."),
        new("Address", "Address bar", "The address bar and the buttons beside it."),
        new("Page", "Page", "How pages look."),
        new("Bookmarks", "Bookmarks", "Bring them over from another browser, and a row of them above the page."),
        new("Wall", "Blank tab", "The wall a blank tab shows."),
        new("Downloads", "Downloads", "How files come down, and how fast."),
        new("Connection", "Connection", "Secure DNS, and the way Dungaw reaches the web."),
        new("Privacy", "Privacy and blocking", "Ads and trackers, and what sites keep."),
        new("Advanced", "Advanced", "Finer choices for tabs, pages, downloads and the connection, and help with problems."),
        new("Shortcuts", "Shortcuts", "Keys for every command."),
        new("About", "About and updates", "Version, updates and what Dungaw sends."),
    ];

    IEnumerable<(string Tag, StackPanel Panel)> Sections =>
    [
        ("General", GeneralSection), ("Appearance", AppearanceSection), ("Tabs", TabsSection),
        ("Address", AddressSection), ("Page", PageSection), ("Bookmarks", BookmarksSection),
        ("Wall", WallSection), ("Downloads", DownloadsSection), ("Connection", ConnectionSection), ("Privacy", PrivacySection), ("Advanced", AdvancedSection), ("Shortcuts", ShortcutsSection),
        ("About", AboutSection),
    ];

    /// For the debug walk through every panel (MainWindowPanelCheck.cs).
    internal IEnumerable<string> SectionTags => Sections.Select(s => s.Tag);
    internal void ShowSectionNamed(string tag) =>
        SectionList.SelectedItem = SectionList.Items.OfType<ListViewItem>().First(i => (string)i.Tag == tag);

    void OnSectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SectionList.SelectedItem is ListViewItem { Tag: string tag }) ShowSection(tag);
    }

    void ShowSection(string tag, bool force = false)
    {
        bool changed = tag != _section || force;
        _section = tag;
        StackPanel? shown = null;
        foreach (var (t, panel) in Sections)
        {
            if (t == tag) Gradual.Show(panel);
            if (t == tag && t == "Shortcuts") Gradual.Show(ShortcutRows);
            panel.Visibility = t == tag ? Visibility.Visible : Visibility.Collapsed;
            if (t == tag) shown = panel;
        }
        var info = SectionInfos.FirstOrDefault(s => s.Tag == tag) ?? SectionInfos[0];
        SectionTitle.Text = info.Title;
        SectionSubtitle.Text = info.Subtitle;
        SectionScroller.ChangeView(null, 0, null, disableAnimation: true);
        if (!changed || shown is null) return;

        // The heading rises in, then the cards follow as a wave; past the first
        // dozen they come together, so a long section isn't kept waiting.
        _ = Motion.FadeUp(SectionHead, 0, 8, 260);
        int i = 0;
        foreach (var child in shown.Children.Where(c => c.Visibility == Visibility.Visible))
            _ = Motion.FadeUp(child, 40 + 28 * Math.Min(i++, 12), 10, 360);
        if (tag == "Privacy") _ = Motion.Pop(ShieldBadge, 120, 0.7f);
        if (tag == "About") _ = PopAboutAsync();
    }

    async Task PopAboutAsync()
    {
        _ = Motion.Pop(AboutIcon, 100, 0.7f);
        await Motion.Pop(AboutGlow, 60, 0.5f, 1f, 150);
        if (_section == "About") Motion.Breathe(AboutGlow, 1.08f, 7);
    }

    // ------------------------------------------------------------ search

    // Internal, not private: the build writes the code that hands a list of these
    // to the search box outside this class, where a private one can't be named.
    internal sealed class SearchHit(string section, string sectionTitle, SettingCard card, string text)
    {
        public string Section { get; } = section;
        public SettingCard Card { get; } = card;
        public string Text { get; } = text;
        public string Header => Card.Header;
        public override string ToString() => $"{Card.Header}  ·  {sectionTitle}";
    }

    readonly List<SearchHit> _index = [];

    void BuildIndex()
    {
        _index.Clear();
        foreach (var (tag, panel) in Sections)
        {
            var title = SectionInfos.First(s => s.Tag == tag).Title;
            foreach (var card in CardsIn(panel))
                _index.Add(new SearchHit(tag, title, card,
                    $"{card.Header} {card.Description} {card.Keywords} {title}".ToLowerInvariant()));
        }
    }

    /// Every card under an element, drawn yet or not (sections out of sight aren't).
    static IEnumerable<SettingCard> CardsIn(object? element)
    {
        switch (element)
        {
            case SettingCard card:
                yield return card;
                break;
            case Panel panel:
                foreach (var child in Gradual.ChildrenOf(panel).ToList())
                    foreach (var c in CardsIn(child)) yield return c;
                break;
            case Border border:
                foreach (var c in CardsIn(border.Child)) yield return c;
                break;
        }
    }

    List<SearchHit> Find(string query)
    {
        var words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        return _index
            .Where(h => words.All(w => h.Text.Contains(w, StringComparison.Ordinal)))
            .OrderByDescending(h => words.All(w => h.Header.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Take(12)
            .ToList();
    }

    void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        ShowMatches(sender);
    }

    /// For MainWindow.CheckPanels: the search as if typed (a box set from code
    /// reports no typing, so it's run here directly).
    internal void CheckSearch(string text)
    {
        SearchBox.Text = text;
        ShowMatches(SearchBox);
    }

    void ShowMatches(AutoSuggestBox sender)
    {
        // Each list handed over on its own line, as the type it is: the published app
        // (native code) can only pass a list to the box if the build saw that exact
        // type going in, and one picked out with ?: between two kinds of list wasn't
        // (typing here crashed the app: "Value does not fall within the expected range").
        List<SearchHit> hits = Find(sender.Text);
        if (hits.Count > 0 || string.IsNullOrWhiteSpace(sender.Text)) sender.ItemsSource = hits;
        else sender.ItemsSource = NoSettingMatches;
    }

    static readonly List<string> NoSettingMatches = ["No setting matches"];

    void OnSearchChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is SearchHit hit) Go(hit);
    }

    void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var hit = args.ChosenSuggestion as SearchHit ?? Find(args.QueryText).FirstOrDefault();
        if (hit is not null) Go(hit);
    }

    void Go(SearchHit hit)
    {
        if (hit.Section == "Shortcuts" && ShortcutFilter.Text.Length > 0) ShortcutFilter.Text = "";
        var item = SectionList.Items.OfType<ListViewItem>().First(i => (string)i.Tag == hit.Section);
        if (!ReferenceEquals(SectionList.SelectedItem, item)) SectionList.SelectedItem = item;
        Gradual.Finish(Sections.First(s => s.Tag == hit.Section).Panel);
        Gradual.Finish(ShortcutRows);
        // Once the section is laid out, to the card.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            hit.Card.Point();
            if (hit.Card.Content is Control control) control.Focus(FocusState.Programmatic);
        });
    }

    // ------------------------------------------------------------ appearance

    void BuildThemeChoices()
    {
        foreach (var (theme, name) in Themes.All)
        {
            var content = new StackPanel { Spacing = 6, Padding = new Thickness(4) };
            content.Children.Add(MiniWindow.ForTheme(theme, 150, 94));
            content.Children.Add(new TextBlock { Text = name, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center });
            var item = new GridViewItem { Content = content, Tag = theme };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, name);
            ThemeChoice.Items.Add(item);
        }
        foreach (var (id, name, _) in LookPrefs.Grounds)
        {
            var content = new StackPanel { Spacing = 6, Padding = new Thickness(4) };
            content.Children.Add(new Image
            {
                Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri($"ms-appx:///Assets/Look/ground-{id}.png")),
                Width = 150, Height = 94,
            });
            content.Children.Add(new TextBlock { Text = name, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center });
            var item = new GridViewItem { Content = content, Tag = id };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, name);
            GroundChoice.Items.Add(item);
        }
    }

    void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeChoice.SelectedIndex < 0) return;
        _state.Settings.Theme = (Theme)ThemeChoice.SelectedIndex;
        Changed();
        AppearanceChanged?.Invoke();
    }

    void OpenLook()
    {
        var look = _state.Settings.Look;
        GroundChoice.SelectedItem = GroundChoice.Items.OfType<GridViewItem>().FirstOrDefault(i => (string)i.Tag == look.GroundNow);
        GlassClearSlider.Value = look.GlassClear;
        GlassGrainSlider.Value = look.GlassGrain;
        ShowGroundParts(animate: false);
        PageCardToggle.IsOn = look.PageCard;
        WindowButtonsBox.SelectedIndex = look.MacWindowButtons ? 0 : 1;
        RoomyTabsToggle.IsOn = look.RoomyTabs;
        CompactTabBarToggle.IsOn = look.CompactTabBar;
        NavButtonsToggle.IsOn = look.NavButtons;
        SidebarAtEdgeToggle.IsOn = look.SidebarAtEdge;
        LoadingLineToggle.IsOn = look.LoadingLine;
        LinkPreviewToggle.IsOn = look.LinkPreview;
        FoldToIconsToggle.IsOn = look.FoldToIcons;
        ResizableSidebarToggle.IsOn = look.ResizableSidebar;
        NowPlayingToggleSwitch.IsOn = look.NowPlaying;
        LettersToggle.IsOn = look.Letters;
        AddressAbovePageToggle.IsOn = look.AddressAbovePage;
        MinimalAddressToggle.IsOn = look.MinimalAddress;
        AddressWidthSlider.Value = look.AddressWidth;
        DarkenPagesToggle.IsOn = look.DarkenPages;
        ThinScrollbarsToggle.IsOn = look.ThinScrollbars;
        ShareSoundToggle.IsOn = look.ShareSoundInEngine;
        BookmarksBarToggle.IsOn = look.BookmarksBar;
        BookmarksIconsToggle.IsOn = look.BookmarksBarIconsOnly;
        BookmarksNewTabToggle.IsOn = look.BookmarksBarNewTabOnly;
        BookmarksOptions.Visibility = look.BookmarksBar ? Visibility.Visible : Visibility.Collapsed;
    }

    /// Options under a card, shown or tucked away with it.
    static void Reveal(UIElement nested, bool show, bool animate)
    {
        if (animate) Motion.Toggle(nested, show, e => Motion.FadeUp(e, 0, -6, 260), e => Motion.FadeOut(e, 150));
        else nested.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnGroundChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || GroundChoice.SelectedItem is not GridViewItem { Tag: string ground }) return;
        _state.Settings.Look.PickGround(ground);
        ShowGroundParts(animate: true);
        Changed();
        GlassChanged?.Invoke();
    }

    void ShowGroundParts(bool animate)
    {
        var look = _state.Settings.Look;
        Reveal(GlassOptions, look.IsGlass, animate);
        GroundText.Text = look.GroundAbout;
    }

    void OnGlassSliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_loading || _state is null) return;
        _state.Settings.Look.GlassClear = GlassClearSlider.Value;
        _state.Settings.Look.GlassGrain = GlassGrainSlider.Value;
        Changed();
        GlassChanged?.Invoke();
    }

    void OnWindowButtonsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || WindowButtonsBox.SelectedIndex < 0) return;
        _state.Settings.Look.MacWindowButtons = WindowButtonsBox.SelectedIndex == 0;
        Changed();
        AppearanceChanged?.Invoke();
    }

    void OnAddressWidthChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        // Also fires while the panel is built (the value moves up to Minimum), before Initialize.
        if (_loading || _state is null) return;
        _state.Settings.Look.AddressWidth = AddressWidthSlider.Value;
        Changed();
        AppearanceChanged?.Invoke();
    }

    void OnLookToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var look = _state.Settings.Look;
        look.PageCard = PageCardToggle.IsOn;
        look.RoomyTabs = RoomyTabsToggle.IsOn;
        look.CompactTabBar = CompactTabBarToggle.IsOn;
        look.NavButtons = NavButtonsToggle.IsOn;
        look.SidebarAtEdge = SidebarAtEdgeToggle.IsOn;
        look.LoadingLine = LoadingLineToggle.IsOn;
        look.LinkPreview = LinkPreviewToggle.IsOn;
        look.FoldToIcons = FoldToIconsToggle.IsOn;
        look.ResizableSidebar = ResizableSidebarToggle.IsOn;
        look.NowPlaying = NowPlayingToggleSwitch.IsOn;
        look.Letters = LettersToggle.IsOn;
        look.AddressAbovePage = AddressAbovePageToggle.IsOn;
        look.MinimalAddress = MinimalAddressToggle.IsOn;
        look.DarkenPages = DarkenPagesToggle.IsOn;
        look.ThinScrollbars = ThinScrollbarsToggle.IsOn;
        look.ShareSoundInEngine = ShareSoundToggle.IsOn;
        look.BookmarksBar = BookmarksBarToggle.IsOn;
        look.BookmarksBarIconsOnly = BookmarksIconsToggle.IsOn;
        look.BookmarksBarNewTabOnly = BookmarksNewTabToggle.IsOn;
        Reveal(BookmarksOptions, look.BookmarksBar, animate: true);
        Changed();
        AppearanceChanged?.Invoke();
    }

    // ------------------------------------------------------------ blocker

    void OnBlockerToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _state.Settings.BlockerOn = BlockerToggle.IsOn;
        Changed();
        ShowBlocker(animate: true);
    }

    void ShowBlocker(bool animate)
    {
        bool on = BlockerToggle.IsOn;
        BlockerTitle.Text = on ? "Blocking ads and trackers" : "The blocker is off";
        ShieldIcon.Glyph = on ? "" : "";
        ShieldIcon.Foreground = Palette.Brush(on ? "ShieldBrush" : "MutedTextBrush", ActualTheme);
        ShieldDisc.Fill = Palette.Brush(on ? "ShieldSoftBrush" : "SettingIconBrush", ActualTheme);
        if (animate)
        {
            if (on) _ = Motion.Pop(ShieldBadge, 0, 0.7f);
            else Motion.Pulse(ShieldBadge, 0.9f);
        }
    }

    void ShowLists()
    {
        ListsPanel.Children.Clear();
        var enabled = _shield.EnabledLists().Select(l => l.Id).ToHashSet();
        foreach (var list in FilterLists.Known)
            ListsPanel.Children.Add(ListRow(list, enabled.Contains(list.Id), removable: false));
        foreach (var url in _state.Settings.CustomListUrls)
            ListsPanel.Children.Add(ListRow(FilterLists.Custom(url), true, removable: true));
    }

    UIElement ListRow(FilterListInfo list, bool on, bool removable)
    {
        var updated = _shield.Lists.LastUpdated(list);
        var card = new SettingCard
        {
            Glyph = removable ? "" : "",
            Header = list.Name,
            Description = updated is { } u ? "Updated " + Words.Ago(u, DateTime.UtcNow) : "Not downloaded yet",
            Keywords = "filter list blocker",
            MinHeight = 56,
        };
        if (!removable)
        {
            var toggle = new ToggleSwitch { IsOn = on };
            toggle.Toggled += (_, _) => SetListEnabled(list, toggle.IsOn);
            card.Content = toggle;
            return card;
        }
        var remove = new Button { Content = "Remove" };
        remove.Click += (_, _) =>
        {
            _state.Settings.CustomListUrls.Remove(list.Url);
            Changed();
            ShowLists();
            _ = _shield.RebuildAsync();
        };
        card.Content = remove;
        return card;
    }


    void SetListEnabled(FilterListInfo list, bool on)
    {
        var ids = _state.Settings.EnabledLists ?? BlockerLevels.Defaults().ToList();
        ids.Remove(list.Id);
        if (on) ids.Add(list.Id);
        _state.Settings.EnabledLists = ids;
        Changed();
        _ = UpdateAfterListChangeAsync();
    }

    async Task UpdateAfterListChangeAsync()
    {
        RulesText.Text = "Updating…";
        await _shield.RefreshAsync(force: false);
        await _shield.RebuildAsync();
        ShowLists();
    }

    void OnCustomListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        OnAddListClick(sender, e);
        e.Handled = true;
    }

    const string AddListHint = "Any list in uBlock Origin's format, by its address.";

    void OnAddListClick(object sender, RoutedEventArgs e)
    {
        var url = CustomListBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            AddListCard.Description = "Use the list's https:// address.";
            AddListCard.SetWarning(true);
            Motion.Shake(CustomListBox);
            return;
        }
        AddListCard.Description = AddListHint;
        AddListCard.SetWarning(false);
        if (_state.Settings.CustomListUrls.Contains(url)) return;
        _state.Settings.CustomListUrls.Add(url);
        CustomListBox.Text = "";
        Changed();
        ShowLists();
        _ = UpdateAfterListChangeAsync();
    }

    async void OnUpdateListsClick(object sender, RoutedEventArgs e)
    {
        UpdateListsButton.IsEnabled = false;
        UpdateListsCard.Description = "Downloading…";
        UpdateListsCard.SetWarning(false);
        var refresh = await _shield.RefreshAsync(force: true);
        UpdateListsButton.IsEnabled = true;
        UpdateListsCard.Description = refresh.Summary;
        UpdateListsCard.SetWarning(refresh.Failed.Count > 0);
        App.Debug("update lists: " + refresh.Summary);
        ShowLists();
        ShowRules();
    }

    /// For the debug walk through every panel (MainWindowPanelCheck.cs).
    internal void CheckUpdateLists() => OnUpdateListsClick(UpdateListsButton, new RoutedEventArgs());

    void ShowRules()
    {
        var stats = _shield.Rules.Stats;
        RulesText.Text = _shield.IsBuilding
            ? "Reading lists…"
            : $"{stats.NetworkRules:N0} blocking rules, {stats.CosmeticRules:N0} hiding rules, " +
              $"{stats.ScriptletRules:N0} scriptlets and {stats.CleaningRules:N0} rules that take tracking out of addresses in use. " +
              $"{stats.Unsupported:N0} use features this blocker doesn't have yet and are skipped.";
    }

    void ShowOffSites()
    {
        OffSitesPanel.Children.Clear();
        var sites = _state.Settings.BlockerOffSites.OrderBy(s => s).ToList();
        if (sites.Count == 0)
        {
            OffSitesPanel.Children.Add(new TextBlock
            {
                Text = "None. To turn the blocker off for one site, use the shield in the address bar.",
                Style = (Style)Resources["SectionLead"],
            });
            return;
        }
        foreach (var site in sites)
        {
            var on = new Button { Content = "Block here again" };
            on.Click += (_, _) =>
            {
                _state.Settings.BlockerOffSites.Remove(site);
                Changed();
                ShowOffSites();
            };
            OffSitesPanel.Children.Add(new SettingCard { Glyph = "", Header = site, Content = on, MinHeight = 52 });
        }
    }

    // ------------------------------------------------------------ data

    void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        _state.History.Clear();
        ClearHistoryFlyout.Hide();
    }

    async void OnClearDataClick(object sender, RoutedEventArgs e)
    {
        ClearDataFlyout.Hide();
        await _pages.ClearBrowsingDataAsync();
    }

    void OnCloseClick(object sender, RoutedEventArgs e) => Dismissed?.Invoke();


    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.F && KeyCapture.IsDown(VirtualKey.Control))
        {
            SearchBox.Focus(FocusState.Keyboard);
            e.Handled = true;
            return;
        }
        if (e.Key != VirtualKey.Escape) return;
        // Esc empties the search first, then closes.
        if (SearchBox.Text.Length > 0) SearchBox.Text = "";
        else Dismissed?.Invoke();
        e.Handled = true;
    }
}
