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

    /// Every download, from every tab, in Dungaw's own list.
    public Downloads Downloads { get; } = new();
    /// A tab whose only navigation so far was a download.
    public event Action<Tab>? DownloadOnlyTab;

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

    readonly HashSet<Tab> _keptForDownloads = [];
    readonly HashSet<Tab> _closedWhileDownloading = [];

    public void Remove(Tab tab)
    {
        if (_keptForDownloads.Contains(tab) && _views.TryGetValue(tab, out var downloading))
        {
            downloading.Visibility = Visibility.Collapsed;
            _closedWhileDownloading.Add(tab);
            return;
        }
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

        tab.BridgeScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(BridgeScript());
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
        core.ContentLoading += (_, _) => tab.HasContent = true;
        core.DownloadStarting += (_, e) =>
        {
            var op = e.DownloadOperation;
            Downloads.Track(e, tab.IsPrivate);
            if (tab.HasContent) return;
            // A tab opened just for this download would stay empty, so it leaves the
            // row; its page view lives on, hidden, until the download is done (closing
            // it would stop the download).
            _keptForDownloads.Add(tab);
            op.StateChanged += (_, _) =>
            {
                if (op.State == CoreWebView2DownloadState.InProgress) return;
                _keptForDownloads.Remove(tab);
                if (_closedWhileDownloading.Remove(tab)) Remove(tab);
            };
            DownloadOnlyTab?.Invoke(tab);
        };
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

    /// Shortcuts that should work while a page has the keyboard, from the command
    /// table: the script listens before the page's own handlers and tells us which
    /// was pressed. Keys are matched by position (KeyboardEvent.code), so they work
    /// on any keyboard layout; the nonce keeps pages from sending these themselves.
    string BridgeScript()
    {
        var keys = new Dictionary<string, object>();
        foreach (var (command, shortcut) in Commands.CommandTable.Bindings(_state.Settings.Shortcuts))
            if (shortcut.TakenFromPages)
                keys[shortcut.PageId] = new { id = command.Id, t = command.TypingKeys };
        var json = JsonSerializer.Serialize(keys);
        return $$"""
            (() => {
              if (window.top !== window || !window.chrome || !chrome.webview) return;
              const post = chrome.webview.postMessage.bind(chrome.webview);
              const n = '{{_nonce}}';
              const keys = {{json}};
              const editing = el => !!el && (el.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName));
              addEventListener('keydown', e => {
                // Windows reports Ctrl+Alt as AltGr. Leave it to the page only when it
                // types a character there (an accented letter on many layouts).
                const altGrTyping = e.getModifierState('AltGraph') && e.key.length === 1 && e.key.charCodeAt(0) > 127;
                if (!(e.ctrlKey || e.altKey) || e.metaKey || altGrTyping) return;
                const k = keys[(e.ctrlKey ? 'c' : '') + (e.shiftKey ? 's' : '') + (e.altKey ? 'a' : '') + ':' + e.code];
                if (!k || (k.t && editing(document.activeElement))) return;
                e.preventDefault();
                e.stopImmediatePropagation();
                post({ dungaw: n, key: k.id });
              }, true);
              const check = () => { if (document.__dungawSite !== location.hostname) post({ dungaw: n, css: location.href }); };
              if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', check, { once: true });
              else check();
            })();
            """;
    }

    /// Rebuilds the bridge in every page view after shortcuts change (applies to
    /// pages loaded from then on).
    public async Task RefreshShortcutsAsync()
    {
        var script = BridgeScript();
        foreach (var (tab, view) in _views.ToList())
        {
            if (view.CoreWebView2 is not { } core) continue;
            var previous = tab.BridgeScriptId;
            tab.BridgeScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            if (previous is not null) core.RemoveScriptToExecuteOnDocumentCreated(previous);
        }
    }

    /// Something was picked to hide (Ctrl+Shift+H).
    public event Action<Tab, string>? HidePicked;
    /// Reading mode's text size, font or width changed.
    public event Action<ReaderPrefs>? ReaderPrefsChanged;

    void OnMessage(Tab tab, CoreWebView2 core, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("dungaw", out var n)) return;
            var token = n.GetString();
            if (token == _nonce)
            {
                if (root.TryGetProperty("key", out var key) && key.GetString() is { } id)
                    Command?.Invoke(tab, id);
                else if (root.TryGetProperty("css", out var css) && css.GetString() is { } url)
                    // The page's own rules missed it (it loaded before they were in place).
                    _ = core.ExecuteScriptAsync(_shield.PageScript(url, tab.Exemption));
            }
            else if (token == _actionNonce)
            {
                // Scripts Dungaw ran on request (picker, reader) report back; the most a
                // page could do with this token is hide its own elements.
                if (root.TryGetProperty("hide", out var hide) && hide.GetString() is { } selector)
                    HidePicked?.Invoke(tab, selector);
                else if (root.TryGetProperty("reader", out var reader)
                         && reader.Deserialize<ReaderPrefs>(JsonStore.Options) is { } prefs)
                    ReaderPrefsChanged?.Invoke(prefs);
            }
        }
        catch (JsonException) { }
    }

    // ------------------------------------------------------------ page tools

    readonly string _actionNonce = Guid.NewGuid().ToString("N");

    /// Ctrl+Shift+H: start (or stop) picking something to hide. False if the tab has no page.
    public async Task<string> TogglePickerAsync(Tab tab)
    {
        if (CoreOf(tab) is not { } core) return "";
        var picker = PageScripts.Get("picker.js").Replace("__TOKEN__", _actionNonce);
        return await EvaluateAsync(core, Guarded("", picker));
    }

    /// Runs a script in the page through DevTools' Runtime.evaluate: it returns the
    /// value, or the exception's text, where ExecuteScriptAsync can lose both.
    /// userGesture lets the script do what needs a click (picture-in-picture).
    static async Task<string> EvaluateAsync(CoreWebView2 core, string expression, bool userGesture = false)
    {
        var request = JsonSerializer.Serialize(new
        {
            expression,
            userGesture,
            awaitPromise = true,
            returnByValue = true,
        });
        string reply;
        try { reply = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", request); }
        catch (Exception e) { return "error: " + e.Message; }
        using var doc = JsonDocument.Parse(reply);
        var root = doc.RootElement;
        if (root.TryGetProperty("exceptionDetails", out var ex))
        {
            // For whoever is fixing it: with DUNGAW_DEBUG set, keep the script that failed.
            if (Environment.GetEnvironmentVariable("DUNGAW_DEBUG") is { Length: > 0 })
                try { File.WriteAllText(AppInfo.PathFor("failed-script.js"), expression); } catch (IOException) { }
            var text = ex.TryGetProperty("exception", out var exc) && exc.TryGetProperty("description", out var d)
                ? d.GetString() : ex.TryGetProperty("text", out var t) ? t.GetString() : "script failed";
            return "error: " + (text ?? "script failed").Split('\n')[0];
        }
        return root.TryGetProperty("result", out var r) && r.TryGetProperty("value", out var v)
               && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }

    /// Ctrl+Alt+R: reading mode on or off. "open", "closed", "none" (no article) or "" (no page).
    public async Task<string> ToggleReaderAsync(Tab tab, ReaderPrefs prefs)
    {
        if (CoreOf(tab) is not { } core) return "";
        var reader = PageScripts.Get("reader.js")
            .Replace("__TOKEN__", _actionNonce)
            .Replace("__PREFS__", JsonSerializer.Serialize(prefs, JsonStore.Options));
        return await EvaluateAsync(core, Guarded(PageScripts.Get("Readability.js"), reader));
    }

    /// Runs prelude, then the expression script, in one function; an exception comes
    /// back as "error: ..." instead of vanishing.
    static string Guarded(string prelude, string expression) =>
        "(() => { try {\n" + prelude + "\nvar __dungawResult =\n" + expression +
        "\nreturn __dungawResult; } catch (e) { return 'error: ' + (e && e.message || e); } })()";

    /// Ctrl+Shift+P: float the page's video, or bring it back. Run as if from a
    /// click, since picture-in-picture needs one.
    public async Task<string> TogglePictureInPictureAsync(Tab tab)
    {
        if (CoreOf(tab) is not { } core) return "";
        return await EvaluateAsync(core, PageScripts.Get("pip.js"), userGesture: true);
    }

    /// Ctrl+F5: reload, fetching everything from the site again.
    public async Task ReloadFromOriginAsync(Tab tab)
    {
        if (CoreOf(tab) is { } core)
            await core.CallDevToolsProtocolMethodAsync("Page.reload", """{"ignoreCache":true}""");
    }

    /// After hiding or unhiding: what's hidden on the open page, updated in place,
    /// and its page script rebuilt so a reload gets the new list (a quick reload
    /// can run the registered script before NavigationStarting replaces it).
    public void ApplyHidden(Tab tab)
    {
        if (CoreOf(tab) is not { } core || tab.PageUrl.Length == 0) return;
        _ = core.ExecuteScriptAsync(_shield.UserCssScript(Domains.HostOf(tab.PageUrl)));
        _ = RefreshPageScriptAsync(tab);
    }

    /// Re-registers the tab's per-page script for its current page (after a
    /// per-site change: hidden elements, the blocker switched off or on).
    public async Task RefreshPageScriptAsync(Tab tab)
    {
        if (CoreOf(tab) is not { } core || tab.PageUrl.Length == 0) return;
        var previous = tab.PageScriptId;
        tab.PageScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
            _shield.PageScript(tab.PageUrl, tab.Exemption));
        if (previous is not null) core.RemoveScriptToExecuteOnDocumentCreated(previous);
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
