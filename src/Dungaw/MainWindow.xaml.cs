using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Dungaw.Address;
using Dungaw.Shield;
using Dungaw.Store;
using Dungaw.Tabs;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;

namespace Dungaw;

/// The one window: tabs down the side (or across the top), the one field, the page.
public sealed partial class MainWindow : Window
{
    readonly AppState _state;
    readonly ShieldService _shield;
    readonly TabList _tabs = new();
    readonly Pages _pages;
    readonly Updates.Updater _updater;
    bool _syncingSelection;
    bool _foldedBeforeAddress;
    Tab? _shownTab;

    public MainWindow(IReadOnlyList<string> startUrls)
    {
        InitializeComponent();
        Title = AppInfo.Name;
        _state = new AppState(DispatcherQueue);
        _shield = new ShieldService(_state, DispatcherQueue);
        _pages = new Pages(PageHost, _state, _shield);
        _updater = new Updates.Updater(_state, DispatcherQueue);
        _state.CaptureSession = CaptureSession;

        SetUpWindow();
        SetUpTabs();
        SetUpShortcuts();
        SetUpPanels();
        ApplyTheme();
        ApplyLayout();

        // Tabs come back once the window exists, so focus has somewhere to go.
        Root.Loaded += (_, _) => RestoreSession(startUrls);
        _ = _shield.StartAsync();
        _shield.Updated += UpdateShield;
        _updater.Changed += () =>
            UpdateDot.Visibility = _updater.State == Updates.UpdateState.Ready ? Visibility.Visible : Visibility.Collapsed;
        _updater.Start();

        Closed += (_, _) => SaveEverything();
    }

    void SaveEverything()
    {
        SaveWindowPlacement();
        _state.SessionChanged();
        _state.Flush();
    }

    /// Settings' "Restart to update": save, then let the updater close and reopen us.
    void RestartToUpdate()
    {
        SaveEverything();
        _updater.RestartToUpdate();
    }

    // ================================================================ window

    void SetUpWindow()
    {
        SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        SetTitleBar(TitleStrip);
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Dungaw.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        Root.ActualThemeChanged += (_, _) => UpdateCaptionColors();

        if (_state.Settings.Window is { } w && w.Width > 200 && w.Height > 200 && IsOnScreen(w))
        {
            AppWindow.MoveAndResize(new RectInt32(w.X, w.Y, w.Width, w.Height));
            if (w.Maximized && AppWindow.Presenter is OverlappedPresenter p) p.Maximize();
        }
        else
        {
            AppWindow.Resize(new SizeInt32(1280, 840));
        }
    }

    static bool IsOnScreen(WindowPlacement w)
    {
        var area = DisplayArea.GetFromRect(new RectInt32(w.X, w.Y, w.Width, w.Height), DisplayAreaFallback.None);
        return area is not null;
    }

    void SaveWindowPlacement()
    {
        if (AppWindow.Presenter is not OverlappedPresenter p) return;
        bool maximized = p.State == OverlappedPresenterState.Maximized;
        var placement = _state.Settings.Window ?? new WindowPlacement();
        placement.Maximized = maximized;
        if (p.State == OverlappedPresenterState.Restored)
        {
            placement.X = AppWindow.Position.X;
            placement.Y = AppWindow.Position.Y;
            placement.Width = AppWindow.Size.Width;
            placement.Height = AppWindow.Size.Height;
        }
        _state.Settings.Window = placement;
        _state.SettingsChanged();
    }

