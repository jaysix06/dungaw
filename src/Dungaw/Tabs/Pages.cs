using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Dungaw.Shield;
using Dungaw.Store;

namespace Dungaw.Tabs;

/// The page views behind the tabs: one WebView2 per tab, made the first time the
/// tab is shown, all sharing one engine environment. Only the tab in front is visible.
public sealed class Pages
{
    readonly Grid _host;
    readonly AppState _state;
    readonly ShieldService _shield;
    readonly Dictionary<Tab, WebView2> _views = [];
    readonly Dictionary<Tab, Task<WebView2>> _creating = [];
    readonly HashSet<CoreWebView2Profile> _profiles = [];
    readonly string _nonce = Guid.NewGuid().ToString("N");
    Task<CoreWebView2Environment>? _environment;

    /// A shortcut pressed while a page had the keyboard ("close", "newtab", ...).
    public event Action<Tab, string>? Command;
    /// A page asked for a new window (a link with target=_blank, window.open):
    /// return the new tab for it.
    public Func<Tab, bool, Tab>? OpenPopupTab { get; set; }
    public event Action<bool>? FullScreenChanged;

    public Pages(Grid host, AppState state, ShieldService shield)
    {
        _host = host;
        _state = state;
        _shield = shield;
        _shield.Updated += OnRulesUpdated;
    }

    Task<CoreWebView2Environment> EnvironmentAsync() =>
        _environment ??= CoreWebView2Environment.CreateWithOptionsAsync(
            null, AppInfo.PathFor("WebView"), new CoreWebView2EnvironmentOptions()).AsTask();

    public WebView2? ViewOf(Tab tab) => _views.GetValueOrDefault(tab);
    public CoreWebView2? CoreOf(Tab tab) => ViewOf(tab)?.CoreWebView2;

    /// Brings tab to the front, making its page view (and loading its address) if
    /// this is the first time.
    public async Task ShowAsync(Tab? tab)
    {
        foreach (var (t, v) in _views) v.Visibility = t == tab ? Visibility.Visible : Visibility.Collapsed;
        if (tab is null || tab.Url.Length == 0) return;
        var view = await EnsureAsync(tab, navigate: true);
        if (_views.ContainsKey(tab) && tab.IsSelected) view.Visibility = Visibility.Visible;
    }

    public async Task NavigateAsync(Tab tab, string url)
    {
        bool fresh = !_views.ContainsKey(tab);
        tab.Url = url;
        var view = await EnsureAsync(tab, navigate: true);
        if (!fresh) view.CoreWebView2.Navigate(url);
        if (tab.IsSelected) view.Visibility = Visibility.Visible;
    }

    public void Focus(Tab tab) => ViewOf(tab)?.Focus(FocusState.Programmatic);

    public void Remove(Tab tab)
    {
        if (!_views.Remove(tab, out var view)) return;
        // A private tab's profile ends with it.
        if (tab.IsPrivate && view.CoreWebView2?.Profile is { } profile) _profiles.Remove(profile);
        _host.Children.Remove(view);
        view.Close();
    }

    Task<WebView2> EnsureAsync(Tab tab, bool navigate)
    {
        if (_views.TryGetValue(tab, out var existing)) return Task.FromResult(existing);
        if (_creating.TryGetValue(tab, out var pending)) return pending;
        var task = CreateAsync(tab, navigate);
        _creating[tab] = task;
        return task;
    }

    async Task<WebView2> CreateAsync(Tab tab, bool navigate)
    {
        try
        {
            var environment = await EnvironmentAsync();
            // Made visible from the start when its tab is in front: a WebView2
            // created collapsed can stay blank after it is shown.
            var view = new WebView2 { Visibility = tab.IsSelected ? Visibility.Visible : Visibility.Collapsed };
            if (tab.IsSelected)
                foreach (var other in _views.Values) other.Visibility = Visibility.Collapsed;
            _host.Children.Add(view);
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.ProfileName = tab.ProfileName;
            options.IsInPrivateModeEnabled = tab.IsPrivate;
            await view.EnsureCoreWebView2Async(environment, options);
            await ConfigureAsync(tab, view.CoreWebView2, environment);
            _views[tab] = view;
            tab.HasView = true;
            if (navigate && tab.Url.Length > 0) view.CoreWebView2.Navigate(tab.Url);
            return view;
        }
        finally
        {
            _creating.Remove(tab);
        }
    }

