using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Dungaw.Extensions;
using Dungaw.Tabs;
using Microsoft.Windows.Storage.Pickers;

namespace Dungaw;

// The extensions button and its flyout, and pinned extensions' popups.
public sealed partial class MainWindow
{
    ExtensionManager? _extensions;
    ExtensionManager Extensions => _extensions ??= new ExtensionManager(_pages, _state);

    async void OnExtensionsClick(object sender, RoutedEventArgs e) => await ShowExtensionsFlyoutAsync();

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
        catch (Exception ex) { App.WriteCrash(ex); ShowNotice("Extensions aren't available: " + ex.Message); return; }

        var panel = new StackPanel { Spacing = 8, Width = 330 };
        panel.Children.Add(new TextBlock { Text = "Extensions", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 15 });
        if (list.Count == 0)
            panel.Children.Add(Muted("None yet. Paste a Chrome Web Store link below."));
        var flyout = new Flyout { Placement = FlyoutPlacementMode.TopEdgeAlignedRight };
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
            var more = new Button { Content = "", FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"), Padding = new Thickness(8, 4, 8, 4) };
            var menu = new MenuFlyout();
            void Item(string label, Func<Task> act)
            {
                var item = new MenuFlyoutItem { Text = label };
                item.Click += async (_, _) =>
                {
                    flyout.Hide();
                    try { await act(); }
                    catch (Exception ex) { ShowNotice(ex.Message); }
                    RefreshPinnedExtensions();
                };
                menu.Items.Add(item);
            }
            if (ext.PopupUrl is not null) Item("Open", () => { OpenExtensionPopup(ext, ExtensionsButton); return Task.CompletedTask; });
            Item(ext.Pinned ? "Unpin from the sidebar" : "Pin to the sidebar", () => { Extensions.SetPinned(ext.Id, !ext.Pinned); return Task.CompletedTask; });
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
                statusText.Text = ex.Message;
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
                statusText.Text = ex.Message;
            }
        };
        panel.Children.Add(link);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { add, unpacked } });
        panel.Children.Add(statusText);
        panel.Children.Add(Muted("Extensions run on Edge's engine, which supports most but not all of what they use in Chrome."));
        flyout.Content = panel;
        flyout.ShowAt(ExtensionsButton);
    }

    /// The pinned extensions' buttons beside the puzzle.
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
        var flyout = new Flyout { Content = layout, Placement = FlyoutPlacementMode.TopEdgeAlignedRight };
        close.Click += (_, _) => flyout.Hide();
        Microsoft.UI.Xaml.Controls.WebView2? view = null;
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
        flyout.ShowAt(anchor);
        try
        {
            view = await _pages.ExtensionPopupAsync(host, ext.PopupUrl);
            // window.close() from the popup (Bitwarden's, after it pops out) puts it away.
            view.CoreWebView2.WindowCloseRequested += (_, _) => DispatcherQueue.TryEnqueue(() => flyout.Hide());
            FitToPage(view, host, Math.Max(380, Root.ActualWidth - 120), Math.Max(400, Root.ActualHeight - 120));
        }
        catch (Exception ex) { App.WriteCrash(ex); flyout.Hide(); ShowNotice($"Couldn't open {ext.Name}."); }
    }

    // ------------------------------------------------------------ extension windows

    Microsoft.UI.Xaml.Controls.WebView2? _extensionWindow;
    Flyout? _extensionPopup;

    /// An extension's pop-up window, in a panel sized as it asked (within the window).
    async void OnExtensionWindowRequested(Tab opener,
        Microsoft.Web.WebView2.Core.CoreWebView2NewWindowRequestedEventArgs e, Windows.Foundation.Deferral deferral)
    {
        CloseExtensionWindow();
        var f = e.WindowFeatures;
        double maxW = Math.Max(320, Root.ActualWidth - 80), maxH = Math.Max(300, Root.ActualHeight - 80);
        ExtensionWindowCard.Width = Math.Clamp(f.HasSize && f.Width > 0 ? f.Width : 420, 320, maxW);
        ExtensionWindowCard.Height = Math.Clamp(f.HasSize && f.Height > 0 ? f.Height + 40 : 620, 300, maxH);
        ExtensionWindowTitle.Text = "";
        ExtensionWindowOverlay.Visibility = Visibility.Visible;
        var view = await _pages.HostExtensionWindowAsync(opener, ExtensionWindowHost, e, deferral,
            () => DispatcherQueue.TryEnqueue(CloseExtensionWindow));
        if (view is null) { ExtensionWindowOverlay.Visibility = Visibility.Collapsed; return; }
        _extensionWindow = view;
        // Popping out of the toolbar popup: the popup goes, as in Chrome.
        _extensionPopup?.Hide();
        view.CoreWebView2.DocumentTitleChanged += (_, _) => ExtensionWindowTitle.Text = view.CoreWebView2.DocumentTitle;
        FitToPage(view, ExtensionWindowCard, maxW, maxH);
        view.Focus(FocusState.Programmatic);
    }

    void CloseExtensionWindow()
    {
        ExtensionWindowOverlay.Visibility = Visibility.Collapsed;
        if (_extensionWindow is null) return;
        ExtensionWindowHost.Children.Remove(_extensionWindow);
        _extensionWindow.Close();
        _extensionWindow = null;
    }

    void OnExtensionWindowCloseClick(object sender, RoutedEventArgs e) => CloseExtensionWindow();

    // Clicking outside it puts it away, like the extension's popup.
    void OnExtensionWindowBackgroundTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) => CloseExtensionWindow();

    /// Sizes box (which holds view) to the page, as Chrome does for extension popups:
    /// wider for a page made for a set width (Bitwarden's can be 480 or more, which
    /// would be cut off), narrower for one whose body stops short of the edge. Only
    /// ever taller. Measured again as the page draws, since extension pages build
    /// themselves after they load.
    void FitToPage(Microsoft.UI.Xaml.Controls.WebView2 view, FrameworkElement box, double maxW, double maxH)
    {
        async Task Fit()
        {
            if (view.CoreWebView2 is null || view.ActualWidth <= 0) return;
            string json;
            try
            {
                // How wide the page wants to be: past the edge if it overflows, or where
                // its body ends if that's a set width short of the edge.
                json = await view.CoreWebView2.ExecuteScriptAsync("""
                    (() => { const d = document.documentElement, b = document.body;
                      const r = b ? b.getBoundingClientRect() : { right: d.clientWidth };
                      const m = b ? parseFloat(getComputedStyle(b).marginRight) || 0 : 0;
                      return [Math.max(d.scrollWidth > d.clientWidth ? d.scrollWidth : 0, r.right + m), d.scrollHeight]; })()
                    """);
            }
            catch (Exception) { return; } // closed meanwhile
            var size = System.Text.Json.JsonSerializer.Deserialize<double[]>(json);
            if (size is not { Length: 2 } || size[0] < 200) return;
            double moreW = Math.Ceiling(size[0] - view.ActualWidth), moreH = Math.Ceiling(size[1] - view.ActualHeight);
            double width = double.IsNaN(box.Width) ? box.ActualWidth : box.Width;
            double height = double.IsNaN(box.Height) ? box.ActualHeight : box.Height;
            if (Math.Abs(moreW) > 2) box.Width = Math.Clamp(width + moreW, 300, maxW);
            if (moreH > 0) box.Height = Math.Min(height + moreH, maxH);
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
            Text = ext.Name.Length > 0 ? ext.Name[..1].ToUpperInvariant() : "?", Width = size,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    static TextBlock Muted(string text) => new()
    {
        Text = text, FontSize = 12, Foreground = (Brush)Application.Current.Resources["MutedTextBrush"],
    };
}