    void UpdateCaptionColors()
    {
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        var bar = AppWindow.TitleBar;
        bar.ButtonForegroundColor = dark ? Colors.White : Colors.Black;
        bar.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x14, 0, 0, 0);
        bar.ButtonHoverForegroundColor = bar.ButtonForegroundColor;
        bar.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x24, 0, 0, 0);
        bar.ButtonInactiveForegroundColor = dark ? Windows.UI.Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x80, 0, 0, 0);
    }

    void ApplyTheme()
    {
        Root.RequestedTheme = _state.Settings.Theme switch
        {
            Theme.Light => ElementTheme.Light,
            Theme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        _pages.ApplyTheme();
        UpdateCaptionColors();
    }

    /// Tabs down the side or across the top, and whether the side is folded away.
    void ApplyLayout()
    {
        bool top = _state.Settings.TabsOnTop;
        bool folded = _state.Settings.SidebarFolded && !top;

        MoveAddressField(top ? TopAddressSlot : SideAddressSlot);
        MoveNavButtons(top ? TopNavSlot : NavButtons);

        TopBar.Visibility = top ? Visibility.Visible : Visibility.Collapsed;
        Sidebar.Visibility = top || folded ? Visibility.Collapsed : Visibility.Visible;
        SidebarColumn.Width = top || folded ? new GridLength(0) : new GridLength(_state.Settings.SidebarWidth);
        TitleStrip.Visibility = top ? Visibility.Collapsed : Visibility.Visible;
        PageFrame.Margin = top ? new Thickness(8, 4, 8, 8) : folded ? new Thickness(8, 0, 8, 8) : new Thickness(0, 0, 8, 8);
        SetTitleBar(top ? TopDragArea : TitleStrip);

        TopTabsView.ItemsSource = top ? _tabs.Normal : null;
        TopPinnedView.ItemsSource = top ? _tabs.Pinned : null;
        TabsView.ItemsSource = top ? null : _tabs.Normal;
        PinnedView.ItemsSource = top ? null : _tabs.Pinned;
        SyncSelection();
        // The field moved: show the start of the address again, unless you're typing in it.
        if (FindChild<TextBox>(AddressBox) is { } inner && !ReferenceEquals(FocusedElement(), inner))
            DispatcherQueue.TryEnqueue(() => inner.Select(0, 0));
    }

    // Parent isn't reliable before the window has loaded, so the two places each
    // control can live are checked by name.
    void MoveAddressField(Border slot)
    {
        if (slot.Child == AddressField) return;
        var other = slot == TopAddressSlot ? SideAddressSlot : TopAddressSlot;
        if (other.Child == AddressField) other.Child = null;
        slot.Child = AddressField;
    }

    void MoveNavButtons(Panel slot)
    {
        var other = slot == TopNavSlot ? (Panel)NavButtons : TopNavSlot;
        foreach (var b in new[] { BackButton, ForwardButton, ReloadButton })
        {
            if (slot.Children.Contains(b)) continue;
            other.Children.Remove(b);
            slot.Children.Add(b);
        }
    }

    ListViewBase TabsList => _state.Settings.TabsOnTop ? TopTabsView : TabsView;

    // ================================================================ tabs

    void SetUpTabs()
    {
        _tabs.SelectedChanged += OnSelectedTabChanged;
        _tabs.Closed += tab => _pages.Remove(tab);
        _tabs.Changed += () => _state.SessionChanged();
        _pages.Command += (_, id) => Run(id);
        _pages.OpenPopupTab = (opener, select) =>
            _tabs.Add(new Tab("", "", false, opener.IsPrivate, opener.ProfileName), after: opener, select: select);
        _pages.FullScreenChanged += SetFullScreen;
        _pages.HidePicked += OnHidePicked;
        _pages.ReaderPrefsChanged += prefs => { _state.Settings.Reader = prefs; _state.SettingsChanged(); };
    }

    void RestoreSession(IReadOnlyList<string> startUrls)
    {
        foreach (var saved in _state.Session.Tabs)
        {
            if (string.IsNullOrEmpty(saved.Url)) continue;
            var tab = new Tab(saved.Url, saved.Title, saved.Pinned)
            {
                Icon = IconCache.Load(Domains.HostOf(saved.Url)),
            };
            _tabs.Add(tab, select: false);
        }
        foreach (var url in startUrls) _tabs.Add(new Tab(url));

        if (startUrls.Count == 0 && _tabs.Count > 0)
            _tabs.SelectIndex(_state.Session.SelectedIndex);
        if (_tabs.Count == 0) NewTab();
    }

    SessionState CaptureSession()
    {
        var all = _tabs.All.Where(t => !t.IsPrivate && t.Url.Length > 0).ToList();
        return new SessionState
        {
            Tabs = all.Select(t => new SavedTab { Url = t.Url, Title = t.Title, Pinned = t.IsPinned }).ToList(),
            SelectedIndex = _tabs.Selected is { } s ? Math.Max(0, all.IndexOf(s)) : 0,
        };
    }

    void OnSelectedTabChanged(Tab? tab)
    {
        if (_shownTab is not null) _shownTab.PropertyChanged -= OnShownTabChanged;
        _shownTab = tab;
        if (tab is not null) tab.PropertyChanged += OnShownTabChanged;

        SyncSelection();
        UpdateChrome();
        if (tab is not null && tab.Url.Length == 0)
        {
            Run(_pages.ShowAsync(tab));
            FocusAddress();
            return;
        }
        Run(ShowAndFocus(tab));
    }

    /// The page gets the keyboard once it's showing (it may still be opening),
    /// unless you started typing in the field or a text box meanwhile.
    async Task ShowAndFocus(Tab? tab)
    {
        bool typing = _addressEdited || (FocusedElement() is TextBox box && !IsInAddressBox(box));
        await _pages.ShowAsync(tab);
        if (tab is not null && tab == _tabs.Selected && !typing && !_addressEdited) _pages.Focus(tab);
    }

    /// True between a keystroke in the address field and submitting or leaving it.
    bool _addressEdited;

    void OnShownTabChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => UpdateChrome();

    /// Everything outside the page that follows the tab in front.
    void UpdateChrome()
    {
        var tab = _tabs.Selected;
        PageTitleText.Text = tab?.Title ?? "";
        BackButton.IsEnabled = tab?.CanGoBack == true;
        ForwardButton.IsEnabled = tab?.CanGoForward == true;
        LoadingBar.Visibility = tab?.IsLoading == true ? Visibility.Visible : Visibility.Collapsed;
        ReloadButton.Content = tab?.IsLoading == true ? "" : ""; // stop : reload
        if (FocusedElement() is not TextBox box || !IsInAddressBox(box))
        {
            AddressBox.Text = tab is null || tab.Url.Length == 0 ? "" : Omnibox.Display(tab.Url);
            // Show the start of a long address (the site), not its end.
            if (FindChild<TextBox>(AddressBox) is { } inner) inner.Select(0, 0);
        }
        UpdateShield();
        UpdateStar();
    }

    bool IsInAddressBox(DependencyObject element)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e))
            if (e == AddressBox) return true;
        return false;
    }

    void SyncSelection()
    {
        _syncingSelection = true;
        var tab = _tabs.Selected;
        TabsList.SelectedItem = tab is not null && !tab.IsPinned ? tab : null;
        _syncingSelection = false;
        if (tab is not null && !tab.IsPinned) TabsList.ScrollIntoView(tab);
    }

    void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection) return;
        if (((ListViewBase)sender).SelectedItem is Tab tab) _tabs.Select(tab);
        else SyncSelection();
    }

    void OnTabItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Tab tab) _tabs.Select(tab);
    }

    void OnTabPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        // A middle click closes, as in other browsers.
        if (e.GetCurrentPoint(null).Properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonReleased
            && (sender as FrameworkElement)?.DataContext is Tab tab)
        {
            _tabs.Close(tab);
            e.Handled = true;
        }
    }

    void OnTabsReordered(ListViewBase sender, DragItemsCompletedEventArgs args) => _tabs.Reordered();

    static Tab? TabOf(object sender) => (sender as FrameworkElement)?.DataContext as Tab;

    void OnCloseTabClick(object sender, RoutedEventArgs e) { if (TabOf(sender) is { } t) CloseTab(t); }
    void OnPinClick(object sender, RoutedEventArgs e) { if (TabOf(sender) is { } t) _tabs.SetPinned(t, true); }
    void OnUnpinClick(object sender, RoutedEventArgs e) { if (TabOf(sender) is { } t) { _tabs.SetPinned(t, false); SyncSelection(); } }
    void OnDuplicateClick(object sender, RoutedEventArgs e) { if (TabOf(sender) is { } t) Duplicate(t); }
    void OnCopyAddressClick(object sender, RoutedEventArgs e) { if (TabOf(sender) is { } t) CopyAddress(t); }

    void NewTab(bool isPrivate = false)
    {
        // An empty tab that's still empty is reused rather than stacked.
        if (!isPrivate && _tabs.Normal.LastOrDefault() is { Url.Length: 0, IsPrivate: false } empty)
        {
            _tabs.Select(empty);
            FocusAddress();
            return;
        }
        _tabs.Add(new Tab("", isPrivate: isPrivate));
        FocusAddress();
    }

    void CloseTab(Tab tab)
    {
        // Ctrl+W on a pinned tab unpins it first, so a pin is never lost by accident.
        if (tab.IsPinned) { _tabs.SetPinned(tab, false); SyncSelection(); return; }
        _tabs.Close(tab);
        if (_tabs.Count == 0) NewTab();
    }

    void Duplicate(Tab tab)
    {
        if (tab.Url.Length == 0) return;
        _tabs.Add(new Tab(tab.Url, tab.Title, false, tab.IsPrivate) { Icon = tab.Icon }, after: tab);
    }

    static void CopyAddress(Tab tab)
    {
        if (tab.Url.Length == 0) return;
        var package = new DataPackage();
        package.SetText(tab.Url);
        Clipboard.SetContent(package);
    }

    /// Addresses handed over by a second launch of the app.
    internal void OpenFromElsewhere(IReadOnlyList<string> urls)
    {
        foreach (var url in urls) _tabs.Add(new Tab(url));
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
    }

    void SetFullScreen(bool on)
    {
        AppWindow.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        if (on)
        {
            Sidebar.Visibility = TopBar.Visibility = TitleStrip.Visibility = Visibility.Collapsed;
            SidebarColumn.Width = new GridLength(0);
            PageFrame.Margin = new Thickness(0);
            PageFrame.BorderThickness = new Thickness(0);
            PageFrame.CornerRadius = new CornerRadius(0);
        }
        else
        {
            PageFrame.BorderThickness = new Thickness(1);
            PageFrame.CornerRadius = (CornerRadius)Application.Current.Resources["PageCorner"];
            ApplyLayout();
        }
    }

    // ================================================================ the one field

    void FocusAddress()
    {
        if (_state.Settings.SidebarFolded && !_state.Settings.TabsOnTop)
        {
            // Folded away: the side comes back while you type, and folds again after.
            _foldedBeforeAddress = true;
            _state.Settings.SidebarFolded = false;
            ApplyLayout();
        }
        DispatcherQueue.TryEnqueue(() =>
        {
            AddressBox.Focus(FocusState.Programmatic);
            SelectAllInAddress();
        });
    }

    void SelectAllInAddress()
    {
        if (FindChild<TextBox>(AddressBox) is { } box) box.SelectAll();
    }

    void OnAddressGotFocus(object sender, RoutedEventArgs e)
    {
        AddressField.Background = (Brush)Application.Current.Resources["FieldFocusedBrush"];
        SelectAllInAddress();
    }

    void OnAddressLostFocus(object sender, RoutedEventArgs e)
    {
        AddressField.Background = (Brush)Application.Current.Resources["FieldBrush"];
        _addressEdited = false;
        RefoldIfNeeded();
    }

    void RefoldIfNeeded()
    {
        if (!_foldedBeforeAddress) return;
        _foldedBeforeAddress = false;
        _state.Settings.SidebarFolded = true;
        DispatcherQueue.TryEnqueue(ApplyLayout);
    }

    void OnAddressTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        // The field still shows the page's own address: nothing typed, nothing to suggest.
        var current = _tabs.Selected;
        if (current is not null && current.Url.Length > 0 && sender.Text == Omnibox.Display(current.Url))
        {
            sender.IsSuggestionListOpen = false;
            return;
        }
        _addressEdited = true;
        // Suggestions come from your own bookmarks and history only; nothing typed
        // leaves the computer. Bookmarks first, then history without repeats.
        var marked = _state.Bookmarks.Suggest(sender.Text);
        var seen = marked.Select(s => Bookmarks.Normalize(s.Url)).ToHashSet();
        var suggestions = marked
            .Concat(_state.History.Suggest(sender.Text, DateTime.UtcNow).Where(s => !seen.Contains(Bookmarks.Normalize(s.Url))))
            .Take(7).ToList();
        sender.ItemsSource = suggestions.Count > 0 ? suggestions : null;
        sender.IsSuggestionListOpen = suggestions.Count > 0;
    }

    void OnAddressSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var url = args.ChosenSuggestion is Suggestion s
            ? s.Url
            : Omnibox.Resolve(args.QueryText, Omnibox.EngineById(_state.Settings.SearchEngine));
        if (url is null) return;
        sender.IsSuggestionListOpen = false;
        _addressEdited = false;
        var tab = _tabs.Selected ?? _tabs.Add(new Tab(""));
        Run(Go(tab, url));
    }

    async Task Go(Tab tab, string url)
    {
        AddressBox.Text = Omnibox.Display(url);
        await _pages.NavigateAsync(tab, url);
        _pages.Focus(tab);
    }

    void OnAddressKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        if (AddressBox.IsSuggestionListOpen) { AddressBox.IsSuggestionListOpen = false; e.Handled = true; return; }
        var tab = _tabs.Selected;
        AddressBox.Text = tab is null || tab.Url.Length == 0 ? "" : Omnibox.Display(tab.Url);
        if (tab is not null) _pages.Focus(tab);
        e.Handled = true;
    }

    // ================================================================ navigation buttons

    void OnBackClick(object sender, RoutedEventArgs e) => CurrentCore()?.GoBack();
    void OnForwardClick(object sender, RoutedEventArgs e) => CurrentCore()?.GoForward();

    void OnReloadClick(object sender, RoutedEventArgs e)
    {
        var core = CurrentCore();
        if (core is null) return;
        if (_tabs.Selected?.IsLoading == true) core.Stop(); else core.Reload();
    }

    Microsoft.Web.WebView2.Core.CoreWebView2? CurrentCore() =>
        _tabs.Selected is { } t ? _pages.CoreOf(t) : null;

    void OnNewTabClick(object sender, RoutedEventArgs e) => NewTab();
    void OnHistoryClick(object sender, RoutedEventArgs e) => OpenHistory();
    void OnSettingsClick(object sender, RoutedEventArgs e) => OpenSettings();

    // ================================================================ blocker

    void UpdateShield()
    {
        var tab = _tabs.Selected;
        bool web = tab is not null && tab.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        ShieldButton.Visibility = web ? Visibility.Visible : Visibility.Collapsed;
        if (!web) return;
        bool off = _shield.IsOffFor(tab!.Url);
        ShieldIcon.Opacity = off ? 0.35 : 1;
        BlockedCountText.Text = !off && tab.BlockedCount > 0 ? tab.BlockedCount.ToString() : "";
    }

    void OnShieldFlyoutOpening(object sender, object e)
    {
        var tab = _tabs.Selected;
        if (tab is null) return;
        var site = Domains.Site(Domains.HostOf(tab.Url));
        ShieldSiteText.Text = site;
        ShieldSiteToggle.IsEnabled = _state.Settings.BlockerOn;
        ShieldSiteToggle.IsOn = !_shield.IsOffFor(tab.Url);
        ShieldDetailText.Text = !_state.Settings.BlockerOn
            ? "The blocker is off everywhere. Turn it on in Settings."
            : _shield.IsOffFor(tab.Url)
                ? "Nothing is blocked or hidden on this site."
                : $"{tab.BlockedCount} request{(tab.BlockedCount == 1 ? "" : "s")} blocked on this page. "
                  + "If the site looks broken, turn this off; it reloads.";
    }

    void OnShieldSiteToggled(object sender, RoutedEventArgs e)
    {
        var tab = _tabs.Selected;
        if (tab is null || !_state.Settings.BlockerOn) return;
        bool wantOn = ShieldSiteToggle.IsOn;
        if (wantOn == !_shield.IsOffFor(tab.Url)) return;
        _shield.SetOffFor(tab.Url, !wantOn);
        Run(ReloadWithNewRules(tab));
        OnShieldFlyoutOpening(sender, e);
        UpdateShield();
    }

    // ================================================================ shortcuts

    /// The window's shortcuts, from the command table (and any changed in Settings).
    /// Pages get the same table through their bridge script (Pages.BridgeScript).
    void SetUpShortcuts()
    {
        Root.KeyboardAccelerators.Clear();
        foreach (var (command, keys) in Commands.CommandTable.Bindings(_state.Settings.Shortcuts))
        {
            var mods = VirtualKeyModifiers.None;
            if (keys.Ctrl) mods |= VirtualKeyModifiers.Control;
            if (keys.Shift) mods |= VirtualKeyModifiers.Shift;
            if (keys.Alt) mods |= VirtualKeyModifiers.Menu;
            var accelerator = new KeyboardAccelerator { Key = (VirtualKey)keys.VirtualKey, Modifiers = mods };
            var id = command.Id;
            bool typingKeys = command.TypingKeys;
            accelerator.Invoked += (_, e) =>
            {
                // Ctrl+Shift+V in a text field pastes plain text there; leave it be.
                if (typingKeys && FocusedElement() is TextBox) return;
                e.Handled = true;
                Run(id);
            };
            Root.KeyboardAccelerators.Add(accelerator);
        }
    }

    /// Every shortcut, from the window or from a page, ends up here.
    void Run(string id)
    {
        var tab = _tabs.Selected;
        switch (id)
        {
            case "address": FocusAddress(); break;
            case "switcher": OpenSwitcher(); break;
            case "newtab": CloseOverlays(); NewTab(); break;
            case "private": CloseOverlays(); NewTab(isPrivate: true); break;
            case "close": if (tab is not null) CloseTab(tab); break;
            case "reopen": _tabs.ReopenClosed(); break;
            case "next": _tabs.SelectNext(1); break;
            case "previous": _tabs.SelectNext(-1); break;
            case "history": OpenHistory(); break;
            case "settings": OpenSettings(); break;
            case "copyurl": if (tab is not null) CopyAddress(tab); break;
            case "duplicate": if (tab is not null) Duplicate(tab); break;
            case "layout":
                _state.Settings.TabsOnTop = !_state.Settings.TabsOnTop;
                _state.SettingsChanged();
                ApplyLayout();
                break;
            case "fold":
                if (_state.Settings.TabsOnTop) break;
                _foldedBeforeAddress = false;
                _state.Settings.SidebarFolded = !_state.Settings.SidebarFolded;
                _state.SettingsChanged();
                ApplyLayout();
                break;
            case "reload": OnReloadClick(this, new RoutedEventArgs()); break;
            case "reloadorigin": if (tab is not null) Run(_pages.ReloadFromOriginAsync(tab)); break;
            case "back": CurrentCore()?.GoBack(); break;
            case "forward": CurrentCore()?.GoForward(); break;
            case "pasteandgo": Run(PasteAndGo()); break;
            case "hide": Run(TogglePicker()); break;
            case "hidden": OpenHidden(); break;
            case "reader": Run(ToggleReader()); break;
            case "pip": Run(TogglePictureInPicture()); break;
            case "bookmark": ToggleBookmark(); break;
            case "bookmarks": OpenBookmarks(); break;
            case "downloads": OpenDownloads(); break;
            default:
                if (id.StartsWith("tab", StringComparison.Ordinal) && int.TryParse(id[3..], out var n))
                {
                    // Ctrl+9 is always the last tab, as in other browsers.
                    if (n == 9) _tabs.SelectLast(); else _tabs.SelectIndex(n - 1);
                }
                break;
        }
    }

    // ================================================================ page tools

    /// The tab in front, if it shows a web page (the tools need one).
    Tab? WebTab() =>
        _tabs.Selected is { } t && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && t.HasView ? t : null;

    async Task TogglePicker()
    {
        CloseOverlays();
        if (WebTab() is not { } tab) { ShowNotice("Open a page first, then pick what to hide."); return; }
        _pages.Focus(tab);
        var result = await _pages.TogglePickerAsync(tab);
        if (result.StartsWith("error", StringComparison.Ordinal)) ShowNotice("Couldn't start picking here (" + result + ").");
    }

    /// The site's rules changed: rebuild its page script first, then reload, so the
    /// reload can't pick up the old one.
    async Task ReloadWithNewRules(Tab tab)
    {
        await _pages.RefreshPageScriptAsync(tab);
        _pages.CoreOf(tab)?.Reload();
    }

    void OnHidePicked(Tab tab, string selector)
    {
        var host = Domains.HostOf(tab.PageUrl);
        if (!_state.Hidden.Add(host, selector, DateTime.UtcNow)) return;
        _pages.ApplyHidden(tab);
        ShowNotice($"Hidden on {HiddenElements.Key(host)}, now and next time. Ctrl+Shift+U to undo.");
    }

    void OpenHidden()
    {
        if (WebTab() is not { } tab) { ShowNotice("Open a page to see what's hidden on it."); return; }
        CloseOverlays();
        Scrim.Visibility = Visibility.Visible;
        HiddenView.Open(_state.Hidden, Domains.HostOf(tab.PageUrl));
    }

    async Task ToggleReader()
    {
        CloseOverlays();
        if (WebTab() is not { } tab) return;
        var result = await _pages.ToggleReaderAsync(tab, _state.Settings.Reader);
        if (result == "none") ShowNotice("There's no article on this page to read.");
        else if (result.StartsWith("error", StringComparison.Ordinal) || result.Length == 0)
            ShowNotice("Reading mode couldn't start on this page (" + (result.Length == 0 ? "no result" : result) + ").");
        _pages.Focus(tab);
    }

    async Task TogglePictureInPicture()
    {
        if (WebTab() is not { } tab) return;
        var result = await _pages.TogglePictureInPictureAsync(tab);
        if (result == "none")
            ShowNotice("No video on this page to float. (A video inside an embedded player can't be floated yet.)");
        else if (result.StartsWith("failed", StringComparison.Ordinal))
            ShowNotice("This video can't be floated.");
    }

    async Task PasteAndGo()
    {
        var content = Clipboard.GetContent();
        if (!content.Contains(StandardDataFormats.Text)) return;
        var text = (await content.GetTextAsync()).Trim();
        var url = Omnibox.Resolve(text, Omnibox.EngineById(_state.Settings.SearchEngine));
        if (url is null) return;
        CloseOverlays();
        var tab = _tabs.Selected ?? _tabs.Add(new Tab(""));
        await Go(tab, url);
    }

    // ================================================================ bookmarks and downloads

    void ToggleBookmark()
    {
        if (WebTab() is not { } tab) return;
        bool added = _state.Bookmarks.Toggle(tab.Url, tab.Title, DateTime.UtcNow);
        ShowNotice(added ? "Bookmarked. Ctrl+Shift+O lists your bookmarks." : "Bookmark removed.");
    }

    void UpdateStar()
    {
        var tab = _tabs.Selected;
        bool web = tab is not null && tab.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        StarButton.Visibility = web ? Visibility.Visible : Visibility.Collapsed;
        if (!web) return;
        bool marked = _state.Bookmarks.Find(tab!.Url) is not null;
        StarButton.Content = marked ? "" : ""; // filled : outline star
        StarButton.Foreground = marked
            ? (Brush)Application.Current.Resources["ShieldBrush"]
            : (Brush)Application.Current.Resources["MutedTextBrush"];
        ToolTipService.SetToolTip(StarButton, marked ? "Remove bookmark (Ctrl+D)" : "Bookmark this page (Ctrl+D)");
    }

    void OnStarClick(object sender, RoutedEventArgs e) => ToggleBookmark();
    void OnBookmarksClick(object sender, RoutedEventArgs e) => OpenBookmarks();
    void OnDownloadsClick(object sender, RoutedEventArgs e) => OpenDownloads();

    void OpenBookmarks()
    {
        CloseOverlays();
        Scrim.Visibility = Visibility.Visible;
        BookmarksView.Open(_state.Bookmarks);
    }

    void OpenDownloads()
    {
        CloseOverlays();
        Scrim.Visibility = Visibility.Visible;
        DownloadsView.Open(_pages.Downloads);
    }

    void UpdateDownloadRing()
    {
        bool busy = _pages.Downloads.ActiveCount > 0;
        DownloadRing.IsActive = busy;
        DownloadRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    /// Opens an address from a panel: in the empty tab in front, else a new tab.
    void OpenFromPanel(string url)
    {
        CloseOverlays();
        var tab = _tabs.Selected is { Url.Length: 0 } empty ? empty : _tabs.Add(new Tab(url));
        Run(Go(tab, url));
    }

    Microsoft.UI.Dispatching.DispatcherQueueTimer? _noticeTimer;

    void ShowNotice(string text)
    {
        NoticeText.Text = text;
        Notice.Visibility = Visibility.Visible;
        _noticeTimer ??= CreateNoticeTimer();
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    Microsoft.UI.Dispatching.DispatcherQueueTimer CreateNoticeTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(4);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => Notice.Visibility = Visibility.Collapsed;
        return timer;
    }

    // ================================================================ overlays

    void SetUpPanels()
    {
        SwitcherPanel.Chosen += tab => { CloseOverlays(); _tabs.Select(tab); };
        SwitcherPanel.Dismissed += CloseOverlays;

        HistoryView.History = _state.History;
        HistoryView.OpenRequested += url =>
        {
            CloseOverlays();
            var tab = _tabs.Selected is { Url.Length: 0 } empty ? empty : _tabs.Add(new Tab(url));
            Run(Go(tab, url));
        };
        HistoryView.Dismissed += CloseOverlays;

        BookmarksView.OpenRequested += OpenFromPanel;
        BookmarksView.Dismissed += CloseOverlays;
        _state.Bookmarks.Changed += UpdateStar;

        DownloadsView.Dismissed += CloseOverlays;
        // A download that can't resume starts again; the page in front stays put.
        DownloadsView.RestartRequested += url => { if (CurrentCore() is { } core) core.Navigate(url); };
        _pages.Downloads.Load();
        _pages.DownloadOnlyTab += tab =>
        {
            if (tab.IsPinned || _tabs.Count <= 1) return;
            DispatcherQueue.TryEnqueue(() => _tabs.Close(tab));
        };
        _pages.Downloads.ActivityChanged += UpdateDownloadRing;
        _pages.Downloads.Finished += item => ShowNotice($"Downloaded {item.FileName}. Ctrl+J to see downloads.");

        HiddenView.Dismissed += CloseOverlays;
        HiddenView.HideMoreRequested += () => Run(TogglePicker());
        HiddenView.Unhidden += () => { if (WebTab() is { } t) _pages.ApplyHidden(t); };

        SettingsView.Initialize(_state, _shield, _pages, _updater);
        SettingsView.RestartToUpdateRequested += RestartToUpdate;
        SettingsView.Dismissed += CloseOverlays;
        SettingsView.AppearanceChanged += () => { ApplyTheme(); ApplyLayout(); };
    }

    void OpenSwitcher()
    {
        CloseOverlays();
        Scrim.Visibility = Visibility.Visible;
        SwitcherPanel.Open(_tabs.All.ToList(), _tabs.Selected);
    }

    void OpenHistory()
    {
        CloseOverlays();
        Scrim.Visibility = Visibility.Visible;
        HistoryView.Open();
    }

    void OpenSettings()
    {
        CloseOverlays();
        Scrim.Visibility = Visibility.Visible;
        SettingsView.Open();
    }

    void CloseOverlays()
    {
        bool wasOpen = Scrim.Visibility == Visibility.Visible;
        Scrim.Visibility = SwitcherPanel.Visibility = HistoryView.Visibility = SettingsView.Visibility
            = HiddenView.Visibility = BookmarksView.Visibility = DownloadsView.Visibility = Visibility.Collapsed;
        if (wasOpen && _tabs.Selected is { } tab && tab.Url.Length > 0) _pages.Focus(tab);
    }

    void OnScrimTapped(object sender, TappedRoutedEventArgs e) => CloseOverlays();

    // ================================================================ helpers

    /// Lets work finish in the background, writing down anything that goes wrong.
    static async void Run(Task task)
    {
        try { await task; }
        catch (Exception e) { App.WriteCrash(e); }
    }

    object? FocusedElement() => Root.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) : null;

    static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (FindChild<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
