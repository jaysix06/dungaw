using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Dungaw.Address;
using Dungaw.Look;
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

    public MainWindow(LaunchArgs launch)
    {
        StallWatch.Mark("before xaml");
        InitializeComponent();
        StallWatch.Mark("xaml");
        AddressBox.RegisterPropertyChangedCallback(AutoSuggestBox.IsSuggestionListOpenProperty, OnSuggestionListOpenChanged);
        // The field above the page is placed by the window's middle: the window
        // changing width moves it even when the strip it sits in keeps its own
        // (back from full screen, the strip is the width it was before).
        Root.SizeChanged += (_, _) => SizeTitleAddress();
        SetUpAddressGlow();
        SetUpAddressMenu();
        Look.GlassLook.Dress(ShieldFlyout);
        if (MoreButton.Flyout is { } more) Look.GlassLook.Dress(more);
        Title = AppInfo.Name;
        StallWatch.Mark("menus");
        _state = new AppState(DispatcherQueue);
        StallWatch.Mark("state");
        // Before anything goes online: pages and Dungaw's own requests go the same way.
        var connection = ConnectionNow.StartAsync(_state.Settings.Connection);
        _shield = new ShieldService(_state, DispatcherQueue);
        // Before any page view starts the engine, which loads the extensions.
        ExtensionManager.PrepareInstalled();
        _pages = new Pages(PageHost, _state, _shield) { ScreenColour = ScreenColourAt, Connection = connection };
        _pages.Covered += covered => { _pageCovered = covered; ShowCardSurface(); };
        _updater = new Updates.Updater(_state, DispatcherQueue);
        _state.CaptureSession = CaptureSession;

        StallWatch.Mark("services");
        SetUpWindow();
        StallWatch.Mark("window");
        SetUpTabs();
        SetUpSwiper();
        SetUpSpaceDrag();
        SetUpTopBar();
        SetUpPopupWindows();
        SetUpMotion();
        SetUpShortcuts();
        StallWatch.Mark("small parts");
        SetUpPanels();
        StallWatch.Mark("panels");
        ApplyTheme();
        StallWatch.Mark("theme");
        ApplyLayout();
        StallWatch.Mark("layout");

        // Tabs come back once the window exists, so focus has somewhere to go.
        Root.Loaded += (_, _) =>
        {
            StallWatch.Mark("loaded");
            RestoreSession(launch);
            StallWatch.Mark("session");
            // DUNGAW_WELCOME shows it on any launch, for whoever is working on it.
            if (_state.Settings.WelcomeDue || Environment.GetEnvironmentVariable("DUNGAW_WELCOME") is { Length: > 0 })
                OpenWelcome(atLaunch: true);
            else
                ShowWhatsNewIfUpdated();
        };
        _ = _shield.StartAsync();
        _shield.Updated += UpdateShield;
        SetUpUpdates();
        StallWatch.Mark("shield, updates");

        Closed += (_, _) =>
        {
            if (!_restarting) SaveEverything();
            LogRecorder.Stop("ended: Dungaw closed");
            // The close button can be in the side at the edge, so closing is often the
            // pointer leaving it: it isn't to slide away in a window that is gone.
            _awayTurn++;
            App.WindowGone = true;
            // A Dungaw started from now on opens for itself, rather than handing over to this one.
            Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().UnregisterKey();
        };
        // Told once it starts, so a tester knows it runs on with Settings closed.
        LogRecorder.Changed += () => DispatcherQueue.TryEnqueue(() =>
            ShowNotice(LogRecorder.Recording ? "Recording a log. Stop it in Settings › Advanced." : "Log recorded. Show file is in Settings › Advanced."));
    }

    bool _restarting;

    /// Settings › Connection's "Restart Dungaw": save, start a new Dungaw that waits
    /// for this one's page engine to finish closing, then close.
    void Restart()
    {
        if (Environment.ProcessPath is not { } exe) return;
        SaveEverything();
        _restarting = true;
        var start = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
        if (_pages.EngineProcessId is { } engine) start.Environment[ConnectionNow.WaitForEngineVariable] = engine.ToString();
        // So the new one doesn't hand itself to this one, which is on its way out.
        Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().UnregisterKey();
        System.Diagnostics.Process.Start(start);
        Close();
    }

    void SaveEverything()
    {
        // Dungaw's own downloads pause and are saved, to carry on next time.
        _pages.Downloads.Shutdown();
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
        ApplyBackdrop();
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        SetTitleBar(TitleStrip);
        SetUpWindowButtons();
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Dungaw.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        Root.ActualThemeChanged += (_, _) =>
        {
            Palette.Theme = Root.ActualTheme;
            UpdateCaptionColors(); UpdateWall(); ApplyBackdrop(); StyleAddressField(); UpdateStar(); UpdateZoomChip();
        };
        TabsView.ContainerContentChanging += (list, args) => StyleTabRow(list, args.ItemContainer as ListViewItem);
        PageFrame.SizeChanged += (_, _) => { UpdateWallSoon(); RoundFrameParts(); };

        if (_state.Settings.Window is { } w && w.Width > 200 && w.Height > 200 && IsOnScreen(w))
        {
            var area = DisplayArea.GetFromRect(new RectInt32(w.X, w.Y, w.Width, w.Height), DisplayAreaFallback.Nearest).WorkArea;
            int width = Math.Min(w.Width, area.Width), height = Math.Min(w.Height, area.Height);
            int x = Math.Clamp(w.X, area.X, area.X + area.Width - width), y = Math.Clamp(w.Y, area.Y, area.Y + area.Height - height);
            AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
            if (w.Maximized && AppWindow.Presenter is OverlappedPresenter p) p.Maximize();
        }
        else
        {
            // No bigger than the screen it opens on (a small laptop's, at a large scale).
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            AppWindow.Resize(new SizeInt32(Math.Min(1280, area.Width - 40), Math.Min(840, area.Height - 40)));
        }
        if (AppWindow.Presenter is OverlappedPresenter overlapped)
        {
            // Room for the side and a page beside it.
            double scale = DpiScale();
            overlapped.PreferredMinimumWidth = (int)(560 * scale);
            overlapped.PreferredMinimumHeight = (int)(400 * scale);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);

    double DpiScale()
    {
        try { return GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0; }
        catch (Exception) { return 1; }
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

    /// Light or dark, the layout or the ground changed in Settings or the welcome.
    void ApplyAppearance()
    {
        ApplyTheme();
        ApplyLayout();
        ApplyBackdrop();
    }

    void UpdateCaptionColors()
    {
        // The same colours as the tabs: text, the soft fill under the pointer, quieter when inactive.
        var theme = ChromeTheme;
        var bar = AppWindow.TitleBar;
        bar.ButtonForegroundColor = Palette.ColorOf("TextBrush", theme);
        bar.ButtonHoverBackgroundColor = Palette.ColorOf("ListViewItemBackgroundSelected", theme);
        bar.ButtonHoverForegroundColor = bar.ButtonForegroundColor;
        bar.ButtonPressedBackgroundColor = Palette.ColorOf("ListViewItemBackgroundSelectedPressed", theme);
        bar.ButtonInactiveForegroundColor = Palette.ColorOf("MutedTextBrush", theme);
    }

    void ApplyTheme()
    {
        Root.RequestedTheme = _state.Settings.Theme switch
        {
            Theme.Light => ElementTheme.Light,
            Theme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        Palette.Theme = Root.ActualTheme;
        _pages.ApplyTheme();
        UpdateCaptionColors();
    }

    /// Tabs down the side or across the top, and whether the side is folded away.
    void ApplyLayout()
    {
        bool top = _state.Settings.TabsOnTop;
        bool folded = _state.Settings.SidebarFolded && !top;

        PlaceAddressField();
        // Folded away or a strip of icons, the side would take them along: they stay
        // at the window's top left instead.
        bool keepNav = folded && !top;
        MoveNavButtons(top ? TopNavSlot : keepNav ? FoldedNavButtons : NavButtons);
        FoldedNavSlot.Visibility = keepNav ? Visibility.Visible : Visibility.Collapsed;

        TopBar.Visibility = top ? Visibility.Visible : Visibility.Collapsed;
        Sidebar.Visibility = top || folded ? Visibility.Collapsed : Visibility.Visible;
        SidebarColumn.Width = top || folded ? new GridLength(0) : new GridLength(_state.Settings.SidebarWidth);
        TitleStrip.Visibility = top ? Visibility.Collapsed : Visibility.Visible;
        // Up top the window drags by the tab strip (short of its tabs and +).
        SetTitleBar(top ? TopStrip : TitleStrip);
        MoveTools(top);
        if (top) FitTopBarSoon();

        TopTabsView.ItemsSource = top ? _tabs.Normal : null;
        TopPinnedView.ItemsSource = top ? _tabs.Pinned : null;
        TabsView.ItemsSource = top ? null : _tabs.Normal;
        PinnedView.ItemsSource = top ? null : _tabs.Pinned;
        ApplyLook(top, folded);
        SyncSelection();
        // After layout: the field's room above the page, out of the drag area.
        DispatcherQueue.TryEnqueue(SizeTitleAddress);
        // The field moved: show the start of the address again (only the site, if
        // Settings says so), unless you're typing in it.
        if (!_addressEdited && !AddressHasKeyboard) ShowTabAddress();
        if (VisualTree.FindChild<TextBox>(AddressBox) is { } inner && !ReferenceEquals(FocusedElement(), inner))
            DispatcherQueue.TryEnqueue(() => inner.Select(0, 0));
    }

    // Parent isn't reliable before the window has loaded, so the places the
    // field can live are checked by name.
    void MoveAddressField(Border slot)
    {
        if (slot.Child == AddressField) return;
        foreach (var other in new[] { SideAddressSlot, TopAddressSlot, CenterAddressSlot, TitleAddressSlot, CommandAddressSlot })
            if (other != slot && other.Child == AddressField) other.Child = null;
        slot.Child = AddressField;
    }

    enum AddressPlace { None, Side, Top, Title, Center, Command }

    AddressPlace _addressPlace;

    /// The field big, in the page's middle: a blank tab's, or Ctrl+L's command panel.
    bool AddressBig => _addressPlace is AddressPlace.Center or AddressPlace.Command;

    /// With tabs down the side, the field sits above the page (Settings › Appearance).
    bool AddressAbovePage => LookNow.AddressAbovePage && !_state.Settings.TabsOnTop;

    /// The one field's place: the middle of the page on a blank tab (bigger, as the
    /// page's only thing), else above the page, the top bar or the side.
    void PlaceAddressField()
    {
        bool blank = _tabs.Selected is { Url.Length: 0, IsSplit: false };
        var place = blank ? AddressPlace.Center
            : _commandOpen ? AddressPlace.Command
            : _state.Settings.TabsOnTop ? AddressPlace.Top
            : AddressAbovePage ? AddressPlace.Title
            : AddressPlace.Side;
        var slot = place switch
        {
            AddressPlace.Center => CenterAddressSlot,
            AddressPlace.Top => TopAddressSlot,
            AddressPlace.Title => TitleAddressSlot,
            AddressPlace.Command => CommandAddressSlot,
            _ => SideAddressSlot,
        };
        PageTitleText.Visibility = AddressAbovePage ? Visibility.Collapsed : Visibility.Visible;
        if (slot.Child == AddressField && place == _addressPlace) return;
        bool hadFocus = FocusedElement() is TextBox box && IsInAddressBox(box);
        // Never pulled away from under your typing: it moves once you're done.
        if (hadFocus && _addressEdited) return;
        // Another tab, a page, came to the front: the keyboard goes to its page, not
        // along with the field. Nor does it follow the field home from Ctrl+L's panel.
        bool carry = hadFocus && !(_tabSwitched && !blank) && _addressPlace != AddressPlace.Command;
        _movingAddress = carry;
        // Off to Ctrl+L's panel: its home keeps its room (an empty field), so nothing
        // beside it moves up into the gap; given back once the field is home.
        if (place == AddressPlace.Command && _addressPlace != AddressPlace.Command) HoldAddressHome();
        CrashWatch.Step("address field to " + place);
        MoveAddressField(slot);
        _addressPlace = place;
        if (place != AddressPlace.Command) ReleaseAddressHome();
        CenterAddressHome.Visibility = place == AddressPlace.Center ? Visibility.Visible : Visibility.Collapsed;
        TitleAddressSlot.Visibility = place == AddressPlace.Title || _heldAddressHome == TitleAddressSlot
            ? Visibility.Visible : Visibility.Collapsed;
        // This one has a height of its own, so left empty it would still have its glow.
        TopAddressSlot.Visibility = place == AddressPlace.Top || _heldAddressHome == TopAddressSlot
            ? Visibility.Visible : Visibility.Collapsed;
        if (place == AddressPlace.Center) _ = Motion.FadeUp(CenterAddressHome, 0, 10, 360);
        StyleAddressField();
        SizeTitleAddress();
        if (carry) DispatcherQueue.TryEnqueue(() =>
        {
            _movingAddress = false;
            AddressBox.Focus(FocusState.Programmatic);
        });
        else if (hadFocus) DispatcherQueue.TryEnqueue(() =>
        {
            // Taken out of the window with the keyboard in it, it may not hear it leave.
            StyleAddressField();
            if (!AddressHasKeyboard) AddressLeft();
        });
    }

    /// True while the field moves to another place with the keyboard in it: the
    /// moment it's out of the window isn't you leaving it.
    bool _movingAddress;

    /// The field's look for where it is, whether it has the keyboard, and the mode.
    void StyleAddressField()
    {
        bool center = AddressBig, title = _addressPlace == AddressPlace.Title;
        bool focused = FocusedElement() is TextBox box && IsInAddressBox(box);
        var theme = center ? Root.ActualTheme : ChromeTheme;
        bool up = title || _addressPlace == AddressPlace.Top;
        _addressFocused = focused;
        AddressField.Height = center ? 52 : title ? 28 : double.NaN;
        AddressField.CornerRadius = new CornerRadius(center ? 14 : 8);
        AddressField.Padding = new Thickness(center ? 8 : 0, 0, center ? 6 : 0, 0);
        // A soft outline while it has the keyboard, never a box inside a box.
        AddressField.BorderBrush = focused ? Palette.Brush("FieldFocusBorderBrush", theme)
            : center ? Palette.Brush("PanelBorderBrush", theme)
            : Palette.Brush("FieldEdgeBrush", theme);
        AddressField.Background = Palette.Brush(center ? "PanelBrush" : focused ? "FieldFocusedBrush" : "FieldBrush", theme);
        GroundBigField();
        if (up) StandOut(theme, focused);
        foreach (var glow in _addressGlows) glow.Paint();
        AddressBox.FontSize = center ? 17 : title ? 13 : 14;
        AddressBox.VerticalAlignment = center || title ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        AddressBox.PlaceholderText = center ? "Search or type an address" : "Address or search";
        AlignAddressText();
    }

    /// The big field at rest is on the Mica behind its place; on its way there or home
    /// (Fly) it has the panels' solid colour, as it always has on a solid window.
    void GroundBigField()
    {
        bool still = !_takingOff && _flight is null;
        Look.Mica.Paint(CenterMica, Root.ActualTheme, on: still && _addressPlace == AddressPlace.Center);
        Look.Mica.Paint(CommandMica, Root.ActualTheme, on: still && _addressPlace == AddressPlace.Command);
        if (AddressBig) AddressField.Background = still && Look.GlassLook.Mica ? Palette.Transparent : Palette.Brush("PanelBrush", Root.ActualTheme);
    }

    bool _addressFocused;
    Look.GlassShadow.Shade[] _addressGlows = [];

    /// Up top (above the page, or in the tab bar) the field stands out from the
    /// bar: a lighter fill, an edge that catches the light, and a soft glow round
    /// it (Look.GlassShadow), all a little stronger while you type.
    void StandOut(ElementTheme theme, bool focused)
    {
        bool dark = theme == ElementTheme.Dark;
        AddressField.Background = new SolidColorBrush(Look.GlassLook.Colour(Wall.Glass.BarField(Look.GlassLook.Kind, dark, focused)));
        var (top, bottom) = Wall.Glass.BarFieldEdge(dark, focused);
        AddressField.BorderBrush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(0, 1),
            GradientStops =
            {
                new GradientStop { Color = Look.GlassLook.Colour(top), Offset = 0 },
                new GradientStop { Color = Look.GlassLook.Colour(bottom), Offset = 1 },
            },
        };
    }

    /// The glows behind the field's two places up top, made once.
    void SetUpAddressGlow()
    {
        float Corner() => (float)AddressField.CornerRadius.TopLeft;
        (uint, double, double) Look(bool dark) => Wall.Glass.BarGlow(dark, _addressFocused);
        _addressGlows = [Dungaw.Look.GlassShadow.Under(TitleAddressSlot, Look, Corner), Dungaw.Look.GlassShadow.Under(TopAddressSlot, Look, Corner)];
    }

    /// Only the site, in the field's middle, while it's at rest (Settings' minimal
    /// address); the whole address from its start once it has the keyboard.
    void AlignAddressText()
    {
        if (VisualTree.FindChild<TextBox>(AddressBox) is not { } inner) return;
        bool middle = LookNow.MinimalAddress && !AddressHasKeyboard && !AddressBig;
        inner.TextAlignment = middle ? TextAlignment.Center : TextAlignment.Left;
        // In the middle of the whole field, not just of the text box: the star and the
        // shield take room on its right, so as much is left free on its left (and the
        // box's own uneven padding evened out).
        // An address is no prose: no red squiggles under it.
        inner.IsSpellCheckEnabled = false;
        double left = 0;
        if (middle)
        {
            // Measured where it can be: the text's area moved over until it's as far from
            // the field's left edge as from its right (only its left edge moves with the margin).
            if (VisualTree.FindChild<ScrollViewer>(inner) is { ActualWidth: > 0 } area && AddressField.ActualWidth > 0)
            {
                var at = area.TransformToVisual(AddressField)
                    .TransformBounds(new Windows.Foundation.Rect(0, 0, area.ActualWidth, area.ActualHeight));
                left = Math.Max(0, AddressBox.Margin.Left + AddressField.ActualWidth - at.Right - at.Left);
            }
            else
            {
                double buttons = AddressField.ColumnDefinitions[1].ActualWidth;
                left = Math.Max(0, buttons + inner.Padding.Right - inner.Padding.Left);
            }
        }
        // Never so far that the text has no room left: a narrow field with wide buttons
        // (a private tab's label) would otherwise chase its own size until XAML gives up.
        double buttonsWidth = AddressField.ColumnDefinitions[1].ActualWidth;
        left = Math.Min(left, Math.Max(0, AddressField.ActualWidth - 2 * buttonsWidth - 80));
        if (Math.Abs(AddressBox.Margin.Left - left) > 0.5) AddressBox.Margin = new Thickness(left, 0, 0, 0);
        // In a narrow field a private tab shows only the lock.
        var label = AddressField.ActualWidth is > 0 and < 380 ? Visibility.Collapsed : Visibility.Visible;
        if (PrivateChipLabel.Visibility != label) PrivateChipLabel.Visibility = label;
    }

    /// The star comes and goes and the shield's count grows: the site stays in the middle.
    void OnAddressBoxSizeChanged(object sender, SizeChangedEventArgs e) => AlignAddressText();

    /// Above the page the field is as wide as Settings says, in the middle of the
    /// whole window (not just of the page beside the sidebar), short of the window's
    /// buttons on the right and the sidebar on the left. Where the window is too
    /// narrow for that, it sits in the middle of the strip above the page instead.
    void SizeTitleAddress()
    {
        const double SideGap = 12;
        // Short of Windows' own buttons on the right (Windows style; Mac style's are at the left).
        double CaptionRoom = MacWindowButtons ? SideGap
            : Math.Max(AppWindow.TitleBar.RightInset / (Root.XamlRoot?.RasterizationScale ?? 1), 138) + SideGap;
        double wanted = Math.Clamp(LookNow.AddressWidth, 200, 800);
        double window = Root.ActualWidth, stripWidth = TitleStrip.ActualWidth;
        double left = stripWidth > 0 && window > 0
            ? TitleStrip.TransformToVisual(Root).TransformPoint(new Windows.Foundation.Point(0, 0)).X : 0;
        double right = left + stripWidth;

        // Half the field either side of the window's middle, clear of the side and the caption buttons.
        double halfRoom = Math.Min(window / 2 - left - SideGap, right - window / 2 - CaptionRoom);
        if (halfRoom * 2 >= 200)
        {
            // Centred in the strip, offset so the middle lands on the window's: a strip
            // that starts at x = left needs (left + right - window) more margin on the right.
            double shift = left + right - window;
            TitleAddressSlot.Margin = new Thickness(Math.Max(0, -shift), 0, Math.Max(0, shift), 0);
            TitleAddressSlot.Width = Math.Min(wanted, halfRoom * 2);
        }
        else
        {
            double room = stripWidth - 2 * CaptionRoom;
            TitleAddressSlot.Margin = new Thickness(0);
            TitleAddressSlot.Width = Math.Max(160, room > 0 ? Math.Min(wanted, room) : wanted);
        }
        // The glow follows the field even when it only moved (the side folded).
        foreach (var glow in _addressGlows) glow.FitAfterLayout();
        UpdateTitleDragRegion();
    }

    void OnTitleStripSizeChanged(object sender, SizeChangedEventArgs e) => SizeTitleAddress();
    void OnTitleAddressSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTitleDragRegion();

    InputNonClientPointerSource? _nonClient;

    /// The strip above the page is where the window is dragged from; the field in
    /// it, and back, forward and reload while the side is folded, take clicks instead.
    void UpdateTitleDragRegion()
    {
        if (Root.XamlRoot is not { } xamlRoot) return;
        var source = _nonClient ??= InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        double scale = xamlRoot.RasterizationScale;
        var rects = new List<RectInt32>();
        void Add(FrameworkElement e)
        {
            if (e.ActualWidth <= 0 || e.ActualHeight <= 0) return;
            var bounds = e.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
            rects.Add(new RectInt32((int)Math.Floor(bounds.X * scale), (int)Math.Floor(bounds.Y * scale),
                (int)Math.Ceiling(bounds.Width * scale), (int)Math.Ceiling(bounds.Height * scale)));
        }
        if (_addressPlace == AddressPlace.Title && TitleStrip.Visibility == Visibility.Visible) Add(TitleAddressSlot);
        if (FoldedNavSlot.Visibility == Visibility.Visible && FoldedNavButtons.Children.Count > 0) Add(FoldedNavButtons);
        if (WindowButtons.Visibility == Visibility.Visible) Add(WindowButtons);
        if (TopBar.Visibility == Visibility.Visible)
        {
            // The tabs and + take clicks; the rest of the strip drags the window.
            if (_tabs.Pinned.Count > 0) Add(TopPinnedView);
            if (_tabs.Normal.Count > 0) Add(TopTabsView);
            Add(TopNewTabButton);
        }
        if (rects.Count == 0) source.ClearRegionRects(NonClientRegionKind.Passthrough);
        else source.SetRegionRects(NonClientRegionKind.Passthrough, [.. rects]);
    }

    void MoveNavButtons(Panel slot)
    {
        foreach (var b in new[] { BackButton, ForwardButton, ReloadButton })
        {
            if (slot.Children.Contains(b)) continue;
            foreach (var other in new Panel[] { NavButtons, TopNavSlot, FoldedNavButtons })
                other.Children.Remove(b);
            slot.Children.Add(b);
        }
        DispatcherQueue.TryEnqueue(UpdateTitleDragRegion);
    }

    void OnFoldedNavSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTitleDragRegion();

    ListViewBase TabsList => _state.Settings.TabsOnTop ? TopTabsView : TabsView;

    // ================================================================ tabs

    void SetUpTabs()
    {
        _tabs.SelectedChanged += OnSelectedTabChanged;
        _tabs.Closed += tab =>
        {
            _pages.Remove(tab);
            if (tab == _goToTab) HideGoToTab();
        };
        _tabs.Changed += () => _state.SessionChanged();
        _pages.Command += (_, id) => Run(id);
        _pages.TypedAhead += OnTypedAhead;
        Root.CharacterReceived += OnCharacterBeforeAddress;
        // A link opened in a new tab stays behind the page you're on, with a button to go
        // to it; a pop-up window (a sign-in, say) comes to the front.
        _pages.OpenPopupTab = (opener, select) =>
        {
            // Not into a locked space's hidden column.
            if (_space.IsLocked && _spaces.FirstOrDefault(s => !s.IsLocked) is { } open) SwitchSpace(open);
            var tab = new Tab("", "", false, opener.IsPrivate, opener.ProfileName);
            return select ? _tabs.Add(tab, after: opener) : AddInBackground(tab, opener);
        };
        _pages.OpenLinkRequested += (opener, url, isPrivate) =>
        {
            // Into a private tab of its own, or beside the page with the opener's profile.
            var tab = isPrivate ? new Tab(url, "", false, isPrivate: true)
                : new Tab(url, "", false, opener.IsPrivate, opener.ProfileName);
            tab.Icon = isPrivate || opener.IsPrivate ? null : IconCache.Load(Domains.HostOf(url));
            AddInBackground(tab, opener);
        };
        _pages.ShareQrRequested += (from, url) => ShowShareQr(from, url);
        _pages.FullScreenChanged += SetFullScreen;
        _pages.HidePicked += OnHidePicked;
        _pages.PaneFocused += tab => _tabs.Select(tab);
        _pages.SwapRequested += SwapSplit;
        _pages.UnsplitRequested += Unsplit;
        _pages.PeekRequested += (opener, url) => Run(Peek(opener, url));
        _pages.ZoomChanged += (tab, percent, first) => { if (!first && tab == _tabs.Selected) ShowZoomBubble(percent); };
        _pages.PermissionAsked += OnPermissionAsked;
        _pages.ExtensionWindowRequested += OnExtensionWindowRequested;
        _pages.IsExtensionPopupPage = address => Extensions.IsPopupPage(address);
        _pages.SpaceProfiles = () => _spaces.Where(s => !s.Private).Select(s => s.Profile).Distinct().ToList();
        _pages.ProfileOpening = Extensions.FollowAsync;
        _pages.PageClosedByExtension += tab => { if (_tabs.All.Contains(tab)) CloseTab(tab); };
        _pages.EngineStopped += again =>
        {
            ClosePeek(refocus: false);
            Extensions.Start();
            ShowNotice(again ? "The page engine stopped, so Dungaw opened this page again. Other tabs load when you choose them."
                : "The page engine keeps stopping. Choose a tab to try it again.");
        };
        _pages.PageKeepsStopping += tab =>
        {
            if (tab == _tabs.Selected) ShowNotice("This page stopped each time it loaded. Reload to try it again.");
        };
        StartSleepTimer();
        Root.Loaded += (_, _) => { RefreshPinnedExtensions(); Extensions.Start(); };
        _pages.SplitRatioChanged += (left, ratio) =>
        {
            left.SplitRatio = ratio;
            if (left.Partner is { } p) p.SplitRatio = ratio;
            _state.SessionChanged();
        };
        _pages.ReaderPrefsChanged += prefs => { _state.Settings.Reader = prefs; _state.SettingsChanged(); };
    }

    // ================================================================ spaces

    readonly System.Collections.ObjectModel.ObservableCollection<Space> _spaces = [];
    Space _space = new();

    void RestoreSession(LaunchArgs launch)
    {
        var startUrls = launch.Addresses;
        var savedSpaces = _state.Session.SpacesOrMigrated();
        SessionState.AssignProfiles(savedSpaces);
        foreach (var saved in savedSpaces)
        {
            var space = new Space
            {
                Id = saved.Id, Name = saved.Name, Icon = saved.Icon, Accent = saved.Accent, Profile = saved.Profile!,
                Private = saved.Private, Lock = saved.Lock,
            };
            var tabs = saved.Tabs.Where(t => !string.IsNullOrEmpty(t.Url))
                .Select(t => new Tab(t.Url, t.Title, t.Pinned, profileName: space.Profile) { Icon = IconCache.Load(Domains.HostOf(t.Url)) })
                .ToList();
            space.Pinned = tabs.Where(t => t.IsPinned).ToList();
            space.Normal = tabs.Where(t => !t.IsPinned).ToList();
            var all = space.All.ToList();
            space.Selected = all.Count > 0 ? all[Math.Clamp(saved.SelectedIndex, 0, all.Count - 1)] : null;
            foreach (var split in saved.Splits)
                if (split.Left >= 0 && split.Left < all.Count && split.Right >= 0 && split.Right < all.Count)
                    if (split.Left != split.Right && !all[split.Left].IsSplit && !all[split.Right].IsSplit)
                    {
                        TabList.Pair(all[split.Left], all[split.Right], split.Ratio);
                        TabList.KeepTogether(space.Normal, all[split.Left], all[split.Right]);
                    }
            _spaces.Add(space);
        }
        _space = _spaces.FirstOrDefault(s => s.Id == _state.Session.ActiveSpace) ?? _spaces[0];
        // Dungaw never opens on a locked space when there's another to open on.
        if (_space.IsLocked) _space = _spaces.FirstOrDefault(s => !s.IsLocked) ?? _space;
        _space.IsActive = true;
        SpacesView.ItemsSource = _spaces;
        ShowSpaceTabs(fillEmpty: false);
        if (_space.IsLocked) _pendingUrls.AddRange(startUrls);
        else
        {
            foreach (var url in startUrls) _tabs.Add(new Tab(url));
            if (launch.NewTab || launch.NewPrivateTab) OpenAskedTabs(launch);
            else if (_tabs.Count == 0) NewTab();
        }
        UpdateSpaceName();
        ApplyBackdrop();
    }


    SessionState CaptureSession()
    {
        var spaces = new List<SavedSpace>();
        foreach (var space in _spaces)
        {
            // A locked space's tabs aren't in the column: it keeps them itself.
            var (pinned, normal, selected) = space == _space && !space.IsLocked ? _tabs.Snapshot() : (space.Pinned, space.Normal, space.Selected);
            var all = pinned.Concat(normal).Where(t => !t.IsPrivate && t.Url.Length > 0).ToList();
            var splits = all.Where(t => t.IsSplit && t.IsSplitLeft && all.Contains(t.Partner!))
                .Select(t => new SavedSplit { Left = all.IndexOf(t), Right = all.IndexOf(t.Partner!), Ratio = t.SplitRatio })
                .ToList();
            spaces.Add(new SavedSpace
            {
                Id = space.Id, Name = space.Name, Icon = space.Icon, Accent = space.Accent, Profile = space.Profile,
                Private = space.Private, Lock = space.Lock,
                Tabs = all.Select(t => new SavedTab { Url = t.Url, Title = t.Title, Pinned = t.IsPinned }).ToList(),
                SelectedIndex = selected is not null ? Math.Max(0, all.IndexOf(selected)) : 0,
                Splits = splits,
            });
        }
        // Also the old single row (the space in front), so an older copy of Dungaw
        // sharing this folder still finds its tabs.
        var active = spaces.First(s => s.Id == _space.Id);
        return new SessionState
        {
            Spaces = spaces, ActiveSpace = _space.Id,
            Tabs = active.Tabs, SelectedIndex = active.SelectedIndex,
        };
    }

    void SwitchSpace(Space target, bool swiped = false)
    {
        if (target == _space) return;
        // Which way it lies, for the slide (a swipe has moved it already).
        int from = _spaces.IndexOf(_space), to = _spaces.IndexOf(target);
        int way = to > from ? 1 : -1;
        if (_spaces.Count > 2 && Math.Abs(to - from) == _spaces.Count - 1) way = -way; // round the end
        CloseOverlays();
        HideGoToTab();
        if (!_space.IsLocked) (_space.Pinned, _space.Normal, _space.Selected) = _tabs.Snapshot();
        // A space with a lock locks again as you leave it; its pages stay as they
        // are behind the lock, so coming back is quick.
        if (_space.Lock is not null) _space.Unlocked = false;
        _space.IsActive = false;
        _space = target;
        _space.IsActive = true;
        ShowSpaceTabs();
        UpdateSpaceName();
        ApplyBackdrop();
        // The space in front always has a button at the foot.
        FitSpaces();
        if (!swiped) _ = Motion.SlideIn(SpacePage, 28 * way, 300);
        if (SpacesView.ContainerFromItem(target) is ContentPresenter { Content: not null } holder
            && VisualTreeHelper.GetChildrenCount(holder) > 0 && VisualTreeHelper.GetChild(holder, 0) is UIElement button)
            _ = Motion.Pop(button, 0, 0.8f);
    }

    void SwitchSpaceBy(int step, bool swiped = false)
    {
        if (_spaces.Count < 2) return;
        int i = _spaces.IndexOf(_space);
        SwitchSpace(_spaces[((i + step) % _spaces.Count + _spaces.Count) % _spaces.Count], swiped);
    }

    void UpdateSpaceName()
    {
        // Shown even with one space, so the first ("Home") has a name you can see and change.
        SpaceNameText.Text = _space.Name;
        UpdatePinSeparator();
        UpdateSwipeNeighbours();
        UpdateTopSpaceButton();
    }

    /// The line between the pinned tabs and the rest, while anything is pinned.
    void UpdatePinSeparator() =>
        PinSeparator.Visibility = _tabs.Pinned.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    void OnSpaceClick(object sender, RoutedEventArgs e)
    {
        // The release at the end of dragging it elsewhere.
        if (_spaceDragged) return;
        if ((sender as FrameworkElement)?.DataContext is Space s) SwitchSpace(s);
    }

    void OnNewSpaceClick(object sender, RoutedEventArgs e) => NewSpace();

    void OnSpaceNameRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (!_space.IsLocked) EditSpace(_space, SpaceNameText);
        e.Handled = true;
    }

    void OnSpaceRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not Space space) return;
        var menu = Look.GlassLook.Dress(new MenuFlyout());
        if (space.IsLocked)
        {
            // Locked: nothing about it changes until it's opened.
            var unlock = new MenuFlyoutItem { Text = "Unlock…", Icon = new FontIcon { Glyph = "\uE785" } };
            unlock.Click += (_, _) => { SwitchSpace(space); LockBox.Focus(FocusState.Programmatic); };
            menu.Items.Add(unlock);
            menu.ShowAt(element, e.GetPosition(element));
            e.Handled = true;
            return;
        }
        var edit = new MenuFlyoutItem { Text = "Name, icon and lock…", Icon = new FontIcon { Glyph = "\uE70F" } };
        edit.Click += (_, _) => EditSpace(space, element);
        menu.Items.Add(edit);
        if (space.Lock is not null)
        {
            var lockNow = new MenuFlyoutItem { Text = "Lock now", Icon = new FontIcon { Glyph = "\uE72E" } };
            lockNow.Click += (_, _) => LockSpace(space);
            menu.Items.Add(lockNow);
        }
        if (_spaces.Count > 1)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            bool shared = !space.Private && _spaces.Any(s => s != space && s.Profile == space.Profile);
            var delete = new MenuFlyoutItem
            {
                Text = space.Private || shared ? "Delete space (closes its tabs)" : "Delete space (closes its tabs, signs out of its sites)",
                Icon = new FontIcon { Glyph = "\uE74D" },
            };
            delete.Click += (_, _) => DeleteSpace(space);
            menu.Items.Add(delete);
        }
        menu.ShowAt(element, e.GetPosition(element));
        e.Handled = true;
    }

    void DeleteSpace(Space space)
    {
        if (_spaces.Count < 2 || space.IsLocked) return;
        if (space == _space) SwitchSpaceBy(1);
        foreach (var tab in space.All) _pages.Remove(tab);
        _spaces.Remove(space);
        UpdateSpaceName();
        _state.SessionChanged();
        // What its sites kept (cookies, sign-ins, storage) goes with it; the first
        // space's shared profile stays, with the extensions installed there.
        if (!space.Private && space.Profile != SessionState.SharedProfile && _spaces.All(s => s.Profile != space.Profile))
            Run(_pages.DeleteProfileAsync(space.Profile));
    }

    // ================================================================ split view

    /// Ctrl+Alt+\ or "Split view with › A new tab": a new tab on the right of
    /// tab (the one in front if none), and the keyboard in its address field.
    void SplitWithNewTab(Tab? tab = null)
    {
        tab ??= _tabs.Selected;
        if (tab is null) return;
        var fresh = _tabs.Add(new Tab("", isPrivate: tab.IsPrivate, profileName: tab.ProfileName), after: tab, select: false);
        SplitPair(tab, fresh, front: fresh);
        FocusAddress();
    }

    /// Shows left and right side by side, with front (one of them) in front.
    void SplitPair(Tab left, Tab right, Tab front)
    {
        if (left == right) return;
        _tabs.Split(left, right);
        if (_tabs.Selected != front) _tabs.Select(front);
        else
        {
            _pages.Rearrange();
            Run(_pages.ShowAsync(front));
        }
        SyncSelection();
        HintSplitOnce();
    }

    void SwapSplit(Tab tab)
    {
        if (!tab.IsSplit) return;
        _tabs.Swap(tab);
        _pages.Rearrange();
        SyncSelection();
    }

    void Unsplit(Tab tab)
    {
        _tabs.Unsplit(tab);
        Run(_pages.ShowAsync(_tabs.Selected));
    }

    /// The first split view ever: one line on how to work it.
    void HintSplitOnce()
    {
        if (_state.Settings.SplitHintShown) return;
        _state.Settings.SplitHintShown = true;
        _state.SettingsChanged();
        ShowNotice("Drag the line between them to resize. Right-click a tab to swap sides or close the split.");
    }

    // ================================================================ the wall

    string? _wallKey;
    Debounce? _wallSoon;
    int _wallRequest;

    /// The wall behind a blank tab: shown when the tab in front is empty (and not
    /// half of a split), drawn at the page area's size in physical pixels.
    async void UpdateWall()
    {
        var tab = _tabs.Selected;
        var prefs = _state.Settings.Wall;
        bool show = prefs.IsOn && tab is { Url.Length: 0, IsSplit: false };
        if (!show) { WallImage.Visibility = Visibility.Collapsed; return; }
        double scale = Root.XamlRoot?.RasterizationScale ?? 1;
        int w = (int)Math.Round(PageFrame.ActualWidth * scale), h = (int)Math.Round(PageFrame.ActualHeight * scale);
        if (w < 8 || h < 8) return;
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        var key = $"{prefs.CacheKey(dark)}|{w}x{h}";
        if (key != _wallKey)
        {
            int request = ++_wallRequest;
            Wall.Pixels? pixels;
            try { pixels = await WallRenderer.RenderAsync(prefs, w, h, dark); }
            catch (Exception e) { App.WriteCrash(e); return; }
            if (request != _wallRequest) return; // a newer one is on its way
            if (pixels is null) { WallImage.Visibility = Visibility.Collapsed; return; }
            WallImage.Source = WallRenderer.ToBitmap(pixels);
            Tidy.Soon();
            WallImage.Width = pixels.Width / scale;
            WallImage.Height = pixels.Height / scale;
            _wallKey = key;
        }
        if (_tabs.Selected is { Url.Length: 0, IsSplit: false }) WallImage.Visibility = Visibility.Visible;
    }

    /// Redraws once resizing settles, not on every pixel of a drag.
    void UpdateWallSoon()
    {
        if (!_state.Settings.Wall.IsOn) return;
        _wallSoon ??= new Debounce(DispatcherQueue, 250, UpdateWall);
        _wallSoon.Poke();
    }

    // ================================================================ peek

    Tab? _peekOpener;

    async Task Peek(Tab opener, string url)
    {
        CloseOverlays();
        _peekOpener = opener;
        PeekUrlText.Text = Omnibox.Display(url);
        _ = Motion.Open(PeekOverlay, e => Motion.FadeIn(e, 200));
        _ = Motion.Rise(PeekCard);
        await _pages.PeekAsync(opener, PeekHost, url);
    }

    /// The peek goes; the keyboard goes back to the page in front, unless another tab is coming.
    void ClosePeek(bool refocus = true)
    {
        if (!Motion.IsShown(PeekOverlay)) return;
        _pages.ClosePeek();
        _ = Motion.Close(PeekOverlay, e => Motion.FadeOut(e, 180));
        if (refocus && _tabs.Selected is { Url.Length: > 0 } t) _pages.Focus(t);
    }

    /// Keeps the peeked page: a new tab after the one it came from.
    void OpenPeekAsTab()
    {
        var url = _pages.PeekUrl ?? PeekUrlText.Text;
        var opener = _peekOpener;
        ClosePeek();
        if (string.IsNullOrEmpty(url)) return;
        var tab = _tabs.Add(new Tab(url, "", false, opener?.IsPrivate ?? false, opener?.ProfileName), after: opener);
        Run(Go(tab, url));
    }

    void OnPeekOpenClick(object sender, RoutedEventArgs e) => OpenPeekAsTab();
    void OnPeekCloseClick(object sender, RoutedEventArgs e) => ClosePeek();
    void OnPeekBackgroundTapped(object sender, TappedRoutedEventArgs e) => ClosePeek();
    void OnPeekCardTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    void OnPeekKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape) { ClosePeek(); e.Handled = true; }
    }


    // Drag a tab from the side onto the page: two halves appear, and it opens on the
    // one it's dropped on, beside the tab in front (MainWindowSplit).
    Tab? _draggedTab;

    void OnTabDragStarting(object sender, DragItemsStartingEventArgs e)
    {
        _draggedTab = e.Items.FirstOrDefault() as Tab;
        StartTabDrag();
        ShowPinDropZone(true);
        ShowSplitDropZones(true);
        e.Data.SetText(_draggedTab?.Url ?? "");
        e.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
    }

    void OnSelectedTabChanged(Tab? tab)
    {
        CrashWatch.Step("another tab in front");
        // Leaving a tab is when its idle time starts; coming back resets it.
        if (_shownTab is not null) _shownTab.LastActive = DateTime.UtcNow;
        if (tab is not null)
        {
            tab.LastActive = DateTime.UtcNow;
            if (tab.Partner is { } partner) partner.LastActive = DateTime.UtcNow;
        }
        ClosePeek(refocus: false);
        if (tab is not null && tab == _goToTab) HideGoToTab();
        bool switched = tab != _shownTab;
        var previous = _shownTab;
        if (_shownTab is not null) _shownTab.PropertyChanged -= OnShownTabChanged;
        _shownTab = tab;
        if (tab is not null) tab.PropertyChanged += OnShownTabChanged;

        SyncSelection();
        // What was typed in the field was for the tab left behind (a new tab closed
        // with Ctrl+W, say): it goes, and on a page the field lets go of the keyboard
        // instead of following it out of the middle, empty.
        _tabSwitched = switched;
        // A blank tab left with something typed in it keeps it for when you come back.
        if (switched && _addressEdited && previous is { Url.Length: 0 } left && _tabs.All.Contains(left))
            left.Draft = AddressBox.Text;
        if (switched) _addressEdited = false;
        // Ctrl+L's panel was for the tab left behind.
        if (switched) EndCommandAddressAtOnce();
        if (switched && Motion.IsShown(QrOverlay)) _ = Motion.Close(QrOverlay, e => Motion.FadeOut(e, 120));
        UpdateChrome();
        _tabSwitched = false;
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
    bool _addressEdited
    {
        get => _addressEditedNow;
        set
        {
            if (_addressEditedNow == value) return;
            _addressEditedNow = value;
            UpdateFieldButtons();
        }
    }
    bool _addressEditedNow;

    /// The star and the shield step aside from the moment the field has the keyboard,
    /// not only once something is typed: the whole address gets the whole field.
    void UpdateFieldButtons()
    {
        Motion.Toggle(FieldButtons, !_addressEditedNow && !AddressHasKeyboard,
            e => Motion.FadeIn(e, 220), e => Motion.FadeOut(e, 90));
        UpdatePrivateNote();
    }

    /// On a blank private tab, what private means, under the field; out of the way
    /// of the suggestions once you type.
    void UpdatePrivateNote()
    {
        // In a private space its tabs share sign-ins until Dungaw closes.
        PrivateNoteText.Text = _tabs.Selected is { } t && t.ProfileName == _space.Profile && _space.Private
            ? "Private space: nothing goes into history, and its cookies and site data are forgotten when Dungaw closes."
            : "Private tab: nothing goes into history, and its cookies and site data are forgotten when you close it.";
        Motion.Toggle(PrivateNote, _tabs.Selected is { IsPrivate: true, Url.Length: 0, IsSplit: false } && !_addressEditedNow,
            e => Motion.FadeUp(e, 80, 6, 320));
    }

    /// Only what shows the part that changed. The count alone goes up with every request
    /// the blocker stops, a hundred times over on some pages, and a page can change its
    /// title as often as it likes: neither is a reason to look at everything again.
    void OnShownTabChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Tab.BlockedCount): UpdateShield(); break;
            case nameof(Tab.Title): PageTitleText.Text = _tabs.Selected?.Title ?? ""; break;
            case nameof(Tab.CanGoBack) or nameof(Tab.CanGoForward): UpdateNavButtons(); break;
            case nameof(Tab.Zoom): UpdateZoomChip(); break;
            // Its row's own, or worked out from one that has been said already.
            case nameof(Tab.DisplayTitle) or nameof(Tab.Host) or nameof(Tab.Letter) or nameof(Tab.Icon)
                or nameof(Tab.HasIcon) or nameof(Tab.ShowLetter) or nameof(Tab.IsHovered) or nameof(Tab.ShowClose)
                or nameof(Tab.DimOpacity) or nameof(Tab.ShowSpeaker) or nameof(Tab.SpeakerGlyph) or nameof(Tab.SpeakerTip)
                or nameof(Tab.IsSilenced): break;
            default: UpdateChrome(); break;
        }
    }

    void UpdateNavButtons()
    {
        BackButton.IsEnabled = _tabs.Selected?.CanGoBack == true;
        ForwardButton.IsEnabled = _tabs.Selected?.CanGoForward == true;
    }

    /// True while UpdateChrome runs for another tab coming to the front.
    bool _tabSwitched;

    /// Everything outside the page that follows the tab in front.
    void UpdateChrome()
    {
        var tab = _tabs.Selected;
        PageTitleText.Text = tab?.Title ?? "";
        UpdateNavButtons();
        Motion.Toggle(LoadingBar, tab?.IsLoading == true && LookNow.LoadingLine,
            e => Motion.FadeIn(e, 200, 0, 0, 0.7f), e => Motion.FadeIn(e, 260, 0, 0.7f, 0));
        ShowBookmarksBar();
        ShowNowPlaying();
        ReloadButton.Content = tab?.IsLoading == true ? "" : ""; // stop : reload
        if (!_addressEdited && (!AddressHasKeyboard || _tabSwitched))
        {
            ShowTabAddress();
            // Show the start of a long address (the site), not its end.
            if (VisualTree.FindChild<TextBox>(AddressBox) is { } inner) inner.Select(0, 0);
        }
        UpdateShield();
        UpdateStar();
        UpdateZoomChip();
        PrivateChip.Visibility = tab?.IsPrivate == true ? Visibility.Visible : Visibility.Collapsed;
        UpdatePrivateNote();
        PlaceAddressField();
        if (_state.Settings.Wall.IsOn) UpdateWall();
        else WallImage.Visibility = Visibility.Collapsed;
    }

    bool AddressHasKeyboard => FocusedElement() is TextBox box && IsInAddressBox(box);

    /// The address the field is showing (the tab's, or one just submitted), so it can
    /// switch between only the site and the whole of it as the keyboard comes and goes.
    string _shownUrl = "";

    /// What the field shows for an address: the whole of it, or only the site while
    /// the field is at rest and Settings asks for a minimal address.
    string AddressText(string url, bool whole) =>
        url.Length == 0 ? "" : whole || !LookNow.MinimalAddress ? Omnibox.Display(url) : Omnibox.Minimal(url);

    /// The tab in front's address in the field, as the field's state has it.
    void ShowTabAddress()
    {
        _shownUrl = _tabs.Selected?.Url ?? "";
        // A blank tab shows what you'd typed in it and left.
        SetAddressText(_tabs.Selected is { Url.Length: 0, Draft.Length: > 0 } blank ? blank.Draft
            : AddressText(_shownUrl, AddressHasKeyboard));
        AlignAddressText();
    }

    /// The field takes the keyboard: the whole address in place of the site, unless
    /// something has been typed in it already.
    void ExpandAddress()
    {
        if (_addressEdited || !LookNow.MinimalAddress || _shownUrl.Length == 0) return;
        string site = AddressText(_shownUrl, false), whole = AddressText(_shownUrl, true);
        var inner = VisualTree.FindChild<TextBox>(AddressBox);
        if (site == whole || AddressBox.Text != site || inner is not null && inner.Text != site) return;
        SetAddressText(whole);
        _selectWhenShown = true;
        if (_addressTextAtFocus == site) _addressTextAtFocus = whole;
    }

    /// Text Dungaw put in the field itself (not typed): the box inside reports catching
    /// up with it as typing, and late, so it's told apart from a real keystroke by this.
    string _addressTextSet = "";

    void SetAddressText(string text)
    {
        _addressTextSet = text;
        AddressBox.Text = text;
    }

    /// All of it selected, its start in sight: selecting leaves the caret at the end,
    /// which scrolls a long address to its tail; the start ("https://...") is shown instead.
    void SelectAllFromStart(TextBox box)
    {
        box.SelectAll();
        ShowAddressStart(box);
    }

    void ShowAddressStart(TextBox box)
    {
        void Scroll()
        {
            if (box.SelectionLength != box.Text.Length) return;
            if (VisualTree.FindChild<ScrollViewer>(box) is { } view) view.ChangeView(0, null, null, true);
        }
        Scroll();
        // Again once the box has laid out the new text (and the click that focused it is over).
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Scroll);
    }

    /// The whole address is on its way into the box inside: select it once it's there.
    bool _selectWhenShown;

    bool IsInAddressBox(DependencyObject element) => VisualTree.IsInside(element, AddressBox);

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
            if (tab.IsPinned) _tabs.Close(tab); else CloseWithMotion(tab);
            e.Handled = true;
        }
    }

    void OnTabsReordered(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        var moved = args.Items.FirstOrDefault() as Tab;
        EndTabDrag();
        // The two halves of a split stay together in the list, once the list has settled.
        DispatcherQueue.TryEnqueue(() => { _tabs.Regroup(moved); SyncSelection(); });
    }

    static Tab? TabOf(object sender) => (sender as FrameworkElement)?.DataContext as Tab;

    void OnCloseTabClick(object sender, RoutedEventArgs e) { if (TabOf(sender) is { } t) CloseTab(t); }

    void NewTab(bool isPrivate = false)
    {
        if (_space.IsLocked) return;
        // An empty tab that's still empty is reused rather than stacked.
        if (!isPrivate && _tabs.Normal.LastOrDefault() is { Url.Length: 0 } empty && empty.IsPrivate == _space.Private)
        {
            _tabs.Select(empty);
            FocusAddress();
            return;
        }
        _tabs.Add(new Tab("", isPrivate: isPrivate));
        FocusAddress();
    }

    /// The jump list's New tab and New private tab (never in a locked space: NewTab says no).
    void OpenAskedTabs(LaunchArgs launch)
    {
        if (!launch.NewTab && !launch.NewPrivateTab) return;
        CloseOverlays();
        if (launch.NewTab) NewTab();
        if (launch.NewPrivateTab) NewTab(isPrivate: true);
    }

    /// Pinned tabs close too, as with middle-click and the menu; Ctrl+Shift+T
    /// brings one back pinned.
    void CloseTab(Tab tab) => CloseWithMotion(tab);

    /// Ctrl+S: the engine's own Save as, for the page in front.
    async Task SavePage()
    {
        if (WebTab() is not { } tab || _pages.CoreOf(tab) is not { } core) return;
        try { await core.ShowSaveAsUIAsync(); }
        catch (Exception ex) { App.Debug("save page: " + ex.Message); ShowNotice("This page can't be saved."); }
    }

    void Duplicate(Tab tab)
    {
        if (tab.Url.Length == 0) return;
        _tabs.Add(new Tab(tab.Url, tab.Title, false, tab.IsPrivate, tab.ProfileName) { Icon = tab.Icon, Sound = tab.Sound }, after: tab);
    }

    static void CopyAddress(Tab tab)
    {
        if (tab.Url.Length == 0) return;
        var package = new DataPackage();
        package.SetText(tab.Url);
        Clipboard.SetContent(package);
    }

    /// Addresses handed over by a second launch of the app, or the jump list's
    /// New tab or New private tab.
    internal void OpenFromElsewhere(LaunchArgs launch)
    {
        // Not into a locked space: into one that's open, or once one is unlocked.
        // A new tab asked for while every space is locked isn't made: the lock stays.
        if (_space.IsLocked && !launch.IsEmpty && _spaces.FirstOrDefault(s => !s.IsLocked) is { } open) SwitchSpace(open);
        if (_space.IsLocked) _pendingUrls.AddRange(launch.Addresses);
        else
        {
            foreach (var url in launch.Addresses) _tabs.Add(new Tab(url));
            OpenAskedTabs(launch);
        }
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
    }

    /// The window full screen with nothing but the page, or back as it was
    /// (SetFullScreen, in MainWindowMotion, moves between them).
    void ApplyFullScreen(bool on)
    {
        AppWindow.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        if (on)
        {
            Sidebar.Visibility = TopBar.Visibility = TitleStrip.Visibility = FoldedNavSlot.Visibility = Visibility.Collapsed;
            WindowButtons.Visibility = Visibility.Collapsed;
            SidebarColumn.Width = new GridLength(0);
            UpdateTitleDragRegion();
            PageFrame.Margin = new Thickness(0);
            ClipPage();
            ShowBookmarksBar();
        }
        else
        {
            ApplyLayout();
        }
    }

    // ================================================================ the one field

    /// A request for the field's keyboard is on its way: a second one in the same
    /// moment (a new tab asks twice) adds nothing.
    bool _focusAddressPending;

    /// The tab a focus request was for: by the time it lands, that tab may have been
    /// closed (new tabs opened and closed in a hurry), and then it does nothing.
    Tab? _focusAddressTab;

    void FocusAddress()
    {
        _typedAhead = "";
        _focusAddressTab = _tabs.Selected;
        PlaceAddressField();
        // On a blank tab, or above the page, the field is in sight; the side needn't come out for it.
        if (_state.Settings.SidebarFolded && !_state.Settings.TabsOnTop && _addressPlace == AddressPlace.Side)
        {
            // Folded away: the side comes back while you type, and folds again after.
            _foldedBeforeAddress = true;
            _state.Settings.SidebarFolded = false;
            ApplyLayout();
        }
        // At once if it can take it, so the first letters typed already land in it;
        // else as soon as it's in place. Either way it's all selected only while
        // nothing has been typed: a late select-all would let the next key wipe
        // what came before it.
        // (It may only just have moved: laid out now, it can take the keyboard now.)
        AddressField.UpdateLayout();
        ExpandAddress();
        if (VisualTree.FindChild<TextBox>(AddressBox) is { } inner && inner.Focus(FocusState.Programmatic))
        {
            _addressTextAtFocus = inner.Text;
            SelectAllInAddress();
            return;
        }
        if (_focusAddressPending) return;
        _focusAddressPending = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _focusAddressPending = false;
            if (_tabs.Selected != _focusAddressTab) { _typedAhead = ""; return; }
            ExpandAddress();
            AddressBox.Focus(FocusState.Programmatic);
            _addressTextAtFocus = AddressBox.Text;
            SelectAllInAddress();
            // What was typed meanwhile (caught by OnCharacterBeforeAddress), in order.
            TypeAheadIntoAddress();
        });
    }

    /// While the field is on its way to having the keyboard, letters typed into
    /// whatever has it now (the New tab button just clicked) are kept for the field.
    void OnCharacterBeforeAddress(UIElement sender, Microsoft.UI.Xaml.Input.CharacterReceivedRoutedEventArgs e)
    {
        if (!_focusAddressPending || char.IsControl(e.Character) && e.Character != '') return;
        _typedAhead += e.Character;
        e.Handled = true;
    }

    void SelectAllInAddress()
    {
        if (_addressEdited || VisualTree.FindChild<TextBox>(AddressBox) is not { } box) return;
        if (_addressTextAtFocus is { } before && box.Text != before) return;
        // Back to what you'd typed in a blank tab: carry on from its end.
        if (_tabs.Selected is { Url.Length: 0, Draft.Length: > 0 } blank && box.Text == blank.Draft)
        {
            box.Select(box.Text.Length, 0);
            return;
        }
        SelectAllFromStart(box);
    }

    /// What the field held when Dungaw gave it the keyboard: once its text differs,
    /// you've typed, whether or not the change has been reported yet.
    string? _addressTextAtFocus;

    /// A click anywhere in the field, not only on its text: with only the site in its
    /// middle, the room to its left is outside the box that takes the keyboard.
    void OnAddressFieldTapped(object sender, TappedRoutedEventArgs e)
    {
        if (AddressHasKeyboard || e.OriginalSource is not DependencyObject source) return;
        if (VisualTree.IsInside(source, AddressBox) || VisualTree.IsInside(source, FieldButtons)) return;
        if (VisualTree.FindChild<TextBox>(AddressBox) is { } inner) inner.Focus(FocusState.Pointer);
    }

    void OnAddressGotFocus(object sender, RoutedEventArgs e)
    {
        if (_addressMenuReturning)
        {
            // Back from its right-click menu: as it was, nothing selected anew.
            _addressMenuReturning = false;
            StyleAddressField();
            UpdateFieldButtons();
            return;
        }
        ExpandAddress();
        StyleAddressField();
        UpdateFieldButtons();
        // All of it selected, unless something has been typed since it was given the
        // keyboard: this event comes late, after keys already typed, and selecting
        // them would let the next key wipe them.
        SelectAllInAddress();
        TypeAheadIntoAddress();
    }

    /// Letters kept while the address bar was on its way to the keyboard, into it now.
    void TypeAheadIntoAddress()
    {
        if (_typedAhead.Length == 0 || VisualTree.FindChild<TextBox>(AddressBox) is not { } box) return;
        var text = _typedAhead;
        _typedAhead = "";
        TypeIntoAddress(box, text);
    }

    /// Letters typed in the page between Ctrl+T (or Ctrl+L) and the field getting
    /// the keyboard: they go in the field, in order, as if typed there.
    string _typedAhead = "";

    void OnTypedAhead(string text)
    {
        if (VisualTree.FindChild<TextBox>(AddressBox) is { } box && ReferenceEquals(FocusedElement(), box)) TypeIntoAddress(box, text);
        else _typedAhead += text;
    }

    void TypeIntoAddress(TextBox box, string text)
    {
        string now = box.Text;
        int at = box.SelectionStart, length = box.SelectionLength;
        foreach (var c in text)
        {
            if (c == '\b')
            {
                if (length == 0 && at > 0) { at--; length = 1; }
                now = now.Remove(at, Math.Min(length, now.Length - at));
            }
            else
            {
                now = now.Remove(at, Math.Min(length, now.Length - at)).Insert(at, c.ToString());
                at++;
            }
            length = 0;
        }
        // The field's own text, so suggestions see it at once; the box inside follows.
        AddressBox.Text = now;
        box.Text = now;
        box.Select(Math.Min(at, now.Length), 0);
        _addressEdited = true;
        Suggest(AddressBox);
    }

    void OnAddressLostFocus(object sender, RoutedEventArgs e)
    {
        StyleAddressField();
        // Moving, or its right-click menu took the keyboard for a moment.
        if (_movingAddress || _addressMenuOpen) return;
        // Another app came in front (Alt+Tab): you haven't left the field, only the
        // window. What you typed stays; the keyboard comes back to it with the window.
        if (!_windowActive)
        {
            AddressBox.IsSuggestionListOpen = false;
            return;
        }
        AddressLeft();
    }

    /// Whether the window is the one in front (MainWindowCaption tracks it).
    bool _windowActive = true;

    /// The window back in front: if the keyboard went somewhere other than the field
    /// it was in when the window was left, the field is left now.
    void AddressOnActivated()
    {
        if (!_windowActive) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_windowActive || AddressHasKeyboard || _movingAddress || _addressMenuOpen) return;
            if (_addressEdited || _addressTextAtFocus is not null)
            {
                StyleAddressField();
                AddressLeft();
            }
        });
    }

    /// The field is left: back to the tab's address, the star and the shield back.
    /// A blank tab keeps what was typed in it (Tab.Draft) for when you come back.
    void AddressLeft()
    {
        _addressTextAtFocus = null;
        ClearSuggestions();
        ForgetEngineSuggestions();
        if (_addressEdited)
        {
            // Left without going anywhere: back to the address of the tab in front.
            _addressEdited = false;
            if (_tabs.Selected is { Url.Length: 0 } blank) blank.Draft = AddressBox.Text;
            ShowTabAddress();
        }
        else if (_tabs.Selected is { Url.Length: 0, Draft.Length: > 0 })
        {
            // A blank tab's earlier typing, untouched this time: it stays.
            ShowTabAddress();
        }
        else
        {
            // Untouched: only the site again (Settings' minimal address).
            SetAddressText(AddressText(_shownUrl, false));
            AlignAddressText();
        }
        UpdateFieldButtons();
        RefoldIfNeeded();
        // Left from Ctrl+L's panel: the field goes home.
        CloseCommandAddress();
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
        if (args.Reason == AutoSuggestionBoxTextChangeReason.ProgrammaticChange && _selectWhenShown)
        {
            // The whole address has reached the box inside, which put the caret at its
            // end: all of it selected again, as long as nothing has been typed.
            _selectWhenShown = false;
            if (!_addressEdited && VisualTree.FindChild<TextBox>(AddressBox) is { } inner && ReferenceEquals(FocusedElement(), inner))
                SelectAllFromStart(inner);
        }
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        // The box inside catching up with text Dungaw put there (the whole address in
        // place of the site, a new tab's empty field: it reports that as typing, and
        // late): nothing has been typed.
        if (!_addressEdited && (sender.Text == _addressTextSet
            || _shownUrl.Length > 0 && sender.Text == AddressText(_shownUrl, true))) return;
        // From the first key on, the field is yours: nothing selects or replaces it.
        _addressEdited = true;
        Suggest(sender);
    }

    /// The list closed and emptied. The box opens its list by itself whenever it gets
    /// the keyboard or its text changes, if it still holds suggestions: the box inside
    /// reports the address put back after you leave as typing, so old suggestions
    /// would come back over a field nobody is typing in.
    void ClearSuggestions()
    {
        CrashWatch.Step("suggestions cleared");
        AddressBox.IsSuggestionListOpen = false;
        AddressBox.ItemsSource = null;
    }

    /// The list opening while the field doesn't have the keyboard (the box doing it
    /// by itself, see ClearSuggestions): closed again, once things have settled.
    void OnSuggestionListOpenChanged(DependencyObject sender, DependencyProperty property)
    {
        if (!AddressBox.IsSuggestionListOpen || AddressHasKeyboard) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (AddressBox.IsSuggestionListOpen && !AddressHasKeyboard && !_movingAddress) ClearSuggestions();
        });
    }

    void OnAddressSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        bool switched = false;
        var url = args.ChosenSuggestion is AddressSuggestion s
            ? ChosenUrl(s, out switched)
            : Omnibox.Resolve(args.QueryText, Engine);
        ForgetEngineSuggestions();
        if (switched) return;
        if (url is null) return;
        // Emptied too: the field moves (a new tab's middle to the top) and gets the
        // keyboard back on the way, which would open the old list again.
        ClearSuggestions();
        _addressEdited = false;
        var tab = _tabs.Selected ?? _tabs.Add(new Tab(""));
        Run(Go(tab, url));
        // From Ctrl+L's panel: the field goes home as the page loads.
        CloseCommandAddress();
    }

    async Task Go(Tab tab, string url)
    {
        tab.Draft = "";
        _shownUrl = url;
        SetAddressText(AddressText(url, AddressHasKeyboard));
        await _pages.NavigateAsync(tab, url);
        _pages.Focus(tab);
    }

    /// Esc, seen before the field's own handling (which would put back the last text
    /// typed, empty if nothing was): the suggestions away, else the page's address
    /// back and the keyboard back to the page.
    void OnAddressKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        if (AddressBox.IsSuggestionListOpen) { AddressBox.IsSuggestionListOpen = false; e.Handled = true; return; }
        // Esc on a blank tab lets go of what was typed in it too.
        if (_tabs.Selected is { } typedIn) typedIn.Draft = "";
        _addressEdited = false;
        ShowTabAddress();
        var tab = _tabs.Selected;
        if (tab is not null) _pages.Focus(tab);
        e.Handled = true;
    }

    // ================================================================ navigation buttons

    void OnBackClick(object sender, RoutedEventArgs e) => CurrentCore()?.GoBack();
    void OnForwardClick(object sender, RoutedEventArgs e) => CurrentCore()?.GoForward();

    void OnReloadClick(object sender, RoutedEventArgs e)
    {
        if (_tabs.Selected is not { } tab || _pages.CoreOf(tab) is not { } core) return;
        // The blocker's page script rebuilt first, so the reload can't run an old one.
        if (tab.IsLoading) core.Stop(); else Run(_pages.ReloadAsync(tab));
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
        bool web = tab is not null && Domains.IsWeb(tab.Url);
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
        FillSiteCard(tab);
    }

    bool _fillingCard;

    /// The rest of the site card: connection, keep awake, pop-ups, permissions.
    void FillSiteCard(Tab tab)
    {
        _fillingCard = true;
        var host = Domains.HostOf(tab.Url);
        bool secure = Domains.IsHttps(tab.Url);
        ConnectionIcon.Glyph = secure ? "" : ""; // lock : warning
        ConnectionIcon.Foreground = secure
            ? Palette.Brush("IconBrush")
            : Palette.Brush("WarningTextBrush");
        ConnectionText.Text = secure ? "Secure connection (HTTPS)" : "Not secure: what you send here can be read on the way";
        var background = BackgroundOf(tab);
        BackgroundChoice.SelectedIndex = (int)background;
        BackgroundLabel.Text = tab.IsPrivate ? "This tab in the background" : "In the background";
        BackgroundAbout.Text = BackgroundAboutText(background, host);
        PopupsToggle.IsOn = !tab.IsPrivate && _state.Sites.AllowPopups(host);
        PopupsToggle.IsEnabled = !tab.IsPrivate;
        SiteMuteToggle.IsOn = _pages.IsSiteMuted(tab);

        PermissionsPanel.Children.Clear();
        var decided = tab.IsPrivate
            ? tab.PrivatePermissions
            : _state.Sites.Get(host)?.Permissions ?? [];
        if (decided.Count == 0)
            PermissionsPanel.Children.Add(new TextBlock
            {
                Text = "None asked for yet.", FontSize = 12,
                Foreground = Palette.Brush("MutedTextBrush"),
            });
        foreach (var (kind, decision) in decided.OrderBy(kv => kv.Key).ToList())
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = PermissionName(kind), VerticalAlignment = VerticalAlignment.Center });
            var choice = new ComboBox { ItemsSource = new[] { "Ask", "Allow", "Block" }, SelectedIndex = (int)decision, MinWidth = 100 };
            Grid.SetColumn(choice, 1);
            choice.SelectionChanged += (_, _) =>
            {
                var d = (SiteDecision)choice.SelectedIndex;
                if (tab.IsPrivate) { if (d == SiteDecision.Ask) tab.PrivatePermissions.Remove(kind); else tab.PrivatePermissions[kind] = d; }
                else _state.Sites.SetDecision(host, kind, d);
            };
            row.Children.Add(choice);
            PermissionsPanel.Children.Add(row);
        }
        _fillingCard = false;
    }

    /// A tab's choice for the background: its site's, or a private tab's own.
    SiteBackground BackgroundOf(Tab tab) =>
        tab.IsPrivate ? tab.PrivateBackground : _state.Sites.Background(Domains.HostOf(tab.Url));

    static string BackgroundAboutText(SiteBackground choice, string host) => choice switch
    {
        SiteBackground.AlwaysAwake => "Its tabs never freeze or sleep, at the cost of memory.",
        SiteBackground.LetSleep => "Its tabs freeze and sleep like any other, even chat and mail.",
        _ when Domains.IsLiveSite(host) => "Chat or mail: its tabs sleep after a while, but never freeze, so new messages keep coming.",
        _ => "Its tabs freeze when out of sight and sleep after a while.",
    };

    void OnBackgroundChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingCard || _tabs.Selected is not { } tab || BackgroundChoice.SelectedIndex < 0) return;
        var choice = (SiteBackground)BackgroundChoice.SelectedIndex;
        var host = Domains.HostOf(tab.Url);
        if (tab.IsPrivate) tab.PrivateBackground = choice;
        else _state.Sites.SetBackground(host, choice);
        BackgroundAbout.Text = BackgroundAboutText(choice, host);
    }

    void OnPopupsToggled(object sender, RoutedEventArgs e)
    {
        if (_fillingCard || _tabs.Selected is not { IsPrivate: false } tab) return;
        _state.Sites.SetAllowPopups(Domains.HostOf(tab.Url), PopupsToggle.IsOn);
    }

    void OnSiteMuteToggled(object sender, RoutedEventArgs e)
    {
        if (_fillingCard || _tabs.Selected is not { } tab) return;
        _pages.SetSiteMuted(tab, SiteMuteToggle.IsOn);
    }

    async void OnClearSiteClick(object sender, RoutedEventArgs e)
    {
        if (WebTab() is not { } tab) return;
        ShieldFlyout.Hide();
        try
        {
            await _pages.ClearSiteDataAsync(tab);
            await _pages.ReloadAsync(tab);
            ShowNotice($"Cleared {Domains.Site(Domains.HostOf(tab.Url))}'s cookies and data.");
        }
        catch (Exception ex) { App.WriteCrash(ex); ShowNotice("Couldn't clear this site's data."); }
    }

    // ================================================================ permissions

    readonly Queue<(Tab Tab, Microsoft.Web.WebView2.Core.CoreWebView2PermissionRequestedEventArgs Args, Windows.Foundation.Deferral Deferral)> _asks = new();

    void OnPermissionAsked(Tab tab, Microsoft.Web.WebView2.Core.CoreWebView2PermissionRequestedEventArgs e, Windows.Foundation.Deferral deferral)
    {
        var kind = e.PermissionKind.ToString();
        var host = Domains.HostOf(e.Uri);
        // Dungaw's list decides, not the engine's own memory.
        e.SavesInProfile = false;
        var decision = tab.IsPrivate
            ? tab.PrivatePermissions.GetValueOrDefault(kind, SiteDecision.Ask)
            : _state.Sites.Decision(host, kind);
        if (decision == SiteDecision.Ask && AskInPopupWindow(tab, e, deferral)) return;
        if (decision != SiteDecision.Ask)
        {
            e.State = StateOf(decision);
            deferral.Complete();
            return;
        }
        _asks.Enqueue((tab, e, deferral));
        if (_asks.Count == 1) ShowNextAsk();
    }

    void ShowNextAsk()
    {
        if (_asks.Count == 0) { _ = Motion.Close(PermissionBar, b => Motion.SlideOut(b, 0, -10, 180)); return; }
        var (tab, e, _) = _asks.Peek();
        var site = Domains.Site(Domains.HostOf(e.Uri)) is { Length: > 0 } s ? s : "This page";
        PermissionText.Text = $"{site} wants to {PermissionVerb(e.PermissionKind.ToString())}." +
                              (tab.IsPrivate ? " (Remembered only in this private tab.)" : "");
        if (!Motion.IsShown(PermissionBar)) _ = Motion.Open(PermissionBar, b => Motion.FadeUp(b, 0, -12, 360));
    }

    void Answer(SiteDecision decision)
    {
        if (_asks.Count == 0) return;
        var (tab, e, deferral) = _asks.Dequeue();
        var kind = e.PermissionKind.ToString();
        if (tab.IsPrivate) tab.PrivatePermissions[kind] = decision;
        else _state.Sites.SetDecision(Domains.HostOf(e.Uri), kind, decision);
        e.State = StateOf(decision);
        deferral.Complete();
        ShowNextAsk();
    }

    static Microsoft.Web.WebView2.Core.CoreWebView2PermissionState StateOf(SiteDecision decision) =>
        decision == SiteDecision.Allow
            ? Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Allow
            : Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Deny;

    void OnPermissionAllow(object sender, RoutedEventArgs e) => Answer(SiteDecision.Allow);
    void OnPermissionBlock(object sender, RoutedEventArgs e) => Answer(SiteDecision.Block);

    static string PermissionVerb(string kind) => kind switch
    {
        "Microphone" => "use your microphone",
        "Camera" => "use your camera",
        "Geolocation" => "know your location",
        "Notifications" => "show notifications",
        "OtherSensors" => "use your device's sensors",
        "ClipboardRead" => "see what you've copied",
        "MultipleAutomaticDownloads" => "download several files",
        "FileReadWrite" => "read and change files on this computer",
        "Autoplay" => "play media with sound",
        "LocalFonts" or "LocalFontData" => "use the fonts installed on this computer",
        "MidiSystemExclusiveMessages" => "control MIDI devices",
        "WindowManagement" => "place windows on your screens",
        _ => "use " + kind,
    };

    static string PermissionName(string kind) => kind switch
    {
        "Geolocation" => "Location",
        "OtherSensors" => "Sensors",
        "ClipboardRead" => "Clipboard",
        "MultipleAutomaticDownloads" => "Several downloads",
        "FileReadWrite" => "Files",
        "LocalFonts" or "LocalFontData" => "Fonts",
        "MidiSystemExclusiveMessages" => "MIDI",
        "WindowManagement" => "Windows on screens",
        _ => kind,
    };

    // ================================================================ sleep

    Microsoft.UI.Dispatching.DispatcherQueueTimer? _sleepTimer;

    void StartSleepTimer()
    {
        _sleepTimer = DispatcherQueue.CreateTimer();
        _sleepTimer.Interval = TimeSpan.FromMinutes(1);
        _sleepTimer.Tick += (_, _) => SleepCheck();
        _sleepTimer.Start();
    }

    /// Tabs not looked at for the set time sleep; when Windows runs short of memory,
    /// the longest-unused one sleeps now. Sites chosen to stay awake, sound and downloads are spared.
    void SleepCheck()
    {
        var now = DateTime.UtcNow;
        int minutes = _state.Settings.SleepAfterMinutes;
        bool pressure = MemoryLoad() >= 88;
        var candidates = _pages.AwakeTabs
            .Where(t => t != _tabs.Selected && t != _tabs.Selected?.Partner)
            .Where(t => SiteBackgrounds.MaySleep(BackgroundOf(t)))
            .Where(t => !HasPopupWindow(t))
            .OrderBy(t => t.LastActive)
            .ToList();
        if (minutes > 0)
            foreach (var t in candidates.Where(t => now - t.LastActive > TimeSpan.FromMinutes(minutes)))
                _pages.TrySleep(t);
        // Out of sight for a minute: frozen (the page kept, its memory let go) long before it sleeps.
        // Not chat and mail, unless their site says Let it sleep: frozen, they lose their
        // live connection, and new messages stop coming (and may not load when shown again).
        if (_state.Settings.FreezeTabs)
            foreach (var t in candidates.Where(t => t.HasView && now - t.LastActive >= TimeSpan.FromMinutes(1)
                                                    && SiteBackgrounds.MayFreeze(BackgroundOf(t), Domains.HostOf(t.Url))))
                _ = _pages.TryFreezeAsync(t);
        if (pressure)
            foreach (var t in candidates)
                if (t.HasView && _pages.TrySleep(t)) break;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    /// How much of the computer's memory is in use, in percent.
    static uint MemoryLoad()
    {
        var s = new MemoryStatus { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref s) ? s.Load : 0;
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
        KeyHints.Overrides = _state.Settings.Shortcuts;
        // On the window: the panels are in it, so keys pressed in one reach these too.
        Root.KeyboardAccelerators.Clear();
        foreach (var (command, keys) in Commands.CommandTable.Bindings(_state.Settings.Shortcuts))
        {
            var accelerator = keys.Accelerator();
            var id = command.Id;
            bool typingKeys = command.TypingKeys;
            accelerator.Invoked += (_, e) =>
            {
                // Settings › Shortcuts is recording keys: they're its, not a command.
                if (KeyCapture.Recording) { e.Handled = true; return; }
                // Ctrl+Shift+V in a text field pastes plain text there; leave it be.
                if (typingKeys && FocusedElement() is TextBox) return;
                e.Handled = true;
                Run(id);
            };
            Root.KeyboardAccelerators.Add(accelerator);
        }
        ShowKeyHints();
    }

    /// Tooltips and menus that name a key, from the keys in effect.
    void ShowKeyHints()
    {
        void Tip(FrameworkElement element, string text, string id) => ToolTipService.SetToolTip(element, KeyHints.With(text, id));
        Tip(BackButton, "Back", "back");
        Tip(ForwardButton, "Forward", "forward");
        Tip(ReloadButton, "Reload", "reload");
        Tip(StarButton, "Bookmark this page", "bookmark");
        Tip(NewTabButton, "New tab", "newtab");
        Tip(TopNewTabButton, "New tab", "newtab");
        Tip(NewSpaceButton, "New space", "newspace");
        Tip(SettingsButton, "Settings", "settings");
        SettingsMenuItem.KeyboardAcceleratorTextOverride = KeyHints.Of("settings");
        DownloadsMenuItem.KeyboardAcceleratorTextOverride = KeyHints.Of("downloads");
        BookmarksMenuItem.KeyboardAcceleratorTextOverride = KeyHints.Of("bookmarks");
        HistoryMenuItem.KeyboardAcceleratorTextOverride = KeyHints.Of("history");
    }

    /// Every shortcut, from the window or from a page, ends up here.
    void Run(string id)
    {
        // The welcome has the keyboard to itself.
        if (WelcomeUp) return;
        if (_space.IsLocked && !WorksWhileLocked(id)) return;
        var tab = _tabs.Selected;
        switch (id)
        {
            case "address": OpenCommandAddress(); break;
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
            case "fold": ToggleFold(); break;
            case "save": Run(SavePage()); break;
            case "inspect": CurrentCore()?.OpenDevToolsWindow(); break;
            case "reload": OnReloadClick(this, new RoutedEventArgs()); break;
            case "reloadorigin": if (tab is not null) Run(_pages.ReloadFromOriginAsync(tab)); break;
            case "back": CurrentCore()?.GoBack(); break;
            case "forward": CurrentCore()?.GoForward(); break;
            case "pasteandgo": Run(PasteAndGo()); break;
            case "hide": Run(TogglePicker()); break;
            case "hidden": OpenHidden(); break;
            case "reader": Run(ToggleReader()); break;
            case "pip": Run(TogglePictureInPicture()); break;
            case "peekclose": ClosePeek(); break;
            case "peekopen": OpenPeekAsTab(); break;
            case "nextspace": SwitchSpaceBy(1); break;
            case "previousspace": SwitchSpaceBy(-1); break;
            case "newspace": NewSpace(); break;
            case "split": SplitWithNewTab(); break;
            case "unsplit": if (tab is not null) Unsplit(tab); break;
            case "swapsplit": if (tab is not null) SwapSplit(tab); break;
            case "leftpane": if (tab?.Partner is { } l) _tabs.Select(tab.IsSplitLeft ? tab : l); break;
            case "rightpane": if (tab?.Partner is { } r) _tabs.Select(tab.IsSplitLeft ? r : tab); break;
            case "mutetab": if (tab is not null) ToggleMute(tab); break;
            case "bookmark": ToggleBookmark(); break;
            case "bookmarks": OpenBookmarks(); break;
            case "downloads": OpenDownloads(); break;
            default:
                if (id.StartsWith("space", StringComparison.Ordinal) && int.TryParse(id[5..], out var s))
                {
                    if (s - 1 < _spaces.Count) SwitchSpace(_spaces[s - 1]);
                }
                else if (id.StartsWith("tab", StringComparison.Ordinal) && int.TryParse(id[3..], out var n))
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
        _tabs.Selected is { } t && Domains.IsWeb(t.Url) && t.HasView ? t : null;

    async Task TogglePicker()
    {
        CloseOverlays();
        if (WebTab() is not { } tab) { ShowNotice("Open a page first, then pick what to hide."); return; }
        _pages.Focus(tab);
        var result = await _pages.TogglePickerAsync(tab);
        if (result.StartsWith("error", StringComparison.Ordinal))
        {
            App.Debug("picker: " + result);
            ShowNotice("Picking doesn't work on this page.");
        }
    }

    /// The site's rules changed: rebuild its page script first, then reload, so the
    /// reload can't pick up the old one.
    Task ReloadWithNewRules(Tab tab) => _pages.ReloadAsync(tab);

    void OnHidePicked(Tab tab, string selector)
    {
        var host = Domains.HostOf(tab.PageUrl);
        if (!_state.Hidden.Add(host, selector, DateTime.UtcNow)) return;
        _pages.ApplyHidden(tab);
        ShowNotice($"Hidden on {HiddenElements.Key(host)}, now and next time." + (KeyHints.Of("hidden") is { Length: > 0 } key ? $" {key} to undo." : ""));
    }

    void OpenHidden()
    {
        if (WebTab() is not { } tab) { ShowNotice("Open a page to see what's hidden on it."); return; }
        ShowPanel(HiddenView, () => HiddenView.Open(_state.Hidden, Domains.HostOf(tab.PageUrl)));
    }

    async Task ToggleReader()
    {
        CloseOverlays();
        if (WebTab() is not { } tab) return;
        var result = await _pages.ToggleReaderAsync(tab, _state.Settings.Reader);
        if (result == "none") ShowNotice("There's no article on this page to read.");
        else if (result.StartsWith("error", StringComparison.Ordinal) || result.Length == 0)
        {
            App.Debug("reader: " + (result.Length == 0 ? "no result" : result));
            ShowNotice("Reading mode doesn't work on this page.");
        }
        _pages.Focus(tab);
    }

    async Task TogglePictureInPicture()
    {
        if (WebTab() is not { } tab) return;
        var result = await _pages.TogglePictureInPictureAsync(tab);
        if (result == "none")
            ShowNotice("No video on this page to float. A video in an embedded player can't be floated yet.");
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
        ShowNotice(added ? "Bookmarked." + (KeyHints.Of("bookmarks") is { Length: > 0 } key ? $" {key} lists your bookmarks." : "") : "Bookmark removed.");
        if (added && StarButton.Visibility == Visibility.Visible) Motion.Pulse(StarButton, 1.3f);
    }

    void UpdateStar()
    {
        var tab = _tabs.Selected;
        bool web = tab is not null && Domains.IsWeb(tab.Url);
        StarButton.Visibility = web ? Visibility.Visible : Visibility.Collapsed;
        if (!web) return;
        bool marked = _state.Bookmarks.Find(tab!.Url) is not null;
        StarButton.Content = marked ? "" : ""; // filled : outline star
        StarButton.Foreground = Palette.Brush(marked ? "TextBrush" : "IconBrush", ChromeTheme);
        ToolTipService.SetToolTip(StarButton, KeyHints.With(marked ? "Remove bookmark" : "Bookmark this page", "bookmark"));
    }

    void OnStarClick(object sender, RoutedEventArgs e) => ToggleBookmark();
    void OnBookmarksClick(object sender, RoutedEventArgs e) => OpenBookmarks();
    void OnDownloadsClick(object sender, RoutedEventArgs e) => OpenDownloads();

    void OpenBookmarks()
    {
        ShowPanel(BookmarksView, () => BookmarksView.Open(_state.Bookmarks));
    }

    void OpenDownloads()
    {
        ShowPanel(DownloadsView, () => DownloadsView.Open(_pages.Downloads));
    }

    /// The download card at the foot of the side is on screen: the side is out, at full size.
    bool DownloadCardSeen => SidebarFoot.Visibility == Visibility.Visible
                             && !_state.Settings.SidebarFolded && !_state.Settings.TabsOnTop;

    /// Opens an address from a panel: in the empty tab in front, else a new tab.
    void OpenFromPanel(string url)
    {
        CloseOverlays();
        var tab = _tabs.Selected is { Url.Length: 0 } empty ? empty : _tabs.Add(new Tab(url));
        Run(Go(tab, url));
    }

    /// An address in a new tab after the one in front, which stays in front (the
    /// "Go to tab" button offers the new one). It loads when you go to it.
    void OpenInBackground(string url) =>
        AddInBackground(new Tab(url) { Icon = IconCache.Load(Domains.HostOf(url)) }, _tabs.Selected is { IsPinned: false } s ? s : null);

    Debounce? _noticeAway;

    // ================================================================ zoom

    int _chipZoom = 100;

    /// The chip in the field shows the page's zoom while it isn't 100%.
    void UpdateZoomChip()
    {
        // The field's own text colour, on a faint tint of it: readable on the glass up
        // top in either theme, where the window's light keycap washed it out.
        var theme = AddressBig ? Root.ActualTheme : ChromeTheme;
        bool dark = theme == ElementTheme.Dark;
        ZoomChipText.Foreground = Palette.Brush("TextBrush", theme);
        ZoomChip.Background = new SolidColorBrush(dark ? Windows.UI.Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)
                                                       : Windows.UI.Color.FromArgb(0x12, 0x00, 0x00, 0x00));
        int zoom = _tabs.Selected is { } t && Domains.IsWeb(t.Url) ? t.Zoom : 100;
        if (zoom == _chipZoom) return;
        bool was = _chipZoom != 100;
        _chipZoom = zoom;
        if (zoom == 100)
        {
            if (was) _ = Motion.Close(ZoomChip, e => Motion.Unpop(e));
            return;
        }
        if (!was)
        {
            ZoomChipText.Text = zoom + "%";
            _ = Motion.Open(ZoomChip, e => Motion.Pop(e, 0, 0.6f));
            return;
        }
        // Another level: the number changes over a quick cross-fade.
        _ = SwapText(ZoomChipText, zoom + "%");
    }

    static async Task SwapText(TextBlock text, string to)
    {
        if (!Motion.On) { text.Text = to; return; }
        await Motion.FadeIn(text, 90, 0, 1, 0);
        text.Text = to;
        await Motion.FadeIn(text, 160, 0, 0, 1);
    }

    Debounce? _zoomBubbleAway;
    CancellationTokenSource? _zoomCount;
    int _bubbleZoom = 100;

    /// For a moment, the zoom in large type near the top of the page, counting to the new level.
    void ShowZoomBubble(int percent)
    {
        ZoomBubbleIcon.Glyph = percent >= _bubbleZoom ? "" : ""; // zoom in : zoom out
        int from = Motion.IsShown(ZoomBubble) ? _bubbleZoom : percent;
        _bubbleZoom = percent;
        if (!Motion.IsShown(ZoomBubble))
        {
            ZoomBubbleText.Text = percent + "%";
            _ = Motion.Open(ZoomBubble, e => Motion.FadeUp(e, 0, -10, 300));
        }
        else
        {
            Motion.Pulse(ZoomBubbleText, 1.08f);
            _ = CountTo(from, percent);
        }
        _zoomBubbleAway ??= new Debounce(DispatcherQueue, 1200, () => _ = Motion.Close(ZoomBubble, e => Motion.FadeOut(e, 260)));
        _zoomBubbleAway.Poke();
    }

    async Task CountTo(int from, int to)
    {
        _zoomCount?.Cancel();
        var cancel = (_zoomCount = new CancellationTokenSource()).Token;
        if (!Motion.On || from == to) { ZoomBubbleText.Text = to + "%"; return; }
        const int Steps = 8;
        for (int i = 1; i <= Steps && !cancel.IsCancellationRequested; i++)
        {
            double t = 1 - Math.Pow(1 - i / (double)Steps, 3); // ease out
            ZoomBubbleText.Text = (int)Math.Round(from + (to - from) * t) + "%";
            await Task.Delay(18);
        }
    }

    /// A few words at the foot of the page, for as long as they take to read.
    void ShowNotice(string text, int forMs = 4000)
    {
        NoticeText.Text = text;
        if (!Motion.IsShown(Notice)) _ = Motion.Open(Notice, e => Motion.FadeUp(e, 0, 10, 320));
        // It goes that long after the last one.
        _noticeAway?.Cancel();
        _noticeAway = new Debounce(DispatcherQueue, forMs, () => _ = Motion.Close(Notice, e => Motion.FadeOut(e, 240)));
        _noticeAway.Poke();
    }

    bool _toldWhatWasLost;

    /// Once a launch, if any of Dungaw's files couldn't be read: which, and whether
    /// its copy took its place. After the welcome or What's new, which would cover it.
    void TellWhatWasLost()
    {
        if (_toldWhatWasLost || _state.LoadReport.Notice is not { } text) return;
        _toldWhatWasLost = true;
        ShowNotice(text, 12_000);
    }

    // ================================================================ overlays

    void SetUpPanels()
    {
        _state.Bookmarks.Changed += UpdateStar;
        _state.Bookmarks.Changed += FillBookmarksBar;
        SetUpNowPlaying();

        _pages.Downloads.Load();
        _pages.DownloadOnlyTab += tab =>
        {
            if (tab.IsPinned || _tabs.Count <= 1) return;
            DispatcherQueue.TryEnqueue(() => _tabs.Close(tab));
        };
        DownloadCard.Attach(_pages.Downloads);
        SetUpDownloadAsk();
        DownloadCard.ListRequested += OpenDownloads;
        DownloadCard.RestartRequested += item => { if (CurrentCore() is { } core) core.Navigate(item.Url); };
        // The card says so itself where it can be seen.
        _pages.Downloads.Finished += item =>
        {
            if (!DownloadCardSeen)
                ShowNotice($"Downloaded {item.FileName}." + (KeyHints.Of("downloads") is { Length: > 0 } key ? $" {key} shows downloads." : ""));
        };
    }

    void OpenWelcome() => OpenWelcome(atLaunch: false);

    /// The welcome, filling the window. After an update it comes instead of What's new,
    /// and offers it on its last screen.
    void OpenWelcome(bool atLaunch)
    {
        CloseOverlays();
        _notesAfterWelcome = !atLaunch ? []
            : ReleaseNotes.ToShow(WhatsNewPanel.Bundled, _state.Settings.SeenVersion, AppInfo.Version, !_state.Settings.UsedBefore);
        // The window's own buttons stay within reach, over it.
        Canvas.SetZIndex(WindowButtons, 35);
        WelcomeView.Open(atLaunch, _notesAfterWelcome.Count > 0 ? AppInfo.Version : null);
        ShowUpdateBanner();
    }

    IReadOnlyList<Release> _notesAfterWelcome = [];

    /// The first launch after an update: what's new since the version last seen,
    /// once. The welcome, when it shows, comes instead, and notes the version as seen.
    /// DUNGAW_WHATS_NEW shows it on any launch, as if updated from the version it
    /// names (or from before the card existed), for whoever is working on it.
    async void ShowWhatsNewIfUpdated()
    {
        var pretend = Environment.GetEnvironmentVariable("DUNGAW_WHATS_NEW");
        bool forced = pretend is { Length: > 0 };
        var from = !forced ? _state.Settings.SeenVersion
            : ReleaseNotes.VersionOf(pretend) is not null ? pretend : null;

        var notes = ReleaseNotes.ToShow(WhatsNewPanel.Bundled, from, AppInfo.Version, _state.FirstRun && !forced);
        if (notes.Count == 0) { MarkVersionSeen(); TellWhatWasLost(); return; }
        // A moment for the window and its tabs to settle first.
        await Motion.Wait(700, 200);
        if (WelcomeUp) return;
        CloseOverlays();
        WhatsNewView.Open(notes, from, afterUpdate: true);
    }

    void MarkVersionSeen()
    {
        if (_state.Settings.SeenVersion == AppInfo.Version) return;
        _state.Settings.SeenVersion = AppInfo.Version;
        _state.SettingsChanged();
    }

    void OpenSwitcher()
    {
        ShowPanel(SwitcherPanel, () => SwitcherPanel.Open(_tabs.All.ToList(), _tabs.Selected));
    }

    void OpenHistory()
    {
        ShowPanel(HistoryView, () => HistoryView.Open());
    }

    void OpenSettings()
    {
        ShowPanel(SettingsView, () => SettingsView.Open());
    }

    /// A panel over the window, in place of any other: the scrim stays, the panel rises in.
    void ShowPanel(FrameworkElement panel, Action open)
    {
        // A solid card in the window: nothing of the page is pictured under it.
        CloseOverlays(keepScrim: true);
        // Nothing stays out over it: the side at the edge (its settings button opens one), the suggestions.
        if (AddressBox.IsSuggestionListOpen) AddressBox.IsSuggestionListOpen = false;
        if (_sidebarAtEdge && !_sidebarLeaving) SlideSidebarAway();
        ShowScrim();
        open();
        EnterPanel(panel);
    }

    void CloseOverlays() => CloseOverlays(keepScrim: false);

    /// Whatever panel is open goes; keepScrim when another is about to take its place.
    void CloseOverlays(bool keepScrim)
    {
        bool wasOpen = Motion.IsShown(Scrim);
        ClosePanels(keepScrim);
        if (!wasOpen || keepScrim || _tabs.Selected is not { } tab) return;
        // The keyboard goes back to the page, or on a blank tab to its field (not to
        // whatever button happens to be first).
        if (tab.Url.Length > 0) _pages.Focus(tab); else FocusAddress();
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

}