    async Task ConfigureAsync(Tab tab, CoreWebView2 core, CoreWebView2Environment environment)
    {
        var settings = core.Settings;
        settings.IsStatusBarEnabled = true;
        settings.IsSwipeNavigationEnabled = true;
        // Passwords and form entries are saved by the engine, encrypted for this
        // Windows account - never for a private tab.
        settings.IsPasswordAutosaveEnabled = !tab.IsPrivate;
        settings.IsGeneralAutofillEnabled = !tab.IsPrivate;

        if (_profiles.Add(core.Profile))
        {
            core.Profile.PreferredTrackingPreventionLevel = CoreWebView2TrackingPreventionLevel.Balanced;
            core.Profile.PreferredColorScheme = ColorScheme;
        }

        // For checking the blocker by hand: with DUNGAW_TEST_PAGES set to a folder,
        // https://pages.dungaw.test/ serves it. Local addresses won't do, because
        // the lists switch generic hiding off on localhost.
        if (Environment.GetEnvironmentVariable("DUNGAW_TEST_PAGES") is { Length: > 0 } testPages
            && Directory.Exists(testPages))
            core.SetVirtualHostNameToFolderMapping("pages.dungaw.test", testPages,
                CoreWebView2HostResourceAccessKind.Allow);

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, e) => _shield.OnRequest(tab, e, environment);

        await core.AddScriptToExecuteOnDocumentCreatedAsync(BridgeScript());
        tab.SharedScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(_shield.SharedScript());

