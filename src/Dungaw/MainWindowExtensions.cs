using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Dungaw.Extensions;
using Dungaw.Tabs;
using Microsoft.Windows.Storage.Pickers;

namespace Dungaw;

// Extensions (from the ⋮ menu) and their flyout, and pinned extensions' popups.
public sealed partial class MainWindow
{
    ExtensionManager? _extensions;
    ExtensionManager Extensions => _extensions ??= new ExtensionManager(_pages, _state);

    /// Bitwarden's id in the Chrome Web Store, for the welcome's passwords step.
    const string BitwardenId = "nngceckbapebfimnlniiiahkandclblb";

    async Task<string> AddBitwardenAsync()
    {
        var name = await Extensions.AddFromStoreAsync(BitwardenId);
        if (!_state.Settings.PinnedExtensions.Contains(BitwardenId)) Extensions.SetPinned(BitwardenId, true);
        RefreshPinnedExtensions();
        return name;
    }

    async Task<bool> HasBitwardenAsync()
    {
        var listing = Extensions.ListAsync();
        if (await Task.WhenAny(listing, Task.Delay(8000)) != listing) return false;
        return (await listing).Any(e => e.Id == BitwardenId);
    }

    async void OnExtensionsClick(object sender, RoutedEventArgs e)
    {
        // Anything going wrong here is written down and said, not left to end the
        // app: from a click, it ended it before crash.log could be written.
        try { await ShowExtensionsFlyoutAsync(); }
        catch (Exception ex) { App.WriteCrash(ex); ShowNotice("Extensions couldn't open."); }
    }

