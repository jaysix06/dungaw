using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Tabs;

namespace Dungaw;

/// What comes and goes over the window: Ctrl+K, history, bookmarks, settings and
/// the rest. Each is made the first time it's opened and kept from then on. Made
/// with the window, they took a good part of every launch (the welcome alone, seen
/// once, builds six screens of cards) and their memory for as long as Dungaw ran.
public sealed partial class MainWindow
{
    Switcher? _switcher;
    Switcher SwitcherPanel => _switcher ??= MadePanel(new Switcher(), panel =>
    {
        panel.Chosen += tab => { CloseOverlays(); _tabs.Select(tab); };
        panel.Dismissed += CloseOverlays;
    });

    HistoryPanel? _historyPanel;
    HistoryPanel HistoryView => _historyPanel ??= MadePanel(new HistoryPanel { History = _state.History }, panel =>
    {
        panel.OpenRequested += OpenFromPanel;
        panel.OpenInBackgroundRequested += OpenInBackground;
        panel.Dismissed += CloseOverlays;
    });

    BookmarksPanel? _bookmarksPanel;
    BookmarksPanel BookmarksView => _bookmarksPanel ??= MadePanel(new BookmarksPanel(), panel =>
    {
        panel.OpenRequested += OpenFromPanel;
        panel.Dismissed += CloseOverlays;
        panel.ImportRequested += ShowImportMenu;
    });

    DownloadsPanel? _downloadsPanel;
    DownloadsPanel DownloadsView => _downloadsPanel ??= MadePanel(new DownloadsPanel(), panel =>
    {
        panel.Dismissed += CloseOverlays;
        // A download that can't resume starts again; the page in front stays put.
        panel.RestartRequested += url => { if (CurrentCore() is { } core) core.Navigate(url); };
    });

    HiddenPanel? _hiddenPanel;
    HiddenPanel HiddenView => _hiddenPanel ??= MadePanel(new HiddenPanel(), panel =>
    {
        panel.Dismissed += CloseOverlays;
        panel.HideMoreRequested += () => Run(TogglePicker());
        panel.Unhidden += () => { if (WebTab() is { } t) _pages.ApplyHidden(t); };
    });

    SettingsPanel? _settingsPanel;
    SettingsPanel SettingsView => _settingsPanel ??= MadePanel(new SettingsPanel(), panel =>
    {
        panel.Initialize(_state, _shield, _pages, _updater);
        panel.RestartToUpdateRequested += RestartToUpdate;
        panel.RestartRequested += Restart;
        panel.Dismissed += CloseOverlays;
        panel.AppearanceChanged += ApplyAppearance;
        panel.GlassChanged += ApplyBackdrop;
        panel.WallChanged += UpdateWall;
        panel.WindowHandle = () => WinRT.Interop.WindowNative.GetWindowHandle(this);
        panel.PageSize = () => new Windows.Foundation.Size(PageFrame.ActualWidth, PageFrame.ActualHeight);
        panel.ShortcutsChanged += () => { SetUpShortcuts(); Run(_pages.RefreshShortcutsAsync()); };
        panel.WelcomeRequested += OpenWelcome;
        panel.ImportBookmarksRequested += ShowImportMenu;
        panel.WhatsNewRequested += () =>
        {
            CloseOverlays();
            WhatsNewView.Open(ReleaseNotes.UpTo(WhatsNewPanel.Bundled, AppInfo.Version), null, afterUpdate: false);
        };
    });

    /// Download using Dungaw: the file and where it goes, before it starts.
    DownloadAskPanel? _downloadAsk;
    DownloadAskPanel DownloadAskView => _downloadAsk ??= MadeCard(new DownloadAskPanel(), 25, SetUpDownloadAskCard);

    /// The welcome, over everything, on the first launch, when it has something new
    /// (Settings.WelcomeNow), and from Settings › About.
    WelcomePanel? _welcome;
    WelcomePanel WelcomeView => _welcome ??= MadeCard(new WelcomePanel(), 30, panel =>
    {
        panel.Initialize(_state, _shield);
        panel.AppearanceChanged += ApplyAppearance;
        panel.GlassChanged += ApplyBackdrop;
        panel.WallChanged += UpdateWall;
        panel.AddBitwarden = AddBitwardenAsync;
        panel.HasBitwarden = HasBitwardenAsync;
        panel.ImportBookmarks = path => KeepBookmarksAsync(() => Store.BookmarkImport.FromFile(path));
        panel.PickBookmarksFile = PickBookmarksFileAsync;
        panel.Finished += () =>
        {
            Canvas.SetZIndex(WindowButtons, 0);
            MarkVersionSeen();
            UpdateWall();
            FocusPageOrAddress();
            ShowUpdateBanner();
            TellWhatWasLost();
        };
        panel.WhatsNewRequested += () =>
        {
            CloseOverlays();
            WhatsNewView.Open(_notesAfterWelcome, null, afterUpdate: true);
            ShowUpdateBanner();
        };
    });

    /// What's new, on the first launch after an update (and from Settings › About).
    WhatsNewPanel? _whatsNew;
    WhatsNewPanel WhatsNewView => _whatsNew ??= MadeCard(new WhatsNewPanel(), 30, panel =>
    {
        panel.AllReleasesRequested += () =>
        {
            if (!_space.IsLocked) _tabs.Add(new Tab(Updates.Updater.ReleasesUrl + "/releases"));
        };
        panel.Finished += () =>
        {
            MarkVersionSeen();
            FocusPageOrAddress();
            ShowUpdateBanner();
            TellWhatWasLost();
        };
    });

    /// The welcome or What's new is up, and has the keyboard to itself.
    bool WelcomeUp => _welcome is { Visibility: Visibility.Visible } || _whatsNew is { Visibility: Visibility.Visible };

    void FocusPageOrAddress()
    {
        if (_tabs.Selected is { Url.Length: 0 }) FocusAddress();
        else if (_tabs.Selected is { } tab) _pages.Focus(tab);
    }

    /// The panels made so far, each a solid card in the window over the scrim.
    readonly List<FrameworkElement> _panels = [];

    /// A panel in the window itself, over the scrim (added after it), as a card is.
    T MadePanel<T>(T panel, Action<T> setUp) where T : UserControl
    {
        panel.Visibility = Visibility.Collapsed;
        OverWindow(panel);
        setUp(panel);
        Root.Children.Add(panel);
        _panels.Add(panel);
        return panel;
    }

    /// A card in the window itself, over everything else in it.
    T MadeCard<T>(T card, int zIndex, Action<T> setUp) where T : UserControl
    {
        card.Visibility = Visibility.Collapsed;
        OverWindow(card);
        Canvas.SetZIndex(card, zIndex);
        setUp(card);
        Root.Children.Add(card);
        return card;
    }

    static void OverWindow(FrameworkElement e)
    {
        Grid.SetColumnSpan(e, 2);
        Grid.SetRowSpan(e, 2);
    }
}
