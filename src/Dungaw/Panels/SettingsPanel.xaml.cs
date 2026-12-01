using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Dungaw.Address;
using Dungaw.Shield;
using Dungaw.Store;
using Dungaw.Tabs;
using Windows.System;

namespace Dungaw;

/// Ctrl+,: the few things worth choosing.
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
        Look.Selection.BoldSelected(SectionList);
    }

    public void Initialize(AppState state, ShieldService shield, Pages pages, Updates.Updater updater)
    {
        _state = state;
        _shield = shield;
        _pages = pages;
        _updater = updater;
        EngineBox.ItemsSource = Omnibox.Engines;
        _shield.Updated += () => { if (Visibility == Visibility.Visible) ShowRules(); };
        _updater.Changed += ShowUpdate;
        ShowUpdate();
        AboutText.Text =
            $"{AppInfo.Name} {_updater.CurrentVersion}. " +
            "Pages are drawn by Microsoft Edge's engine (WebView2), already part of Windows. " +
            "History, tabs and settings are small files in " + AppInfo.DataFolder + ". " +
            "Nothing is sent anywhere except the pages you open, their icons, the daily filter-list " +
            "download and the daily check for a new version. There is no account, no telemetry and no server.";
    }

    void ShowUpdate()
    {
        var u = _updater;
        UpdateText.Text = u.State switch
        {
            Updates.UpdateState.NotInstalled =>
                $"Version {u.CurrentVersion}, run from a build folder. Installed copies update themselves.",
            Updates.UpdateState.Checking => "Looking for a newer version…",
            Updates.UpdateState.Downloading => $"Downloading the new version… {u.Progress}%",
            Updates.UpdateState.Ready =>
                $"Version {u.ReadyVersion} is ready. It takes over the next time you open {AppInfo.Name}, or restart now.",
            Updates.UpdateState.Failed => $"Couldn't check for updates ({u.Error}). It will try again later.",
            _ => _state.Settings.LastUpdateCheck is { } t
                ? $"Version {u.CurrentVersion} is the newest. Last checked {Ago(t)}."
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

    void OnCheckUpdatesClick(object sender, RoutedEventArgs e) => _ = _updater.CheckAsync(manual: true);
    void OnRestartUpdateClick(object sender, RoutedEventArgs e) => RestartToUpdateRequested?.Invoke();

    public void Open()
    {
        _loading = true;
        var s = _state.Settings;
        EngineBox.SelectedItem = Omnibox.EngineById(s.SearchEngine);
        ThemeChoice.SelectedIndex = (int)s.Theme;
        TabsOnTopToggle.IsOn = s.TabsOnTop;
        OpenLook();
        SleepBox.SelectedIndex = Array.IndexOf(SleepChoices, s.SleepAfterMinutes) is var i and >= 0 ? i : 2;
        BlockerToggle.IsOn = s.BlockerOn;
        ShowLists();
        ShowOffSites();
        ShowRules();
        OpenWall();
        OpenShortcuts();
        _loading = false;
        Visibility = Visibility.Visible;
        // Back to the section you were last in.
        var section = SectionList.Items.OfType<ListViewItem>().FirstOrDefault(i => (string)i.Tag == _section)
            ?? (ListViewItem)SectionList.Items[0];
        SectionList.SelectedItem = section;
        ShowSection(_section);
        DispatcherQueue.TryEnqueue(() => section.Focus(FocusState.Programmatic));
    }

    void Changed()
    {
        if (!_loading) _state.SettingsChanged();
    }

    void OnEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || EngineBox.SelectedItem is not SearchEngine engine) return;
        _state.Settings.SearchEngine = engine.Id;
        Changed();
    }

    void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeChoice.SelectedIndex < 0) return;
        _state.Settings.Theme = (Theme)ThemeChoice.SelectedIndex;
        Changed();
        AppearanceChanged?.Invoke();
    }

    static readonly int[] SleepChoices = [0, 15, 30, 60, 120];

    void OnSleepChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SleepBox.SelectedIndex < 0) return;
        _state.Settings.SleepAfterMinutes = SleepChoices[SleepBox.SelectedIndex];
        Changed();
    }

    void OnTabsOnTopToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _state.Settings.TabsOnTop = TabsOnTopToggle.IsOn;
        Changed();
        AppearanceChanged?.Invoke();
    }

    // ------------------------------------------------------------ window

    // ------------------------------------------------------------ sections

    string _section = "General";

    void OnSectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SectionList.SelectedItem is ListViewItem { Tag: string tag }) ShowSection(tag);
    }

    void ShowSection(string tag)
    {
        bool changed = tag != _section;
        _section = tag;
        GeneralSection.Visibility = tag == "General" ? Visibility.Visible : Visibility.Collapsed;
        AppearanceSection.Visibility = tag == "Appearance" ? Visibility.Visible : Visibility.Collapsed;
        WindowSection.Visibility = tag == "Window" ? Visibility.Visible : Visibility.Collapsed;
        WallSection.Visibility = tag == "Wall" ? Visibility.Visible : Visibility.Collapsed;
        ShortcutsSection.Visibility = tag == "Shortcuts" ? Visibility.Visible : Visibility.Collapsed;
        PrivacySection.Visibility = tag == "Privacy" ? Visibility.Visible : Visibility.Collapsed;
        AboutSection.Visibility = tag == "About" ? Visibility.Visible : Visibility.Collapsed;
        if (changed)
            foreach (var section in new UIElement[] { GeneralSection, AppearanceSection, WindowSection, WallSection, ShortcutsSection, PrivacySection, AboutSection })
                if (section.Visibility == Visibility.Visible) _ = Look.Motion.FadeUp(section, 0, 8, 260);
        SectionTitle.Text = tag switch
        {
            "Appearance" => "Appearance",
            "Window" => "Window and glass",
            "Wall" => "Blank tab",
            "Shortcuts" => "Shortcuts",
            "Privacy" => "Privacy and blocking",
            "About" => "About and updates",
            _ => "General",
        };
        SectionScroller.ChangeView(null, 0, null, disableAnimation: true);
    }

    // ------------------------------------------------------------ window and glass

    void OpenLook()
    {
        var look = _state.Settings.Look;
        GroundChoice.SelectedItem = GroundChoice.Items.OfType<GridViewItem>().FirstOrDefault(i => (string)i.Tag == look.GroundNow);
        GlassClearSlider.Value = look.GlassClear;
        GlassGrainSlider.Value = look.GlassGrain;
        ShowGroundParts();
        PageCardToggle.IsOn = look.PageCard;
        RoomyTabsToggle.IsOn = look.RoomyTabs;
        CompactTabBarToggle.IsOn = look.CompactTabBar;
        NavButtonsToggle.IsOn = look.NavButtons;
        SidebarAtEdgeToggle.IsOn = look.SidebarAtEdge;
        LoadingLineToggle.IsOn = look.LoadingLine;
        FoldToIconsToggle.IsOn = look.FoldToIcons;
        ButtonsAtTopToggle.IsOn = look.ButtonsAtTop;
        NowPlayingToggleSwitch.IsOn = look.NowPlaying;
        LettersToggle.IsOn = look.Letters;
        AddressAbovePageToggle.IsOn = look.AddressAbovePage;
        MinimalAddressToggle.IsOn = look.MinimalAddress;
        AddressWidthSlider.Value = look.AddressWidth;
        DarkenPagesToggle.IsOn = look.DarkenPages;
        FadeScrollbarsToggle.IsOn = look.FadeScrollbars;
        BookmarksBarToggle.IsOn = look.BookmarksBar;
        BookmarksIconsToggle.IsOn = look.BookmarksBarIconsOnly;
        BookmarksNewTabToggle.IsOn = look.BookmarksBarNewTabOnly;
        BookmarksIconsToggle.IsEnabled = BookmarksNewTabToggle.IsEnabled = look.BookmarksBar;
    }

    void OnGroundChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || GroundChoice.SelectedItem is not GridViewItem { Tag: string ground }) return;
        _state.Settings.Look.Ground = ground;
        _state.Settings.Look.Glass = false;
        ShowGroundParts();
        Changed();
        GlassChanged?.Invoke();
    }

    void ShowGroundParts()
    {
        var look = _state.Settings.Look;
        GlassOptions.Visibility = look.IsGlass ? Visibility.Visible : Visibility.Collapsed;
        GroundText.Text = look.GroundNow switch
        {
            "solid" => "An opaque colour, the mode's own with a touch of the space's.",
            "frosted" => "What is behind the window, blurred, as through frosted glass. If Windows' transparency effects are off (Settings › Personalization › Colors) or battery saver is on, Windows shows it as a plain colour.",
            "clear" => "What is behind the window, as it is, with only the space's colour over it. Transparency sets how much.",
            _ => "Windows' Mica: a soft tint of your wallpaper. Nothing behind the window shows.",
        };
    }

    void OnGlassSliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_loading || _state is null) return;
        _state.Settings.Look.GlassClear = GlassClearSlider.Value;
        _state.Settings.Look.GlassGrain = GlassGrainSlider.Value;
        Changed();
        GlassChanged?.Invoke();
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
        look.FoldToIcons = FoldToIconsToggle.IsOn;
        look.ButtonsAtTop = ButtonsAtTopToggle.IsOn;
        look.NowPlaying = NowPlayingToggleSwitch.IsOn;
        look.Letters = LettersToggle.IsOn;
        look.AddressAbovePage = AddressAbovePageToggle.IsOn;
        look.MinimalAddress = MinimalAddressToggle.IsOn;
        look.DarkenPages = DarkenPagesToggle.IsOn;
        look.FadeScrollbars = FadeScrollbarsToggle.IsOn;
        look.BookmarksBar = BookmarksBarToggle.IsOn;
        look.BookmarksBarIconsOnly = BookmarksIconsToggle.IsOn;
        look.BookmarksBarNewTabOnly = BookmarksNewTabToggle.IsOn;
        BookmarksIconsToggle.IsEnabled = BookmarksNewTabToggle.IsEnabled = look.BookmarksBar;
        Changed();
        AppearanceChanged?.Invoke();
    }

    // ------------------------------------------------------------ blocker

    void OnBlockerToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _state.Settings.BlockerOn = BlockerToggle.IsOn;
        Changed();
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
        var box = new CheckBox
        {
            IsChecked = on,
            IsEnabled = !removable,
            Content = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = list.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 380 },
                    new TextBlock
                    {
                        Text = updated is { } u ? "Updated " + Ago(u) : "Not downloaded yet",
                        FontSize = 11,
                        Foreground = Look.Palette.Brush("MutedTextBrush"),
                    },
                },
            },
        };
        box.Click += (_, _) => SetListEnabled(list, box.IsChecked == true);
        if (!removable) return box;

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(box);
        var remove = new Button { Content = "Remove", VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(remove, 1);
        remove.Click += (_, _) =>
        {
            _state.Settings.CustomListUrls.Remove(list.Url);
            Changed();
            ShowLists();
            _ = _shield.RebuildAsync();
        };
        row.Children.Add(remove);
        return row;
    }

    static string Ago(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span.TotalMinutes < 2) return "just now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} minutes ago";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} hour{((int)span.TotalHours == 1 ? "" : "s")} ago";
        return $"{(int)span.TotalDays} day{((int)span.TotalDays == 1 ? "" : "s")} ago";
    }

    void SetListEnabled(FilterListInfo list, bool on)
    {
        var ids = _state.Settings.EnabledLists
            ?? FilterLists.Known.Where(l => l.OnByDefault).Select(l => l.Id).ToList();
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

    void OnAddListClick(object sender, RoutedEventArgs e)
    {
        var url = CustomListBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            RulesText.Text = "A list's address starts with https://";
            return;
        }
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
        RulesText.Text = "Downloading…";
        await _shield.RefreshAsync(force: true);
        UpdateListsButton.IsEnabled = true;
        ShowLists();
        ShowRules();
    }

    void ShowRules()
    {
        var stats = _shield.Rules.Stats;
        RulesText.Text = _shield.IsBuilding
            ? "Reading lists…"
            : $"{stats.NetworkRules:N0} blocking rules and {stats.CosmeticRules:N0} hiding rules in use. " +
              $"{stats.Unsupported:N0} rules use features this blocker doesn't have yet and are skipped.";
    }

    void ShowOffSites()
    {
        OffSitesPanel.Children.Clear();
        var sites = _state.Settings.BlockerOffSites.OrderBy(s => s).ToList();
        if (sites.Count == 0)
        {
            OffSitesPanel.Children.Add(new TextBlock
            {
                Text = "None. Turn it off for a site with the shield in the address field.",
                FontSize = 12,
                Foreground = Look.Palette.Brush("MutedTextBrush"),
            });
            return;
        }
        foreach (var site in sites)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = site, VerticalAlignment = VerticalAlignment.Center });
            var on = new Button { Content = "Block here again" };
            Grid.SetColumn(on, 1);
            on.Click += (_, _) =>
            {
                _state.Settings.BlockerOffSites.Remove(site);
                Changed();
                ShowOffSites();
            };
            row.Children.Add(on);
            OffSitesPanel.Children.Add(row);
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
        if (e.Key != VirtualKey.Escape) return;
        Dismissed?.Invoke();
        e.Handled = true;
    }
}