    async Task ShowExtensionsFlyoutAsync(string? status = null)
    {
        List<ExtensionInfo> list;
        try
        {
            App.Debug("extensions: listing");
            var listing = Extensions.ListAsync();
            if (await Task.WhenAny(listing, Task.Delay(8000)) != listing)
            {
                App.Debug("extensions: listing timed out");
                ShowNotice("Extensions didn't answer. Try again in a moment.");
                return;
            }
            list = await listing;
            App.Debug($"extensions: {list.Count} listed");
        }
        catch (Exception ex) { App.WriteCrash(ex); ShowNotice("Extensions aren't available right now."); return; }

        var panel = new StackPanel { Spacing = 8, Width = 330 };
        panel.Children.Add(new TextBlock { Text = "Extensions", Style = (Style)Application.Current.Resources["PanelTitle"] });
        if (list.Count == 0)
            panel.Children.Add(Muted("None yet. Paste a Chrome Web Store link below."));
        var flyout = Look.GlassLook.Dress(new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
        foreach (var ext in list)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(Icon(ext, 20));
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = ext.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(Muted((ext.Unpacked ? "From a folder · " : "") + (ext.Enabled ? "On" : "Off") +
                                    (ext.Version.Length > 0 ? " · " + ext.Version : "")));
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            // A FontIcon (in the icon font of its own), not the Icons font from the
            // resources: in the published app that came back as something that isn't
            // a FontFamily, and the cast crashed Dungaw as soon as an extension was listed.
            var more = new Button { Content = new FontIcon { Glyph = "\uE712", FontSize = 14 }, Padding = new Thickness(8, 4, 8, 4) };
            var menu = Look.GlassLook.Dress(new MenuFlyout());
            void Item(string label, Func<Task> act)
            {
                var item = new MenuFlyoutItem { Text = label };
                item.Click += async (_, _) =>
                {
                    flyout.Hide();
                    try { await act(); }
                    catch (Exception ex) { ShowNotice(ExtensionManager.Explain(ex)); }
                    RefreshPinnedExtensions();
                };
                menu.Items.Add(item);
            }
            if (ext.PopupUrl is not null) Item("Open", () => { OpenExtensionPopup(ext, MoreButton); return Task.CompletedTask; });
            Item(ext.Pinned ? "Hide its button in the sidebar" : "Show its button in the sidebar", () => { Extensions.SetPinned(ext.Id, !ext.Pinned); return Task.CompletedTask; });
            Item(ext.Enabled ? "Turn off" : "Turn on", () => Extensions.SetEnabledAsync(ext.Id, !ext.Enabled));
            if (ext.Unpacked) Item("Reload", () => Extensions.ReloadAsync(ext.Id));
            menu.Items.Add(new MenuFlyoutSeparator());
            Item("Remove", () => Extensions.RemoveAsync(ext.Id));
            more.Flyout = menu;
            Grid.SetColumn(more, 2);
            row.Children.Add(more);
            panel.Children.Add(row);
        }

        var link = new TextBox { PlaceholderText = "Chrome Web Store link or extension id", Header = "Add" };
        var add = new Button { Content = "Add", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var unpacked = new Button { Content = "Load a folder…" };
        var statusText = Muted(status ?? "");
        statusText.TextWrapping = TextWrapping.Wrap;
        add.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(link.Text)) return;
            add.IsEnabled = false;
            statusText.Text = "Downloading and checking its signature…";
            try
            {
                var name = await Extensions.AddFromStoreAsync(link.Text);
                flyout.Hide();
                RefreshPinnedExtensions();
                await ShowExtensionsFlyoutAsync($"Added {name}.");
            }
            catch (Exception ex) when (ex is CrxException or IOException or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                statusText.Text = ExtensionManager.Explain(ex);
                add.IsEnabled = true;
            }
        };
        unpacked.Click += async (_, _) =>
        {
            // Windows App SDK's picker: the older WinRT one doesn't open in an elevated app.
            var folder = await new FolderPicker(AppWindow.Id).PickSingleFolderAsync();
            if (folder is null) return;
            try
            {
                var name = await Extensions.AddUnpackedAsync(folder.Path);
                flyout.Hide();
                await ShowExtensionsFlyoutAsync($"Loaded {name}. Change it, then choose Reload.");
            }
            catch (Exception ex) when (ex is CrxException or IOException or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                statusText.Text = ExtensionManager.Explain(ex);
            }
        };
        panel.Children.Add(link);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { add, unpacked } });
        panel.Children.Add(statusText);
        var engineNote = Muted("Extensions run on Edge's engine, which supports most but not all of what they use in Chrome.");
        engineNote.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(engineNote);
        flyout.Content = panel;
        ShowFrom(flyout, MoreButton);
    }

    /// The pinned extensions' buttons beside settings.
    async void RefreshPinnedExtensions()
    {
        if (_state.Settings.PinnedExtensions.Count == 0) { PinnedExtensionsPanel.Children.Clear(); return; }
        List<ExtensionInfo> list;
        try { list = await Extensions.ListAsync(); }
        catch (Exception) { return; }
        PinnedExtensionsPanel.Children.Clear();
        foreach (var id in _state.Settings.PinnedExtensions)
        {
            if (list.FirstOrDefault(e => e.Id == id) is not { Enabled: true } ext) continue;
            var button = new Button
            {
                Style = (Style)Application.Current.Resources["QuietButton"], Width = 28, Height = 28,
                Content = Icon(ext, 16),
            };
            ToolTipService.SetToolTip(button, ext.Name);
            button.Click += (_, _) => OpenExtensionPopup(ext, button);
            PinnedExtensionsPanel.Children.Add(button);
        }
    }

    /// An extension's popup, in a flyout with its own page view (WebView2 has no toolbar to host it).
    async void OpenExtensionPopup(ExtensionInfo ext, FrameworkElement anchor)
    {
        if (ext.PopupUrl is null) { ShowNotice($"{ext.Name} has no popup; it works on pages by itself."); return; }
        if (_space.Private) { ShowNotice("Extensions don't run in a private space."); return; }
        // A header with a close button: clicking a page doesn't dismiss a flyout
        // (the click goes to the page's own view), so it needs one.
        var host = new Grid { Width = 380, Height = 560 };
        var close = new Button
        {
            Style = (Style)Application.Current.Resources["QuietButton"], Content = "", FontSize = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        ToolTipService.SetToolTip(close, "Close");
        var header = new Grid { Padding = new Thickness(8, 0, 0, 6) };
        header.Children.Add(new TextBlock { Text = ext.Name, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        header.Children.Add(close);
        var layout = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        layout.Children.Add(header);
        Grid.SetRow(host, 1);
        layout.Children.Add(host);
        // Down from the ⋮ menu at the top of the column, up from a pinned button at
        // its foot; down and in from the right in the toolbar, with tabs across the top.
        bool inToolbar = Look.VisualTree.IsInside(anchor, TopBar);
        var flyout = Look.GlassLook.Dress(new Flyout
        {
            Content = layout,
            Placement = inToolbar ? FlyoutPlacementMode.BottomEdgeAlignedRight
                : anchor == MoreButton ? FlyoutPlacementMode.BottomEdgeAlignedLeft : FlyoutPlacementMode.TopEdgeAlignedRight,
        });
        close.Click += (_, _) => flyout.Hide();
        WebView2? view = null;
        // Clicking back into the page puts the popup away, as in other browsers.
        void PageFocused(object s, RoutedEventArgs a) => flyout.Hide();
        PageHost.GotFocus += PageFocused;
        flyout.Closed += async (_, _) =>
        {
            PageHost.GotFocus -= PageFocused;
            if (view is null) return;
            await _pages.WhenWindowsAnsweredAsync();
            host.Children.Remove(view);
            view.Close();
        };
        flyout.Closed += (_, _) => { if (_extensionPopup == flyout) _extensionPopup = null; };
        _extensionPopup = flyout;
        ShowFrom(flyout, anchor);
        try
        {
            view = await _pages.ExtensionPopupAsync(host, ext.PopupUrl, _space.Profile);
            // window.close() from the popup (Bitwarden's, after it pops out) puts it away.
            view.CoreWebView2.WindowCloseRequested += (_, _) => DispatcherQueue.TryEnqueue(() => flyout.Hide());
            FitToPage(view, host, Math.Max(380, Root.ActualWidth - 120), Math.Max(400, Root.ActualHeight - 120));
        }
        catch (Exception ex) { App.WriteCrash(ex); flyout.Hide(); ShowNotice($"Couldn't open {ext.Name}."); }
    }

    // ------------------------------------------------------------ extension windows

    /// The extension windows open in the panel, the newest last (and on top). An
    /// extension can have more than one going: a passkey sign-in can ask for two
    /// Bitwarden windows at once, and Bitwarden then closes the one it gave up on.
    readonly List<WebView2> _extensionWindows = [];
    Flyout? _extensionPopup;

    /// An extension's pop-up window, in a panel sized as it asked (within the window).
    async void OnExtensionWindowRequested(Tab opener,
        Microsoft.Web.WebView2.Core.CoreWebView2NewWindowRequestedEventArgs e, Windows.Foundation.Deferral deferral)
    {
        var f = e.WindowFeatures;
        double maxW = Math.Max(320, Root.ActualWidth - 80), maxH = Math.Max(300, Root.ActualHeight - 80);
        if (!Look.Motion.IsShown(ExtensionWindowOverlay))
        {
            ExtensionWindowCard.Width = Math.Clamp(f.HasSize && f.Width > 0 ? f.Width : 420, 320, maxW);
            ExtensionWindowCard.Height = Math.Clamp(f.HasSize && f.Height > 0 ? f.Height + 40 : 620, 300, maxH);
            ExtensionWindowTitle.Text = "";
            _ = Look.Motion.Open(ExtensionWindowOverlay, o => Look.Motion.FadeIn(o, 200));
            _ = Look.Motion.Rise(ExtensionWindowCard);
        }
        WebView2? view = null;
        bool closedEarly = false;
        void Closed() => DispatcherQueue.TryEnqueue(() =>
        {
            if (view is null) closedEarly = true;
            else CloseExtensionWindow(view, "by the extension");
        });
        view = await _pages.HostExtensionWindowAsync(opener, ExtensionWindowHost, e, deferral, Closed);
        if (view is null || closedEarly)
        {
            if (view is not null) { ExtensionWindowHost.Children.Remove(view); view.Close(); }
            if (_extensionWindows.Count == 0) CloseExtensionOverlay();
            return;
        }
        _extensionWindows.Add(view);
        App.Debug($"extension window opened ({_extensionWindows.Count} open)");
        // Popping out of the toolbar popup: the popup goes, as in Chrome.
        _extensionPopup?.Hide();
        if (App.DebuggingAlso("CONSOLE"))
        {
            var name = view.CoreWebView2.Source.Split('#')[0];
            name = name[(name.IndexOf("singleActionPopout=", StringComparison.Ordinal) is var i and >= 0 ? i + 19 : 0)..];
            Pages.MirrorConsole(view.CoreWebView2, () => $"ext [{name}]");
        }
        view.CoreWebView2.DocumentTitleChanged += (_, _) => ShowTopExtensionWindow();
        ShowTopExtensionWindow();
        FitToPage(view, ExtensionWindowCard, maxW, maxH);
        view.Focus(FocusState.Programmatic);
    }

    /// The newest window shows; the ones under it wait their turn.
    void ShowTopExtensionWindow()
    {
        if (_extensionWindows.Count == 0) return;
        var top = _extensionWindows[^1];
        foreach (var w in _extensionWindows) w.Visibility = w == top ? Visibility.Visible : Visibility.Collapsed;
        try { ExtensionWindowTitle.Text = top.CoreWebView2?.DocumentTitle ?? ""; }
        catch (Exception) { ExtensionWindowTitle.Text = ""; }
    }

    /// Closes one extension window (the newest if none is named); the panel goes
    /// with the last one.
    void CloseExtensionWindow(WebView2? view = null, string why = "")
    {
        view ??= _extensionWindows.Count > 0 ? _extensionWindows[^1] : null;
        if (view is not null && _extensionWindows.Remove(view))
        {
            ExtensionWindowHost.Children.Remove(view);
            try { view.Close(); } catch (Exception) { /* its page is already gone */ }
            App.Debug($"extension window closed {why} ({_extensionWindows.Count} open)");
        }
        if (_extensionWindows.Count == 0) CloseExtensionOverlay();
        else ShowTopExtensionWindow();
    }

    void CloseExtensionOverlay() => _ = Look.Motion.Close(ExtensionWindowOverlay, o => Look.Motion.FadeOut(o, 180));

    void OnExtensionWindowCloseClick(object sender, RoutedEventArgs e) => CloseExtensionWindow(why: "with its close button");

    // Clicking outside it leaves it be. In Chrome it's a window of its own, which
    // a click on the page doesn't close, and extensions take closing it as a
    // choice: Bitwarden hands a waiting passkey request to Windows Security.
    void OnExtensionWindowBackgroundTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) =>
        _extensionWindows.LastOrDefault()?.Focus(FocusState.Programmatic);


    /// Sizes box (which holds view) to the page, as Chrome does for extension popups:
    /// wider for a page made for a set width (Bitwarden's can be 480 or more, which
    /// would be cut off), narrower for one whose body stops short of the edge. Only
    /// ever taller. Measured again as the page draws, since extension pages build
    /// themselves after they load.
    void FitToPage(WebView2 view, FrameworkElement box, double maxW, double maxH)
    {
        async Task Fit()
        {
            if (view.CoreWebView2 is null || view.ActualWidth <= 0) return;
            string json;
            try
            {
                // The size the page itself asks for: a min-width on the page or its
                // body, or a body set wider (or narrower) than the window. Not what
                // spills past the edge: pages with decorations hanging off the side
                // (Bitwarden's full-page layout) would grow without end.
                json = await view.CoreWebView2.ExecuteScriptAsync("""
                    (() => { const d = document.documentElement, b = document.body;
                      if (!b) return [0, 0];
                      const cd = getComputedStyle(d), cb = getComputedStyle(b), r = b.getBoundingClientRect();
                      const px = v => parseFloat(v) || 0;
                      return [Math.max(px(cd.minWidth), px(cb.minWidth), r.right + px(cb.marginRight)),
                              Math.max(px(cd.minHeight), px(cb.minHeight), r.bottom + px(cb.marginBottom))]; })()
                    """);
            }
            catch (Exception) { return; } // closed meanwhile
            var size = System.Text.Json.JsonSerializer.Deserialize(json, Store.ScriptJson.Default.DoubleArray);
            if (size is not { Length: 2 } || size[0] < 200) return;
            double moreW = Math.Ceiling(size[0] - view.ActualWidth), moreH = Math.Ceiling(size[1] - view.ActualHeight);
            double width = double.IsNaN(box.Width) ? box.ActualWidth : box.Width;
            double height = double.IsNaN(box.Height) ? box.ActualHeight : box.Height;
            // As Chrome does for popups: no wider than 800.
            if (Math.Abs(moreW) > 2) box.Width = Math.Clamp(width + moreW, 300, Math.Min(800, maxW));
            if (moreH > 2) box.Height = Math.Min(height + moreH, maxH);
        }
        async void Again()
        {
            foreach (var wait in new[] { 0, 300, 1000, 2500 })
            {
                if (wait > 0) await Task.Delay(wait);
                await Fit();
            }
        }
        view.CoreWebView2.NavigationCompleted += (_, _) => Again();
        Again();
    }

    static FrameworkElement Icon(ExtensionInfo ext, double size)
    {
        if (ext.IconPath is { } path)
            return new Image { Width = size, Height = size, Source = new BitmapImage(new Uri(path)) };
        return new TextBlock
        {
            Text = ext.Name.Length > 0 ? Tab.LetterOf(ext.Name) : "?", Width = size,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    static TextBlock Muted(string text) => new() { Text = text, Style = (Style)Application.Current.Resources["CaptionText"] };
}