        core.NavigationStarting += async (_, e) =>
        {
            tab.PendingTopUri = e.Uri;
            tab.PageUrl = e.Uri;
            tab.IsLoading = true;
            if (!e.IsRedirected) tab.BlockedCount = 0;
            tab.Exemption = _shield.ExemptionsFor(e.Uri);
            // Registered before the page's document exists (it waits on the
            // network), so its rules are there before the first frame.
            var previous = tab.PageScriptId;
            tab.PageScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
                _shield.PageScript(e.Uri, tab.Exemption));
            if (previous is not null) core.RemoveScriptToExecuteOnDocumentCreated(previous);
        };
        core.SourceChanged += (_, _) => tab.Url = core.Source;
        core.DocumentTitleChanged += (_, _) =>
        {
            tab.Title = core.DocumentTitle;
            if (!tab.IsPrivate) _state.History.UpdateTitle(core.Source, core.DocumentTitle);
        };
        core.HistoryChanged += (_, _) =>
        {
            tab.CanGoBack = core.CanGoBack;
            tab.CanGoForward = core.CanGoForward;
        };
        core.NavigationCompleted += (_, e) =>
        {
            tab.IsLoading = false;
            tab.PendingTopUri = null;
            if (e.IsSuccess && !tab.IsPrivate)
                _state.History.Record(core.Source, core.DocumentTitle, DateTime.UtcNow);
        };
        core.FaviconChanged += async (_, _) =>
        {
            try
            {
                var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                var icon = await IconCache.FromStreamAsync(stream, Domains.HostOf(core.Source), keep: !tab.IsPrivate);
                if (icon is not null) tab.Icon = icon;
            }
            catch (Exception) { /* a page without a usable icon keeps its letter */ }
        };
        core.NewWindowRequested += (sender, e) =>
        {
            // Pop-ups nobody clicked for are refused, as in other browsers.
            if (!e.IsUserInitiated || OpenPopupTab is null) { e.Handled = true; return; }
            var deferral = e.GetDeferral();
            var popup = OpenPopupTab(tab, true);
            _ = AttachPopupAsync(popup, e, deferral);
        };
        core.ContainsFullScreenElementChanged += (_, _) => FullScreenChanged?.Invoke(core.ContainsFullScreenElement);
        core.WebMessageReceived += (_, e) => OnMessage(tab, core, e);
        core.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) core.Reload();
        };
    }

    async Task AttachPopupAsync(Tab popup, CoreWebView2NewWindowRequestedEventArgs e, Windows.Foundation.Deferral deferral)
    {
        try
        {
            var view = await EnsureAsync(popup, navigate: false);
            e.NewWindow = view.CoreWebView2;
            e.Handled = true;
            if (popup.IsSelected) view.Visibility = Visibility.Visible;
        }
        finally
        {
            deferral.Complete();
        }
    }

    // ------------------------------------------------------------ page bridge

    /// Shortcuts that should work while a page has the keyboard. The script
    /// listens before the page's own handlers and tells us which was pressed;
    /// the nonce keeps pages from sending these themselves.
    static readonly Dictionary<string, string> PageKeys = new()
    {
        ["c:l"] = "address", ["c:k"] = "switcher", ["c:t"] = "newtab", ["c:w"] = "close",
        ["cs:t"] = "reopen", ["cs:n"] = "private", ["c:tab"] = "next", ["cs:tab"] = "previous",
        ["c:y"] = "history", ["c:h"] = "history", ["cs:c"] = "copyurl", ["cs:s"] = "layout",
        ["c:s"] = "fold", ["c:,"] = "settings", ["c:d"] = "duplicate",
        ["c:1"] = "tab1", ["c:2"] = "tab2", ["c:3"] = "tab3", ["c:4"] = "tab4", ["c:5"] = "tab5",
        ["c:6"] = "tab6", ["c:7"] = "tab7", ["c:8"] = "tab8", ["c:9"] = "tab9",
    };

    string BridgeScript()
    {
        var keys = JsonSerializer.Serialize(PageKeys);
        return $$"""
            (() => {
              if (window.top !== window || !window.chrome || !chrome.webview) return;
              const post = chrome.webview.postMessage.bind(chrome.webview);
              const n = '{{_nonce}}';
              const keys = {{keys}};
              addEventListener('keydown', e => {
                if (!e.ctrlKey || e.metaKey) return;
                const id = keys[(e.ctrlKey ? 'c' : '') + (e.shiftKey ? 's' : '') + (e.altKey ? 'a' : '') + ':' + e.key.toLowerCase()];
                if (!id) return;
                e.preventDefault();
                e.stopImmediatePropagation();
                post({ dungaw: n, key: id });
              }, true);
              const check = () => { if (document.__dungawSite !== location.hostname) post({ dungaw: n, css: location.href }); };
              if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', check, { once: true });
              else check();
            })();
            """;
    }

    void OnMessage(Tab tab, CoreWebView2 core, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("dungaw", out var n) || n.GetString() != _nonce) return;
            if (root.TryGetProperty("key", out var key) && key.GetString() is { } id)
                Command?.Invoke(tab, id);
            else if (root.TryGetProperty("css", out var css) && css.GetString() is { } url)
                // The page's own rules missed it (it loaded before they were in place).
                _ = core.ExecuteScriptAsync(_shield.PageScript(url, tab.Exemption));
        }
        catch (JsonException) { }
    }

    // ------------------------------------------------------------ app-wide changes

    async void OnRulesUpdated()
    {
        var script = _shield.SharedScript();
        foreach (var (tab, view) in _views.ToList())
        {
            var core = view.CoreWebView2;
            if (core is null) continue;
            var previous = tab.SharedScriptId;
            tab.SharedScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            if (previous is not null) core.RemoveScriptToExecuteOnDocumentCreated(previous);
        }
    }

    CoreWebView2PreferredColorScheme ColorScheme => _state.Settings.Theme switch
    {
        Theme.Light => CoreWebView2PreferredColorScheme.Light,
        Theme.Dark => CoreWebView2PreferredColorScheme.Dark,
        _ => CoreWebView2PreferredColorScheme.Auto,
    };

    public void ApplyTheme()
    {
        foreach (var profile in _profiles.ToList())
        {
            try { profile.PreferredColorScheme = ColorScheme; }
            catch (System.Runtime.InteropServices.COMException) { _profiles.Remove(profile); } // already closed
        }
    }

    /// Clears what the engine keeps for browsing: cache, cookies, site data.
    public async Task ClearBrowsingDataAsync()
    {
        var profile = _profiles.FirstOrDefault(p => !p.IsInPrivateModeEnabled);
        if (profile is not null) { await profile.ClearBrowsingDataAsync(); return; }

        // No page has opened yet this time, but last time's cookies are still on
        // disk: open the profile with a page view nobody sees, clear it, close it.
        var environment = await EnvironmentAsync();
        var view = new WebView2 { Visibility = Visibility.Collapsed };
        _host.Children.Add(view);
        try
        {
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.ProfileName = "default";
            await view.EnsureCoreWebView2Async(environment, options);
            await view.CoreWebView2.Profile.ClearBrowsingDataAsync();
        }
        finally
        {
            _host.Children.Remove(view);
            view.Close();
        }
    }
}
