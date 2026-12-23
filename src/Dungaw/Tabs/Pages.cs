using System.Text.Json;
using System.Text.Json.Nodes;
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
    readonly Dictionary<Tab, Task<WebView2?>> _creating = [];
    /// Tabs closed while their page view was still being made: it goes as soon as it's there.
    readonly HashSet<Tab> _closedWhileMaking = [];
    readonly HashSet<CoreWebView2Profile> _profiles = [];
    readonly string _nonce = Guid.NewGuid().ToString("N");
    Task<CoreWebView2Environment>? _environment;

    /// The connection Dungaw opened with (Settings › Connection): the engine waits
    /// for it before it starts.
    public required Task<ConnectionNow> Connection { get; init; }

    /// A shortcut pressed while a page had the keyboard ("close", "newtab", ...).
    public event Action<Tab, string>? Command;
    /// Keys typed in a page just after a shortcut that hands the address field the
    /// keyboard, before it got there ("" is Backspace).
    public event Action<string>? TypedAhead;
    /// A page asked for a new window (a link with target=_blank, window.open):
    /// return the new tab for it.
    public Func<Tab, bool, Tab>? OpenPopupTab { get; set; }
    public event Action<bool>? FullScreenChanged;

    /// Every download, from every tab, in Dungaw's own list.
    public Downloads Downloads { get; } = new();
    /// A tab whose only navigation so far was a download.
    public event Action<Tab>? DownloadOnlyTab;
    /// A page asked for the camera, location, notifications...: answer, then complete the deferral.
    public event Action<Tab, CoreWebView2PermissionRequestedEventArgs, Windows.Foundation.Deferral>? PermissionAsked;

    /// A tab's page started (true) or stopped (false) making sound.
    public event Action<Tab, bool>? AudioChanged;

    /// Pauses what a tab is playing, or plays again what it paused: true when it
    /// now plays, false when paused, null when it has nothing to play.
    public async Task<bool?> TogglePlayAsync(Tab tab)
    {
        if (!_views.TryGetValue(tab, out var view) || view.CoreWebView2 is null) return null;
        Thaw(view.CoreWebView2);
        string result;
        try
        {
            result = await view.CoreWebView2.ExecuteScriptAsync("""
                (() => {
                  const media = [...document.querySelectorAll('video, audio')];
                  const playing = media.filter(m => !m.paused);
                  if (playing.length) { playing.forEach(m => m.pause()); return 'paused'; }
                  const last = media.find(m => m.currentTime > 0) || media[0];
                  if (last) { last.play(); return 'playing'; }
                  return 'none';
                })()
                """);
        }
        catch (Exception) { return null; } // closed meanwhile
        return result.Contains("paused") ? false : result.Contains("playing") ? true : null;
    }

    // ------------------------------------------------------------ sound

    /// Sites muted from private tabs: kept only while Dungaw runs, never written down.
    readonly HashSet<string> _privateMutedSites = new(StringComparer.Ordinal);

    /// Whether tab's site is muted (for a private tab, only for this run).
    public bool IsSiteMuted(Tab tab)
    {
        var host = Domains.HostOf(tab.Url);
        if (host.Length == 0) return false;
        return tab.IsPrivate ? _privateMutedSites.Contains(Sites.Key(host)) : _state.Sites.Muted(host);
    }

    /// Mutes or unmutes every tab of tab's site.
    public void SetSiteMuted(Tab tab, bool on)
    {
        var host = Domains.HostOf(tab.Url);
        if (host.Length == 0) return;
        if (!tab.IsPrivate) { _state.Sites.SetMuted(host, on); return; } // Changed applies it
        if (on) _privateMutedSites.Add(Sites.Key(host)); else _privateMutedSites.Remove(Sites.Key(host));
        ApplyMuteAll();
    }

    /// Mutes or unmutes one tab.
    public void SetMuted(Tab tab, bool on)
    {
        tab.IsMuted = on;
        ApplyMute(tab);
    }

    /// The engine's mute follows the tab's and its site's.
    void ApplyMute(Tab tab)
    {
        tab.IsSiteMuted = IsSiteMuted(tab);
        if (_views.TryGetValue(tab, out var view) && view.CoreWebView2 is { } core && core.IsMuted != tab.IsSilenced)
            core.IsMuted = tab.IsSilenced;
    }

    void ApplyMuteAll()
    {
        foreach (var tab in _views.Keys.ToList()) ApplyMute(tab);
    }

    /// Each page view's frames (iframes of its page), for changing their sound too.
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Tab, List<CoreWebView2Frame>> _frames = new();

    /// Sets a tab's volume and tone: its page now, and the pages it goes to after.
    public async Task SetSoundAsync(Tab tab, TabSound sound)
    {
        bool wasPlain = tab.Sound.IsPlain;
        tab.Sound = sound;
        if (CoreOf(tab) is not { } core) return; // applied when its view is made
        await KeepSoundScriptAsync(tab, core);
        // Never touched and still plain: the page is left as it was.
        if (wasPlain && sound.IsPlain) return;
        var script = SoundScript(sound);
        // As if from a click: a page that hasn't been clicked yet may start Web Audio then.
        await EvaluateAsync(core, script, userGesture: true);
        if (_frames.TryGetValue(tab, out var frames))
            foreach (var frame in frames.ToList())
            {
                try { await frame.ExecuteScriptAsync(script); }
                catch (Exception) { frames.Remove(frame); } // gone meanwhile
            }
    }

    /// The script that shapes a tab's sound, run as each of its documents is made
    /// (while it isn't plain).
    async Task KeepSoundScriptAsync(Tab tab, CoreWebView2 core)
    {
        if (!tab.Sound.IsPlain)
            tab.SoundScriptId = await SwapScriptAsync(core, tab.SoundScriptId, SoundScript(tab.Sound));
        else if (tab.SoundScriptId is { } id)
        {
            core.RemoveScriptToExecuteOnDocumentCreated(id);
            tab.SoundScriptId = null;
        }
    }

    string SoundScript(TabSound sound) => PageScripts.Get("sound.js")
        .Replace("__TOKEN__", _actionNonce)
        .Replace("__SOUND__", sound.ToJson());

    // ------------------------------------------------------------ sleep

    /// Lets a tab's page go to save memory; it reloads from its address when shown.
    /// Not while it plays sound, downloads, or is on screen.
    public bool TrySleep(Tab tab)
    {
        if (!_views.TryGetValue(tab, out var view) || tab == _shown || tab == _shown?.Partner) return false;
        if (_keptForDownloads.Contains(tab) || tab.Url.Length == 0) return false;
        if (view.CoreWebView2 is { IsDocumentPlayingAudio: true }) return false;
        Remove(tab);
        Forget(tab);
        tab.IsAsleep = true;
        return true;
    }

    /// Freezes a tab's page out of sight: its scripts, timers and animations stop and
    /// the engine lets its memory go, but the page stays as it was, and comes back
    /// the moment it's shown (the engine wakes it itself). Not while it's on screen,
    /// plays sound or downloads; the engine also declines while the page uses the
    /// camera or microphone, and for its other sleeping-tab reasons.
    public async Task<bool> TryFreezeAsync(Tab tab)
    {
        if (!_views.TryGetValue(tab, out var view) || tab == _shown || tab == _shown?.Partner) return false;
        if (_keptForDownloads.Contains(tab) || tab.Url.Length == 0 || view.Visibility == Visibility.Visible) return false;
        if (view.CoreWebView2 is not { IsSuspended: false, IsDocumentPlayingAudio: false } core) return false;
        try { return await core.TrySuspendAsync(); }
        catch (Exception) { return false; } // shown or closed meanwhile
    }

    /// Wakes a frozen page that's out of sight, before Dungaw asks it something.
    static bool Thaw(CoreWebView2 core)
    {
        if (!core.IsSuspended) return false;
        core.Resume();
        return true;
    }

    // ------------------------------------------------------------ pictures

    // A sleeping tab's page is made again when it's shown, and a new page view is
    // blank (white) until its page draws. So each page's picture is taken as it
    // leaves the screen (and once it has loaded there), and a waking tab shows that
    // picture over its page, blurred while the page loads and dissolving into it
    // once it has (see Look.WakePicture). The engine draws a page only while it's
    // shown, so a picture can't be taken any later.

    /// Pictures over waking pages, each until its page has loaded.
    readonly Dictionary<Tab, Look.WakePicture> _wakePictures = [];

    /// The longest a picture stays over a waking page that hasn't finished loading.
    const int WakePictureMostMs = 5000;

    async Task TakePictureAsync(Tab tab, CoreWebView2 core)
    {
        string url = tab.Url;
        if (url.Length == 0) return;
        var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        try
        {
            if (core.IsSuspended) return;
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, stream);
        }
        catch (Exception ex) { App.Debug($"page picture not taken: {ex.Message}"); return; } // closed meanwhile
        if (stream.Size == 0 || tab.Url != url) return;
        var bytes = new byte[stream.Size];
        stream.Seek(0);
        await using (var read = stream.AsStreamForRead()) await read.ReadExactlyAsync(bytes);
        tab.Picture = bytes;
        tab.PictureUrl = url;
        App.Debug($"page picture: {Domains.HostOf(url)}, {bytes.Length / 1024} KB");
    }

    /// A page that has loaded on screen: its picture, a moment later, if still on screen.
    async Task PictureSoonAsync(Tab tab, CoreWebView2 core)
    {
        await Task.Delay(1200);
        if ((tab == _shown || tab == _shown?.Partner) && !_wakePictures.ContainsKey(tab)
            && _views.TryGetValue(tab, out var view) && view.CoreWebView2 == core)
            await TakePictureAsync(tab, core);
    }

    /// Lays a picture over each sleeping tab on screen that has one (where its page
    /// will be), and takes away those of tabs no longer on screen.
    void ArrangeWakePictures(Tab? tab, Tab? partner)
    {
        foreach (var t in _wakePictures.Keys.ToList())
            if (t != tab && t != partner) DropWakePicture(t, fade: false);
        foreach (var t in (Tab?[])[tab, partner])
        {
            if (t is null) continue;
            if (!_wakePictures.TryGetValue(t, out var cover))
            {
                if (!t.IsAsleep || _views.ContainsKey(t) || t.Picture is not { } bytes || t.PictureUrl != t.Url) continue;
                // Over the page, under a split's veil and outline. (Without it, the page as before.)
                try { cover = new Look.WakePicture(bytes, _card ? CardRadius : 0); }
                catch (Exception e) { App.Debug($"no wake picture: {e.Message}"); continue; }
                Canvas.SetZIndex(cover, 5);
                _wakePictures[t] = cover;
                _host.Children.Add(cover);
                App.Debug($"waking under its picture: {Domains.HostOf(t.Url)}");
                _ = DropWakePictureLaterAsync(t, cover);
            }
            Grid.SetRow(cover, 1);
            if (partner is null) { Grid.SetColumn(cover, 0); Grid.SetColumnSpan(cover, 3); }
            else { Grid.SetColumn(cover, t.IsSplitLeft ? 0 : 2); Grid.SetColumnSpan(cover, 1); }
        }
    }

    /// The waking page has loaded: its picture dissolves into it. Once the page's
    /// document is in, a slow page (an advert, a large image still coming) isn't
    /// waited for long.
    void WatchWake(Tab tab, CoreWebView2 core)
    {
        void Loaded(CoreWebView2 sender, CoreWebView2DOMContentLoadedEventArgs e)
        {
            sender.DOMContentLoaded -= Loaded;
            _ = RevealAsync(tab, 1200);
        }
        void Done(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            sender.NavigationCompleted -= Done;
            // A frame for the page to draw what it has just loaded.
            _ = RevealAsync(tab, 120);
        }
        core.DOMContentLoaded += Loaded;
        core.NavigationCompleted += Done;
    }

    async Task RevealAsync(Tab tab, int delay)
    {
        await Task.Delay(delay);
        DropWakePicture(tab, fade: true);
    }

    async Task DropWakePictureLaterAsync(Tab tab, Look.WakePicture cover)
    {
        await Task.Delay(WakePictureMostMs);
        if (_wakePictures.TryGetValue(tab, out var still) && still == cover) DropWakePicture(tab, fade: true);
    }

    async void DropWakePicture(Tab tab, bool fade)
    {
        if (!_wakePictures.Remove(tab, out var cover)) return;
        if (fade)
        {
            App.Debug($"woken, its picture dissolves: {Domains.HostOf(tab.Url)}");
            // The page comes into focus below as the picture goes: a little smaller, settling to its size.
            if (_views.TryGetValue(tab, out var view))
            {
                try { _ = Look.Motion.SettleScale(view, 0.985f, Look.WakePicture.SettleMs); }
                catch (Exception e) { App.Debug($"page not settled: {e.Message}"); }
            }
            await cover.DissolveAsync();
        }
        _host.Children.Remove(cover);
    }

    /// Debugging only (DUNGAW_DEBUG_SW): attaches to extensions' background service
    /// workers through DevTools and copies their console and errors to debug.log,
    /// since extensions' own logic (Bitwarden's passkeys, say) runs there, out of sight.
    static async Task WatchExtensionWorkersAsync(CoreWebView2 core)
    {
        var attached = new HashSet<string>();
        var names = new Dictionary<string, string>();
        async void Consider(CoreWebView2DevToolsProtocolEventReceivedEventArgs a)
        {
            try
            {
                using var doc = JsonDocument.Parse(a.ParameterObjectAsJson);
                var info = doc.RootElement.GetProperty("targetInfo");
                string type = info.GetProperty("type").GetString() ?? "", url = info.GetProperty("url").GetString() ?? "";
                string id = info.GetProperty("targetId").GetString() ?? "";
                if (type != "service_worker" || !url.StartsWith("chrome-extension://") || !attached.Add(id)) return;
                App.Debug($"sw seen: {url}");
                await Task.Delay(3000); // not while it's starting up
                var result = await core.CallDevToolsProtocolMethodAsync("Target.attachToTarget",
                    new JsonObject { ["targetId"] = id, ["flatten"] = true }.ToJsonString());
                var session = JsonDocument.Parse(result).RootElement.GetProperty("sessionId").GetString()!;
                names[session] = url.Split('/')[2][..6];
                await core.CallDevToolsProtocolMethodForSessionAsync(session, "Runtime.enable", "{}");
                await core.CallDevToolsProtocolMethodForSessionAsync(session, "Log.enable", "{}");
                App.Debug($"sw attached: {url}");
            }
            catch (Exception ex) { App.Debug("sw attach: " + ex.Message); }
        }
        string Who(CoreWebView2DevToolsProtocolEventReceivedEventArgs a) =>
            names.TryGetValue(a.SessionId ?? "", out var n) ? n : "page";
        core.GetDevToolsProtocolEventReceiver("Target.targetCreated").DevToolsProtocolEventReceived += (_, a) => Consider(a);
        core.GetDevToolsProtocolEventReceiver("Target.targetInfoChanged").DevToolsProtocolEventReceived += (_, a) => Consider(a);
        core.GetDevToolsProtocolEventReceiver("Runtime.consoleAPICalled").DevToolsProtocolEventReceived +=
            (_, a) => { if (!string.IsNullOrEmpty(a.SessionId)) App.Debug($"sw [{Who(a)}] " + ConsoleText(a.ParameterObjectAsJson)); };
        core.GetDevToolsProtocolEventReceiver("Runtime.exceptionThrown").DevToolsProtocolEventReceived +=
            (_, a) => { if (!string.IsNullOrEmpty(a.SessionId)) App.Debug($"sw [{Who(a)}] EXCEPTION " + ConsoleText(a.ParameterObjectAsJson)); };
        core.GetDevToolsProtocolEventReceiver("Log.entryAdded").DevToolsProtocolEventReceived +=
            (_, a) => { if (!string.IsNullOrEmpty(a.SessionId)) App.Debug($"sw [{Who(a)}] LOG " + ConsoleText(a.ParameterObjectAsJson)); };
        try { await core.CallDevToolsProtocolMethodAsync("Target.setDiscoverTargets", "{\"discover\":true}"); }
        catch (Exception ex) { App.Debug("sw discover: " + ex.Message); }
    }

    /// Debugging only: a page view's console and errors (content scripts' too) go
    /// to debug.log under label. Never throws: an exception here would take the
    /// whole app down (the page may be closed by the time its last message arrives).
    internal static async void MirrorConsole(CoreWebView2 core, Func<string> label)
    {
        void Log(string kind, string json)
        {
            try
            {
                string who;
                try { who = label(); } catch (Exception) { who = "closed"; }
                App.Debug($"{who} {kind}" + ConsoleText(json));
            }
            catch (Exception) { }
        }
        try
        {
            core.GetDevToolsProtocolEventReceiver("Runtime.consoleAPICalled").DevToolsProtocolEventReceived +=
                (_, a) => Log("", a.ParameterObjectAsJson);
            core.GetDevToolsProtocolEventReceiver("Runtime.exceptionThrown").DevToolsProtocolEventReceived +=
                (_, a) => Log("EXCEPTION ", a.ParameterObjectAsJson);
            await core.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");
        }
        catch (Exception ex) { App.Debug("console: " + ex.Message); }
    }

    /// A DevTools console or exception event, as one readable line.
    internal static string ConsoleText(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string Value(JsonElement v) =>
                v.TryGetProperty("value", out var x) ? (x.ValueKind == JsonValueKind.String ? x.GetString()! : x.GetRawText())
                : v.TryGetProperty("description", out var d) ? d.GetString()! : v.TryGetProperty("type", out var t) ? t.GetString()! : "";
            string text;
            if (root.TryGetProperty("args", out var args))
                text = root.GetProperty("type").GetString() + ": " + string.Join(" ", args.EnumerateArray().Select(Value));
            else if (root.TryGetProperty("exceptionDetails", out var ex))
                text = (ex.TryGetProperty("exception", out var e) ? Value(e) : ex.GetProperty("text").GetString()) ?? "";
            else if (root.TryGetProperty("entry", out var entry))
                text = entry.GetProperty("level").GetString() + ": " + entry.GetProperty("text").GetString();
            else text = json;
            text = text.Replace("\n", " ");
            return text.Length > 600 ? text[..600] + "…" : text;
        }
        catch (Exception) { return json.Length > 600 ? json[..600] + "…" : json; }
    }

    /// What a tab knew about its page view, gone with the view.
    static void Forget(Tab tab)
    {
        tab.HasView = false;
        tab.HasContent = tab.PageStopped = false;
        tab.PageScriptId = tab.SharedScriptId = tab.BridgeScriptId = tab.SoundScriptId = null;
    }

    /// Lets a tab's page go and leaves it a blank tab.
    void MakeBlank(Tab tab)
    {
        if (_views.ContainsKey(tab)) Remove(tab);
        Forget(tab);
        tab.Picture = null;
        tab.PictureUrl = null;
        tab.IsLoading = tab.CanGoBack = tab.CanGoForward = false;
        tab.Title = "";
        tab.Url = "";
        if (_shown == tab || _shown?.Partner == tab) Arrange(_shown);
    }

    /// The tabs whose pages are loaded, for the sleep timer.
    public IEnumerable<Tab> AwakeTabs => _views.Keys.ToList();

    // ------------------------------------------------------------ site data

    /// Clears what one site keeps (cookies, storage, cache) for the tab's profile.
    public async Task ClearSiteDataAsync(Tab tab)
    {
        if (CoreOf(tab) is not { } core || !Uri.TryCreate(core.Source, UriKind.Absolute, out var uri)) return;
        var origin = uri.GetLeftPart(UriPartial.Authority);
        await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin",
            new JsonObject { ["origin"] = origin, ["storageTypes"] = "all" }.ToJsonString());
        foreach (var cookie in await core.CookieManager.GetCookiesAsync(origin))
            core.CookieManager.DeleteCookie(cookie);
    }

    public Pages(Grid host, AppState state, ShieldService shield)
    {
        _host = host;
        _state = state;
        _shield = shield;
        _shield.Updated += OnRulesUpdated;
        _state.Sites.Changed += () => _host.DispatcherQueue.TryEnqueue(ApplyMuteAll);
        Downloads.Initialize(() => _state.Settings.Downloads, _host.DispatcherQueue, CookiesForAsync);
        SetUpSplit();
    }

    /// The cookies a profile sends to an address, as a Cookie header (null for
    /// none), for downloads Dungaw fetches itself. From a page open in that
    /// profile, else from the profile on disk; a private profile with no page
    /// open has nothing left to give.
    public async Task<string?> CookiesForAsync(string profile, Uri uri)
    {
        static string? Header(IEnumerable<CoreWebView2Cookie> cookies)
        {
            var header = string.Join("; ", cookies.Select(c => c.Name + "=" + c.Value));
            return header.Length > 0 ? header : null;
        }
        CoreWebView2? live = _views.Where(v => v.Key.ProfileName == profile).Select(v => v.Value.CoreWebView2).FirstOrDefault(c => c is not null);
        if (live is null && profile == Store.SessionState.SharedProfile) live = _profileView?.CoreWebView2;
        if (live is not null) return Header(await live.CookieManager.GetCookiesAsync(uri.AbsoluteUri));
        if (profile.StartsWith("private", StringComparison.Ordinal)) return null;
        string? found = null;
        await WithProfileAsync(profile, async p => found = Header(await p.CookieManager.GetCookiesAsync(uri.AbsoluteUri)));
        return found;
    }

    // ------------------------------------------------------------ split view

    // In a split, each half has a slim header above its page (its icon and title,
    // swap and close), the half you're not in is softly dimmed, and a grip in the
    // gap resizes them.

    readonly Border _divider = new()
    {
        Background = Look.Palette.Transparent,
        Visibility = Visibility.Collapsed,
    };
    readonly Border _grip = new()
    {
        Width = 4, Height = 44, CornerRadius = new CornerRadius(2),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };
    readonly Border _outline = new()
    {
        BorderThickness = new Thickness(1.5),
        CornerRadius = new CornerRadius(8),
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };
    readonly Pane[] _panes = [new(), new()];
    Tab? _shown;
    bool _dragging;

    /// The user clicked into the other half of a split: it becomes the tab in front.
    public event Action<Tab>? PaneFocused;
    /// The divider was dragged: the left pane's new share of the width.
    public event Action<Tab, double>? SplitRatioChanged;
    /// A half's header asked to swap sides, or to end the split view.
    public event Action<Tab>? SwapRequested, UnsplitRequested;

    /// One half's header and the veil over it while it's not the one in front.
    sealed class Pane
    {
        public readonly Grid Header = new() { Height = 32, Padding = new Thickness(10, 0, 4, 0), ColumnSpacing = 8,
            Background = Look.Palette.Transparent, Visibility = Visibility.Collapsed };
        public readonly Image Icon = new() { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        public readonly TextBlock Title = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1,
            VerticalAlignment = VerticalAlignment.Center };
        public readonly Button Swap = PaneButton("", "Swap sides");
        public readonly Button Close = PaneButton("", "Close split view (both tabs stay open)");
        public readonly Border Veil = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            CornerRadius = new CornerRadius(8) };
        public Tab? Tab;
    }

    static Button PaneButton(string glyph, string tip)
    {
        var b = new Button { Content = glyph, Width = 26, Height = 26, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        if (Application.Current.Resources.TryGetValue("QuietButton", out var style)) b.Style = (Style)style;
        ToolTipService.SetToolTip(b, tip);
        return b;
    }

    /// Behind the page, its own colour (see "the page's colour"): the first across
    /// the whole width, or one behind each half of a split.
    readonly Border[] _paneGrounds = [new() { IsHitTestVisible = false }, new() { IsHitTestVisible = false }];

    bool _card = true;

    /// The page as a card has round corners, and so does the page in it. The engine's
    /// picture of the page comes in on a visual of its own (the view's child visual,
    /// where it joins the window's drawing): a clip on the view, or on anything round
    /// it, doesn't reach that one, but a clip on it does. Clipped there, a corner of
    /// the page never shows square, not even in the frame or two a resized page is
    /// drawn late. Square edge to edge.
    ///
    /// That cut is hard, pixel by pixel, where XAML's round corners are smoothed,
    /// and nothing of XAML's under the page can soften it: what shows in a cut-off
    /// corner is what lies behind the page, which is kept to the window's ground
    /// (see GroundRadius). (A rectangle clip, smoothed elsewhere, cuts this visual
    /// just as hard; and smooth corners drawn over the page in its colour have to
    /// guess what the page shows there, which a dialog's backdrop or a hover
    /// changes: both tried.) So the corner is left hard.
    void Round(WebView2 view)
    {
        if (Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementChildVisual(view) is not { } picture) return;
        float radius = _card ? CardRadius : 0;
        // That visual is in the screen's own pixels: WinUI gives it the page's size
        // in pixels and scales it down by the screen's scale to fit the view. Its
        // clip is in those pixels too, so the view's size is turned into them; cut
        // in the view's units, a page on a 200% screen showed only its top left
        // quarter. (WinUI takes the scale from the view's XamlRoot, as this does,
        // rather than from the visual, which it may not have scaled yet.)
        float scale = (float)(view.XamlRoot?.RasterizationScale ?? 1);
        WatchScale(view.XamlRoot);
        Look.RoundClip.Set(picture, (float)view.ActualWidth * scale, (float)view.ActualHeight * scale, radius * scale);
    }

    /// Every window a page view is in (the main one, pop-up windows, extensions'
    /// windows), with the scale its pages were last cut for. Each is watched on its
    /// own: one window's pop-up opening must not stop the main one being watched.
    readonly Dictionary<XamlRoot, double> _scaleRoots = [];

    void WatchScale(XamlRoot? root)
    {
        if (root is null || _scaleRoots.ContainsKey(root)) return;
        _scaleRoots[root] = root.RasterizationScale;
        root.Changed += OnScaleRootChanged;
        // (Not this one: its first view may not be counted as made yet.)
        ForgetEmptyScaleRoots(except: root);
    }

    /// A window moved to a screen with another scale: every page in it cut again.
    void OnScaleRootChanged(XamlRoot root, XamlRootChangedEventArgs e)
    {
        if (!_scaleRoots.TryGetValue(root, out var last) || root.RasterizationScale == last) return;
        _scaleRoots[root] = root.RasterizationScale;
        foreach (var view in BuiltViewsIn(root)) Round(view);
    }

    /// The page views made, in a window: tabs' pages and pop-ups' alike.
    IEnumerable<WebView2> BuiltViewsIn(XamlRoot root)
    {
        foreach (var (_, view) in _built)
            if (view.XamlRoot == root) yield return view;
    }

    /// Windows with no page view left in them (a pop-up window closed): no longer watched.
    void ForgetEmptyScaleRoots(XamlRoot except)
    {
        foreach (var root in _scaleRoots.Keys.ToList())
        {
            if (root == except || BuiltViewsIn(root).Any()) continue;
            root.Changed -= OnScaleRootChanged;
            _scaleRoots.Remove(root);
        }
    }

    /// The card's corners (PageCorner in Design.xaml).
    const float CardRadius = 8;

    /// The curve the page's colour behind it is drawn on (_paneGrounds): wider than
    /// the page's own, so its smoothed edge lies under the page and none of it shows
    /// in a corner the page's hard cut leaves. On the same curve, that edge showed
    /// as a pale fringe round a page a dialog's backdrop darkened; square, as pale
    /// corners. (And the host the pages are in, and the frame round it, stay square:
    /// a round corner on them cuts the page's place in the window smoothly too, and
    /// left a pale ring along its curve over the page.)
    const double GroundRadius = 14;

    /// The page as a card (round corners) or edge to edge (square).
    public void SetCard(bool card)
    {
        _card = card;
        foreach (var view in _views.Values) Round(view);
        PaintGround();
        foreach (var ground in _paneGrounds) ground.CornerRadius = new CornerRadius(card ? GroundRadius : 0);
    }

    void SetUpSplit()
    {
        _host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        _host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        // The headers' row (nothing in it outside a split), then the pages.
        _host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 2; i++)
        {
            Grid.SetRow(_paneGrounds[i], 1);
            Grid.SetColumn(_paneGrounds[i], i * 2);
            Canvas.SetZIndex(_paneGrounds[i], -1);
            _host.Children.Add(_paneGrounds[i]);
        }
        Grid.SetColumn(_divider, 1);
        Grid.SetRowSpan(_divider, 2);
        Grid.SetRowSpan(_outline, 2);
        _outline.BorderBrush = Look.Palette.Brush("SelectedRingBrush");
        Canvas.SetZIndex(_outline, 10);
        Canvas.SetZIndex(_divider, 11);
        _host.Children.Add(_divider);
        _host.Children.Add(_outline);
        for (int i = 0; i < 2; i++) SetUpPane(_panes[i], i * 2);

        // The gap: a faint line down it and a grip in the middle that firms up under the pointer.
        _grip.Background = Look.Palette.Brush("PageBorderBrush");
        _divider.Child = new Grid
        {
            Children =
            {
                new Border { Width = 1, Margin = new Thickness(0, 12, 0, 12), Background = Look.Palette.Brush("PageBorderBrush") },
                _grip,
            },
        };
        _divider.PointerEntered += (_, _) => { SetCursor(true); Grip(true); };
        _divider.PointerExited += (_, _) => { if (!_dragging) { SetCursor(false); Grip(false); } };
        _divider.PointerPressed += (s, e) => { _dragging = true; _divider.CapturePointer(e.Pointer); e.Handled = true; };
        _divider.PointerMoved += (s, e) =>
        {
            if (!_dragging || _shown?.Partner is null || _host.ActualWidth <= 0) return;
            var x = e.GetCurrentPoint(_host).Position.X;
            ApplyRatio(Math.Clamp(x / _host.ActualWidth, 0.2, 0.8));
        };
        _divider.PointerReleased += (s, e) =>
        {
            if (!_dragging) return;
            _dragging = false;
            _divider.ReleasePointerCapture(e.Pointer);
            SetCursor(false);
            Grip(false);
            RatioChosen(ColumnRatio());
        };
        // A double-click shares the width evenly again.
        _divider.DoubleTapped += (_, e) =>
        {
            if (_shown?.Partner is null) return;
            ApplyRatio(0.5);
            RatioChosen(0.5);
            e.Handled = true;
        };
    }

    void SetUpPane(Pane pane, int column)
    {
        pane.Header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pane.Header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pane.Header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pane.Header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(pane.Title, 1);
        Grid.SetColumn(pane.Swap, 2);
        Grid.SetColumn(pane.Close, 3);
        pane.Header.Children.Add(pane.Icon);
        pane.Header.Children.Add(pane.Title);
        pane.Header.Children.Add(pane.Swap);
        pane.Header.Children.Add(pane.Close);
        Grid.SetColumn(pane.Header, column);
        Grid.SetColumn(pane.Veil, column);
        Grid.SetRow(pane.Veil, 1);
        Canvas.SetZIndex(pane.Veil, 8);
        pane.Veil.Background = Look.Palette.Brush("SplitVeilBrush");
        _host.Children.Add(pane.Header);
        _host.Children.Add(pane.Veil);
        // A click on a half's header makes it the one in front.
        pane.Header.Tapped += (_, _) => { if (pane.Tab is { } t && t != _shown) PaneFocused?.Invoke(t); };
        // The buttons' taps stop at them, so they don't also bring that half to the front.
        pane.Swap.Tapped += (_, e) => e.Handled = true;
        pane.Close.Tapped += (_, e) => e.Handled = true;
        pane.Swap.Click += (_, _) => { if (pane.Tab is { } t) SwapRequested?.Invoke(t); };
        pane.Close.Click += (_, _) => { if (pane.Tab is { } t) UnsplitRequested?.Invoke(t); };
    }

    void Grip(bool hot)
    {
        _grip.Background = Look.Palette.Brush(hot ? "SelectedRingBrush" : "PageBorderBrush");
        Look.Motion.Animate(_grip, "Width", hot ? 6 : 4, 140);
    }

    void RatioChosen(double ratio)
    {
        if (_shown is { Partner: { } p } t) SplitRatioChanged?.Invoke(t.IsSplitLeft ? t : p, ratio);
    }

    void SetCursor(bool resize) =>
        Look.Cursors.Set(_divider, resize ? Microsoft.UI.Input.InputSystemCursorShape.SizeWestEast : null);

    double ColumnRatio()
    {
        double a = _host.ColumnDefinitions[0].Width.Value, b = _host.ColumnDefinitions[2].Width.Value;
        return a + b > 0 ? a / (a + b) : 0.5;
    }

    void ApplyRatio(double ratio) =>
        SetColumns(new GridLength(ratio, GridUnitType.Star), new GridLength(10), new GridLength(1 - ratio, GridUnitType.Star));

    /// The halves and the gap between them.
    void SetColumns(GridLength left, GridLength gap, GridLength right)
    {
        _host.ColumnDefinitions[0].Width = left;
        _host.ColumnDefinitions[1].Width = gap;
        _host.ColumnDefinitions[2].Width = right;
    }

    /// Lays the page area out for tab: alone across the whole width, or beside
    /// its partner with the divider between, a header on each half, and the half
    /// in front outlined (the other one dimmed).
    void Arrange(Tab? tab)
    {
        _shown = tab;
        PaintGround();
        var partner = tab?.Partner;
        foreach (var (t, v) in _views)
        {
            bool visible = t == tab || (partner is not null && t == partner);
            // Asked before it's shown: the engine may wake it itself as it becomes visible.
            bool wasFrozen = visible && v.CoreWebView2 is { IsSuspended: true };
            // Leaving the screen: its picture, as last seen, asked for before it's hidden.
            if (!visible && v.Visibility == Visibility.Visible && v.CoreWebView2 is { } leaving && !_wakePictures.ContainsKey(t))
                _ = TakePictureAsync(t, leaving);
            v.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            // Out of sight, the engine is asked to keep as little as it can (caches
            // and the like) until the page is shown again or frozen.
            if (v.CoreWebView2 is { } c)
            {
                // Shown: woken now, not left to the engine noticing, and its
                // blocker scripts brought up to date (both checks always run).
                if (visible && (Thaw(c) | _staleScripts.Remove(t) | wasFrozen)) _ = RenewScriptsAsync(t, c);
                var level = visible ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low;
                if (c.MemoryUsageTargetLevel != level) c.MemoryUsageTargetLevel = level;
            }
            if (!visible) continue;
            if (_madeHidden.Remove(v)) Nudge(v);
            Round(v);
            Grid.SetRow(v, 1);
            if (partner is null) { Grid.SetColumn(v, 0); Grid.SetColumnSpan(v, 3); }
            else { Grid.SetColumn(v, t.IsSplitLeft ? 0 : 2); Grid.SetColumnSpan(v, 1); }
        }
        ArrangeWakePictures(tab, partner);
        if (tab is null || partner is null)
        {
            SetColumns(new GridLength(1, GridUnitType.Star), new GridLength(0), new GridLength(0));
            _divider.Visibility = _outline.Visibility = Visibility.Collapsed;
            foreach (var pane in _panes) ShowPane(pane, null, false);
            return;
        }
        ApplyRatio(tab.SplitRatio);
        if (_divider.Visibility != Visibility.Visible)
        {
            _divider.Visibility = _outline.Visibility = Visibility.Visible;
            _ = Look.Motion.FadeIn(_divider, 260);
            _ = Look.Motion.FadeIn(_outline, 260);
        }
        Grid.SetColumn(_outline, tab.IsSplitLeft ? 0 : 2);
        var (left, right) = tab.IsSplitLeft ? (tab, partner) : (partner, tab);
        ShowPane(_panes[0], left, left == tab);
        ShowPane(_panes[1], right, right == tab);
        ResyncSoon();
    }

    /// A half's header: its tab, full strength on the one in front; the veil on the other.
    void ShowPane(Pane pane, Tab? tab, bool front)
    {
        if (pane.Tab != tab)
        {
            if (pane.Tab is not null) pane.Tab.PropertyChanged -= OnPaneTabChanged;
            pane.Tab = tab;
            if (tab is not null) tab.PropertyChanged += OnPaneTabChanged;
        }
        if (tab is null)
        {
            pane.Header.Visibility = pane.Veil.Visibility = Visibility.Collapsed;
            return;
        }
        FillPane(pane);
        pane.Header.Visibility = Visibility.Visible;
        pane.Title.FontWeight = front ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        Look.Motion.FadeTo(pane.Header, front ? 1f : 0.55f, 200);
        Look.Motion.Toggle(pane.Veil, !front, e => Look.Motion.FadeIn(e, 200), 160);
    }

    void FillPane(Pane pane)
    {
        if (pane.Tab is not { } tab) return;
        pane.Title.Text = tab.DisplayTitle;
        pane.Icon.Source = tab.Icon;
        pane.Icon.Visibility = tab.Icon is null ? Visibility.Collapsed : Visibility.Visible;
    }

    void OnPaneTabChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(Tab.Title) or nameof(Tab.Icon) or nameof(Tab.Url))) return;
        foreach (var pane in _panes) if (pane.Tab == sender) FillPane(pane);
    }

    /// Page views made while out of sight, not shown yet.
    readonly HashSet<WebView2> _madeHidden = [];

    /// A view made out of sight can stay blank when it first comes on screen, until it
    /// lays out again: a pixel more margin and back hands the engine its size.
    static void Nudge(WebView2 view) => view.DispatcherQueue.TryEnqueue(() =>
    {
        var margin = view.Margin;
        view.Margin = new Thickness(margin.Left, margin.Top, margin.Right + 1, margin.Bottom);
        view.UpdateLayout();
        view.DispatcherQueue.TryEnqueue(() => view.Margin = margin);
    });

    // ------------------------------------------------------------ the page's width

    // A page view keeps its own idea of its size (the engine's bounds), which XAML
    // updates as the view is laid out. Now and then the two drift apart (a view
    // made while hidden, a resize or a change of display scale while its tab was
    // away): the page then lays itself out at the old, often wider, size, and a
    // sideways scroll bar appears. So after anything that could move it, the page
    // in front is asked how wide it thinks it is; if that isn't its place on
    // screen, the view is made to lay out again, which hands the engine its size.

    Look.Debounce? _resync;

    /// Checks the page in front's width once things have settled.
    public void ResyncSoon()
    {
        _resync ??= new Look.Debounce(_host.DispatcherQueue, 250, async () =>
        {
            foreach (var t in new[] { _shown, _shown?.Partner })
                if (t is not null && _views.TryGetValue(t, out var view)) await ResyncAsync(view);
            if (_shown is { } shown) ReadGround(shown);
            if (_shown?.Partner is { } partner) ReadGround(partner);
        });
        _resync.Poke();
    }

    static async Task ResyncAsync(WebView2 view)
    {
        if (view.Visibility != Visibility.Visible || view.ActualWidth <= 0 || view.XamlRoot is not { } root
            || view.CoreWebView2 is not { } core) return;
        string answer;
        try { answer = await core.ExecuteScriptAsync("[window.innerWidth, window.devicePixelRatio].join(' ')"); }
        catch (Exception) { return; }
        var parts = answer.Trim('"').Split(' ');
        if (parts.Length != 2
            || !double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var css)
            || !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ratio)
            || css <= 0 || ratio <= 0) return;
        double page = css * ratio, place = view.ActualWidth * root.RasterizationScale;
        // innerWidth is whole CSS pixels: allow for its rounding at the page's zoom.
        if (Math.Abs(page - place) <= ratio * 2 + 1) return;
        App.Debug($"page width {page:0}px but its place is {place:0}px: laying it out again");
        var margin = view.Margin;
        view.Margin = new Thickness(margin.Left, margin.Top, margin.Right + 1, margin.Bottom);
        view.UpdateLayout();
        view.DispatcherQueue.TryEnqueue(() => view.Margin = margin);
    }

    // ------------------------------------------------------------ the page's colour

    // When a page view grows (the window widened, the side folded away), the
    // engine draws the new part a frame or two late, and until then what lies
    // behind the view shows. So behind a page alone in the window lies the page's
    // own background, read once it has loaded: the late edge then matches it.

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Tab, Microsoft.UI.Xaml.Media.SolidColorBrush> _grounds = new();

    /// The engine darkens pages itself (Settings › Page), so their own colours aren't what shows.
    bool _darkened;

    /// The colour of the page's canvas: the root's background, else the body's
    /// (CSS hands it up), else the engine's own for the page's colour scheme.
    const string GroundScript = """
        (() => {
          const solid = el => {
            if (!el) return null;
            const n = (getComputedStyle(el).backgroundColor.match(/[\d.]+/g) || []).map(Number);
            return n.length >= 3 && (n.length < 4 || n[3] === 1) ? n.slice(0, 3).join(' ') : null;
          };
          const scheme = getComputedStyle(document.documentElement).colorScheme;
          const dark = scheme.includes('dark') && (!scheme.includes('light') || matchMedia('(prefers-color-scheme: dark)').matches);
          return solid(document.documentElement) || solid(document.body) || (dark ? '18 18 18' : '255 255 255');
        })()
        """;

    /// The colour on screen at a point in the window (in its own units); null when
    /// it can't be looked at (the window isn't in front, so something else may be over it).
    public Func<Windows.Foundation.Point, Windows.UI.Color?>? ScreenColour { get; set; }

    async void ReadGround(Tab tab)
    {
        if (!_views.TryGetValue(tab, out var view) || view.CoreWebView2 is not { } core) return;
        Windows.UI.Color colour;
        if (_darkened)
        {
            // The engine darkens the page after its own colours are set, so what
            // shows is only on screen: just inside its foot, at the left (the
            // scroll bar is on the right). Not the half behind the veil, which tints it.
            if (tab != _shown || view.Visibility != Visibility.Visible || view.ActualWidth < 40 || view.ActualHeight < 40
                || ScreenColour is null) return;
            var at = view.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(12, view.ActualHeight - 12));
            if (ScreenColour(at) is not { } seen) return;
            colour = seen;
        }
        else
        {
            string answer;
            try { answer = await core.ExecuteScriptAsync(GroundScript); }
            catch (Exception) { return; }
            var parts = answer.Trim('"').Split(' ');
            if (parts.Length != 3 || !byte.TryParse(parts[0], out var r) || !byte.TryParse(parts[1], out var g)
                || !byte.TryParse(parts[2], out var b)) return;
            colour = Windows.UI.Color.FromArgb(255, r, g, b);
        }
        if (_grounds.TryGetValue(tab, out var known) && known.Color == colour) return;
        _grounds.AddOrUpdate(tab, new Microsoft.UI.Xaml.Media.SolidColorBrush(colour));
        if (tab == _shown || tab == _shown?.Partner) PaintGround();
    }

    /// Behind the page in front, its colour; nothing behind a blank tab (its wall
    /// shows there). In a split, behind each half its own, and the gap between
    /// them stays the window's. (On a layer of its own under the page, not the
    /// host's background: see GroundRadius.)
    void PaintGround()
    {
        bool split = _shown?.Partner is not null;
        Grid.SetColumnSpan(_paneGrounds[0], split ? 1 : 3);
        if (split && _shown is { Partner: { } partner } shown)
        {
            var (left, right) = shown.IsSplitLeft ? (shown, partner) : (partner, shown);
            _paneGrounds[0].Background = GroundOf(left);
            _paneGrounds[1].Background = GroundOf(right);
            Covered?.Invoke(GroundOf(left) is not null && GroundOf(right) is not null);
        }
        else
        {
            _paneGrounds[0].Background = GroundOf(_shown);
            _paneGrounds[1].Background = null;
            Covered?.Invoke(GroundOf(_shown) is not null);
        }
    }

    /// Whether the page in front (both halves of a split) lies on its own colour,
    /// so the card's own surface under it can go. It has to: two round edges one
    /// over the other let a sliver of the lower one through where they're smoothed,
    /// so a white card showed as a light ring round a dark page's corners.
    public event Action<bool>? Covered;

    Microsoft.UI.Xaml.Media.Brush? GroundOf(Tab? tab) =>
        tab is { Url.Length: > 0 } && _views.ContainsKey(tab) && _grounds.TryGetValue(tab, out var ground) ? ground : null;

    /// One that failed to start isn't kept: the next page tries again.
    public Task<CoreWebView2Environment> EnvironmentAsync() =>
        _environment is { IsFaulted: false, IsCanceled: false } made ? made : _environment = CreateEnvironmentAsync();

    /// The engine's main process while it runs, for a restart to wait on.
    public uint? EngineProcessId
    {
        get
        {
            foreach (var view in _views.Values.Append(_profileView))
                try { if (view?.CoreWebView2 is { } core) return core.BrowserProcessId; }
                catch (Exception e) when (e is ObjectDisposedException or System.Runtime.InteropServices.COMException) { }
            return null;
        }
    }

    async Task<CoreWebView2Environment> CreateEnvironmentAsync()
    {
        // The connection is worked out before the engine starts; if that fails,
        // the engine still starts, directly, rather than never (no page would load).
        ConnectionNow connection;
        try
        {
            connection = await Connection;
            await connection.PrepareEngineAsync(AppInfo.PathFor("WebView"));
        }
        catch (Exception e)
        {
            App.WriteCrash(e);
            connection = ConnectionNow.Direct(_state.Settings.Connection);
        }
        return await CoreWebView2Environment.CreateWithOptionsAsync(
            null, AppInfo.PathFor("WebView"),
            new CoreWebView2EnvironmentOptions
            {
                AreBrowserExtensionsEnabled = true,
                AdditionalBrowserArguments = BrowserArguments(connection),
                // Edge's thin overlay scroll bars, which fade when scrolling stops.
                ScrollBarStyle = _state.Settings.Look.ThinScrollbars
                    ? CoreWebView2ScrollbarStyle.FluentOverlay : CoreWebView2ScrollbarStyle.Default,
            });
    }

    /// The engine's own switches for Settings › Advanced › From the page engine and
    /// Settings › Connection. It reads them once, as it starts, so a change takes
    /// effect at the next start.
    string BrowserArguments(ConnectionNow connection)
    {
        var look = _state.Settings.Look;
        var features = new List<string>();
        // Pages with no dark look darkened: only while Dungaw is dark.
        if (look.DarkenPages && DarkAtStart()) { features.Add("WebContentsForceDark"); _darkened = true; }
        // One list of features: a second --enable-features would replace the first.
        var switches = new List<string>(connection.EngineSwitches());
        if (features.Count > 0) switches.Add("--enable-features=" + string.Join(",", features));
        // Sound from the engine's main process, a direct child of Dungaw: apps that
        // share a window with its sound (Discord) look only that far down for it.
        if (look.ShareSoundInEngine) switches.Add("--disable-features=AudioServiceOutOfProcess");
        // For whoever is working on Dungaw, in a throwaway profile only: more switches
        // (WebView2's own environment variable is overruled by the ones above).
        if (AppInfo.DevProfile is not null && Environment.GetEnvironmentVariable("DUNGAW_ENGINE_ARGS") is { Length: > 0 } more)
            switches.Add(more);
        App.Debug("engine switches: " + string.Join(" ", switches));
        return string.Join(" ", switches);
    }

    bool DarkAtStart() => _state.Settings.Theme switch
    {
        Theme.Dark => true,
        Theme.Light => false,
        _ => Application.Current.RequestedTheme == ApplicationTheme.Dark,
    };

    WebView2? _profileView;
    Task? _profileViewReady;
    readonly Tab _helperTab = new("");

    /// The everyday (not private) profile, where extensions live, from a page view
    /// nobody sees. It stays, so an extension's new windows always have a page to
    /// come through, even when no tab's page is loaded (after a restart, say, or
    /// when the only one was the extension's own and it reloaded); otherwise the
    /// engine opens them in bare windows of its own.
    public async Task<CoreWebView2Profile> DefaultProfileAsync()
    {
        try { await (_profileViewReady ??= MakeProfileViewAsync()); }
        // One that failed isn't kept: whoever asks next tries again.
        catch (Exception) { _profileViewReady = null; throw; }
        return _profileView?.CoreWebView2?.Profile ?? throw new InvalidOperationException("The page engine isn't running.");
    }

    async Task MakeProfileViewAsync()
    {
        var environment = await EnvironmentAsync();
        _profileView = new WebView2 { Visibility = Visibility.Collapsed };
        _host.Children.Add(_profileView);
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.ProfileName = "default";
        var made = _profileView;
        await made.EnsureCoreWebView2Async(environment, options);
        if (made.CoreWebView2 is null || made != _profileView)
        {
            _host.Children.Remove(made);
            throw new InvalidOperationException("The page engine didn't start.");
        }
        // Never seen: it keeps as little as it can.
        _profileView.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
        if (App.DebuggingAlso("SW"))
            _ = WatchExtensionWorkersAsync(_profileView.CoreWebView2);
        _profileView.CoreWebView2.NewWindowRequested += (sender, e) =>
        {
            App.Debug($"new window (helper): {e.Uri}");
            var deferral = e.GetDeferral(); _answering++;
            if (ExtensionWindowRequested is not null && IsExtensionPopupWindow(e))
                ExtensionWindowRequested(_helperTab, e, deferral);
            else if (OpenPopupTab is not null)
                // Beside the tab in front if it shares this view's profile (a window
                // can only open in its own); otherwise a tab of that profile.
                _ = AttachPopupAsync(_helperTab, OpenPopupTab(
                    _shown is { IsPrivate: false } shown && shown.ProfileName == _helperTab.ProfileName ? shown : _helperTab, true), e, deferral);
            else { _answering--; deferral.Complete(); }
        };
    }

    /// An extension asked for a pop-up window: show it, then complete the deferral.
    public event Action<Tab, CoreWebView2NewWindowRequestedEventArgs, Windows.Foundation.Deferral>? ExtensionWindowRequested;

    /// A page asked for a window with a size or place of its own (Messenger's call,
    /// a sign-in window): show it in a window, then complete the deferral
    /// (HostWindowAsync does both).
    public event Action<Tab, CoreWebView2NewWindowRequestedEventArgs, Windows.Foundation.Deferral>? PopupWindowRequested;

    /// Hosts a requested window's page in host (a window of Dungaw's own): the
    /// engine keeps treating it as the window the page asked for, so the opener
    /// can talk to it and it can close itself.
    public Task<WebView2?> HostWindowAsync(Tab opener, Tab tab, Panel host,
        CoreWebView2NewWindowRequestedEventArgs e, Windows.Foundation.Deferral deferral, Action closed) =>
        HostExtensionWindowAsync(opener, host, e, deferral, closed, tab);

    /// chrome.windows.create({ type: "popup" }) and the like. WebView2 doesn't say whether chrome.windows.create or chrome.tabs.create asked
    /// (both come with no size and a toolbar), so the address decides: the extension's
    /// own popup page, or Bitwarden's pop-out mark, goes to the panel; other pages are tabs.
    bool IsExtensionPopupWindow(CoreWebView2NewWindowRequestedEventArgs e) =>
        e.Uri.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase)
        && (e.WindowFeatures.HasSize || !e.WindowFeatures.ShouldDisplayToolbar
            || e.Uri.Contains("uilocation=popout", StringComparison.OrdinalIgnoreCase)
            || IsExtensionPopupPage?.Invoke(e.Uri) == true);

    /// Set by the window: whether an address is an extension's own popup page.
    public Func<string, bool>? IsExtensionPopupPage { get; set; }

    /// Hosts the requested extension window in host: the engine keeps treating it as
    /// that window (so the extension can talk to it and close it), Dungaw draws it.
    public async Task<WebView2?> HostExtensionWindowAsync(Tab opener, Panel host,
        CoreWebView2NewWindowRequestedEventArgs e, Windows.Foundation.Deferral deferral, Action closed, Tab? tab = null)
    {
        try
        {
            tab ??= new Tab(e.Uri, "", false, opener.IsPrivate, opener.ProfileName);
            var view = await BuildViewAsync(tab, host, visible: true);
            view.CoreWebView2.WindowCloseRequested += (_, _) => closed();
            // Closed by the extension itself (chrome.windows.remove, as Bitwarden does
            // after you unlock): the engine just drops this view's page.
            view.CoreWebView2.ProcessFailed += (_, a) =>
            {
                if (a.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) closed();
            };
            Attach(opener, view, e, tab.Url);
            return view;
        }
        catch (Exception ex)
        {
            App.WriteCrash(ex);
            return null;
        }
        finally
        {
            _answering--; deferral.Complete();
        }
    }

    /// An extension's popup page, in a page view inside host (the popup flyout),
    /// in the profile of the space in front: that space's copy of the extension.
    public async Task<WebView2> ExtensionPopupAsync(Panel host, string url, string profileName)
    {
        var view = await BuildViewAsync(new Tab(url, profileName: profileName), host, visible: true);
        view.CoreWebView2.Navigate(url);
        return view;
    }

    public WebView2? ViewOf(Tab tab) => _views.GetValueOrDefault(tab);

    /// The pages on screen: the tab in front, and the other half of its split view.
    public IEnumerable<WebView2> OnScreen()
    {
        foreach (var tab in new[] { _shown, _shown?.Partner })
            if (tab is not null && _views.TryGetValue(tab, out var view) && view.CoreWebView2 is not null
                && view.Visibility == Visibility.Visible && view.ActualWidth > 0 && view.ActualHeight > 0)
                yield return view;
    }
    /// The tab's page, woken first if it was frozen: whatever asks for it is about to use it.
    /// None once the window has closed: the engine still answers what it was asked before,
    /// and going back to a page view that was taken down with the window ends in a crash.
    public CoreWebView2? CoreOf(Tab tab)
    {
        if (App.WindowGone || ViewOf(tab)?.CoreWebView2 is not { } core) return null;
        Thaw(core);
        return core;
    }

    /// Brings tab to the front, making its page view (and loading its address) if
    /// this is the first time.
    public async Task ShowAsync(Tab? tab)
    {
        Arrange(tab);
        if (tab is null) return;
        var partner = tab.Partner;
        if (partner is not null && partner.Url.Length > 0) await EnsureAsync(partner, navigate: true);
        if (tab.Url.Length > 0) await EnsureAsync(tab, navigate: true);
        if (_shown == tab) Arrange(tab);
    }

    /// Lays out again (after a split is made or ended while its tab is in front).
    public void Rearrange() => Arrange(_shown);

    public async Task NavigateAsync(Tab tab, string url)
    {
        CrashWatch.Step("going to an address");
        bool fresh = !_views.ContainsKey(tab);
        tab.Url = url;
        var view = await EnsureAsync(tab, navigate: true);
        // (No page in a view whose engine has just stopped: RestartPagesAsync opens the address.)
        if (!fresh) view?.CoreWebView2?.Navigate(url);
        if (_shown is not null) Arrange(_shown);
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
        DropWakePicture(tab, fade: false);
        if (!_views.Remove(tab, out var view))
        {
            if (_creating.ContainsKey(tab)) _closedWhileMaking.Add(tab);
            return;
        }
        _staleScripts.Remove(tab);
        tab.IsPlayingAudio = false;
        _frames.Remove(tab);
        _madeHidden.Remove(view);
        // A private tab's profile ends with it.
        if (tab.IsPrivate && view.CoreWebView2?.Profile is { } profile) _profiles.Remove(profile);
        _host.Children.Remove(view);
        view.Close();
    }

    /// The tab's page view, made if it has none yet; null when the tab was closed meanwhile.
    Task<WebView2?> EnsureAsync(Tab tab, bool navigate)
    {
        if (_views.TryGetValue(tab, out var existing)) return Task.FromResult<WebView2?>(existing);
        if (_creating.TryGetValue(tab, out var pending)) return pending;
        var task = CreateAsync(tab, navigate);
        _creating[tab] = task;
        return task;
    }

    async Task<WebView2?> CreateAsync(Tab tab, bool navigate)
    {
        try
        {
            // Made visible from the start when its tab is in front: a WebView2
            // created collapsed can stay blank after it is shown.
            bool onScreen = tab == _shown || (_shown is not null && tab == _shown.Partner);
            var view = await BuildViewAsync(tab, _host, onScreen);
            // Closed before its page was there: without this it would load and play on, unseen.
            if (_closedWhileMaking.Contains(tab))
            {
                App.Debug("page view dropped: its tab was closed while it was being made");
                if (tab.IsPrivate && view.CoreWebView2?.Profile is { } profile) _profiles.Remove(profile);
                _host.Children.Remove(view);
                view.Close();
                return null;
            }
            // Made out of sight (a link opened in a background tab): nudged when first shown.
            if (!onScreen) _madeHidden.Add(view);
            // Clicking into the other half of a split brings its tab to the front.
            view.GotFocus += (_, _) =>
            {
                if (_shown is not null && tab != _shown && tab == _shown.Partner) PaneFocused?.Invoke(tab);
            };
            _views[tab] = view;
            tab.HasView = true;
            tab.IsAsleep = false;
            ApplyMute(tab);
            // A new view (a tab waking, or the first time) keeps the tab's volume and tone.
            tab.SoundScriptId = null;
            await KeepSoundScriptAsync(tab, view.CoreWebView2);
            if (_wakePictures.ContainsKey(tab)) WatchWake(tab, view.CoreWebView2);
            if (navigate && tab.Url.Length > 0) view.CoreWebView2.Navigate(tab.Url);
            return view;
        }
        finally
        {
            _creating.Remove(tab);
            _closedWhileMaking.Remove(tab);
        }
    }

    /// A configured page view for tab (blocker, shortcuts, events) in parent.
    async Task<WebView2> BuildViewAsync(Tab tab, Panel parent, bool visible)
    {
        // At launch the blocker's rules are still being read: the view is made
        // meanwhile, and set up (its hiding stylesheet, then its first page) once
        // they're in, so the first pages aren't loaded with nothing blocked.
        var rules = _shield.WhenFirstRulesAsync(TimeSpan.FromSeconds(3));
        var environment = await EnvironmentAsync();
        var view = new WebView2 { Visibility = visible ? Visibility.Visible : Visibility.Collapsed };
        parent.Children.Add(view);
        view.SizeChanged += (_, _) => Round(view);
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.ProfileName = tab.ProfileName;
        options.IsInPrivateModeEnabled = tab.IsPrivate;
        await view.EnsureCoreWebView2Async(environment, options);
        if (view.CoreWebView2 is null)
        {
            parent.Children.Remove(view);
            throw new InvalidOperationException("The page engine didn't start.");
        }
        // The page's picture exists now: round it (the view's size came before it did).
        Round(view);
        if (!rules.IsCompleted)
        {
            var waited = System.Diagnostics.Stopwatch.StartNew();
            await rules;
            App.Debug($"page view waited {waited.ElapsedMilliseconds} ms for the blocker's rules");
        }
        await ConfigureAsync(tab, view.CoreWebView2, environment);
        _built.AddOrUpdate(tab, view);
        return view;
    }

    int _answering;

    /// Waits (a moment, then while any new-window request is being answered), so a
    /// page that asked for a window and then closed itself (Bitwarden's popup, as it
    /// pops out) is still there to be answered: closing it first would leave the
    /// engine to open a bare window of its own.
    public async Task WhenWindowsAnsweredAsync()
    {
        // The window's request can come after the page has asked to close.
        await Task.Delay(2000);
        for (int i = 0; i < 100 && _answering > 0; i++) await Task.Delay(50);
    }

    /// Every page view made, tabs' and others' (extension popups, their windows).
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Tab, WebView2> _built = new();

    /// Whether a tab's page view is still open: a closed one has no page to ask.
    /// (Not whether it's on screen: a popup's view leaves the window with its
    /// flyout, a moment before it's closed.)
    bool IsOpen(Tab tab)
    {
        if (tab == _helperTab) return true;
        if (!_built.TryGetValue(tab, out var view)) return false;
        try { return view.CoreWebView2?.Source is not null; }
        catch (Exception ex) { App.Debug("view closed: " + ex.Message); return false; }
    }

    /// The tabs (and pop-ups, and the peek) with a page open in tab's profile, tab
    /// first and then the one in front: those that could be sharing a worker with it.
    List<Tab> OpenPagesWith(Tab tab)
    {
        var tabs = new List<Tab> { tab };
        bool Shares(Tab t) => t != tab && t.IsPrivate == tab.IsPrivate && t.ProfileName == tab.ProfileName;
        if (_shown is { PageUrl.Length: > 0 } shown && Shares(shown) && _views.ContainsKey(shown)) tabs.Add(shown);
        foreach (var (other, _) in _built)
            if (other != _shown && other.PageUrl.Length > 0 && Shares(other) && (_views.ContainsKey(other) || IsOpen(other)))
                tabs.Add(other);
        return tabs;
    }

    // ------------------------------------------------------------ peek

    WebView2? _peekView;
    Tab? _peekTab;

    /// Shift+click on a link (or as Settings.PeekModifier says): the address to preview.
    public event Action<Tab, string>? PeekRequested;

    /// Shows url in a page view inside host (the peek overlay), with the opener's
    /// profile, so a private tab's peek stays private.
    public async Task<Tab> PeekAsync(Tab opener, Panel host, string url)
    {
        ClosePeek();
        var tab = new Tab(url, "", false, opener.IsPrivate, opener.ProfileName);
        _peekTab = tab;
        var view = await BuildViewAsync(tab, host, visible: true);
        if (_peekTab != tab) { host.Children.Remove(view); view.Close(); return tab; }
        _peekView = view;
        // Esc closes the peek and Ctrl+Enter keeps it as a tab, even while the page has the keyboard.
        await view.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync($$"""
            (() => {
              if (window.top !== window || !window.chrome || !chrome.webview) return;
              const n = '{{_nonce}}';
              const editing = el => !!el && (el.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName));
              addEventListener('keydown', e => {
                let key = null;
                if (e.key === 'Escape' && !editing(document.activeElement)) key = 'peekclose';
                else if (e.key === 'Enter' && (e.ctrlKey || e.altKey)) key = 'peekopen';
                if (!key) return;
                e.preventDefault(); e.stopImmediatePropagation();
                chrome.webview.postMessage({ dungaw: n, key });
              }, true);
            })();
            """);
        // The keyboard moves to the peek once its page is there, so Esc closes it
        // (the click that opened it left focus in the page behind).
        void Focused(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            sender.NavigationCompleted -= Focused;
            if (_peekView == view) view.Focus(FocusState.Programmatic);
        }
        view.CoreWebView2.NavigationCompleted += Focused;
        view.CoreWebView2.Navigate(url);
        view.Focus(FocusState.Programmatic);
        return tab;
    }

    public void ClosePeek()
    {
        _peekTab = null;
        if (_peekView is null) return;
        (_peekView.Parent as Panel)?.Children.Remove(_peekView);
        _peekView.Close();
        _peekView = null;
    }

    public string? PeekUrl => _peekView?.CoreWebView2?.Source;

    async Task ConfigureAsync(Tab tab, CoreWebView2 core, CoreWebView2Environment environment)
    {
        var settings = core.Settings;
        // Read as the view is made: changed later, a page already open keeps what it had.
        settings.IsStatusBarEnabled = _state.Settings.Look.LinkPreview;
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
        // A space's extensions are put in before its first page loads, so they
        // see it from the start.
        if (!tab.IsPrivate && ProfileOpening is not null) await ProfileOpening(core.Profile);

        // For checking the blocker by hand: with DUNGAW_TEST_PAGES set to a folder,
        // https://pages.dungaw.test/ serves it. Local addresses won't do, because
        // the lists switch generic hiding off on localhost.
        if (Environment.GetEnvironmentVariable("DUNGAW_TEST_PAGES") is { Length: > 0 } testPages
            && Directory.Exists(testPages))
            core.SetVirtualHostNameToFolderMapping("pages.dungaw.test", testPages,
                CoreWebView2HostResourceAccessKind.Allow);

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, e) => _shield.OnRequest(tab, e, environment, OpenPagesWith);

        tab.BridgeScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(BridgeScript());
        tab.SharedScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(_shield.SharedScript());
        // Its iframes, so a change of volume reaches a player embedded in the page.
        core.FrameCreated += (_, e) =>
        {
            var frames = _frames.GetOrCreateValue(tab);
            frames.Add(e.Frame);
            e.Frame.Destroyed += (_, _) => frames.Remove(e.Frame);
            e.Frame.NavigationStarting += (_, f) => ScriptletsForFrame(tab, core, f.Uri);
        };

        core.NavigationStarting += async (_, e) =>
        {
            // A tab or window a page just opened, sent on to an ad the lists name
            // ($popup): stopped and closed. Its first few seconds only: what you
            // do in it afterwards is yours.
            if (tab.PopupFrom is { } from)
            {
                if (DateTime.UtcNow - tab.PopupOpened > PopupWatch) tab.PopupFrom = null;
                else if (_shield.BlocksPopup(e.Uri, from))
                {
                    App.Debug($"pop-up blocked as it went on: {Domains.HostOf(e.Uri)} from {Domains.HostOf(from)}");
                    e.Cancel = true;
                    tab.PopupFrom = null;
                    _host.DispatcherQueue.TryEnqueue(() => PopupBlocked?.Invoke(tab));
                    return;
                }
            }
            // A page that has just opened a pop-up, sent on to an ad ($popunder): it stays put.
            if (tab.PopunderSince is { } since && DateTime.UtcNow - since < PopupWatch)
            {
                if (_shield.BlocksPopunder(e.Uri, tab.PageUrl))
                {
                    App.Debug($"pop-under blocked: {Domains.HostOf(e.Uri)} from {Domains.HostOf(tab.PageUrl)}");
                    e.Cancel = true;
                    tab.BlockedCount++;
                    return;
                }
            }
            else tab.PopunderSince = null;
            // A tracking redirect the lists know ($urlskip, $uritransform): straight to
            // where it goes, so the tracker is never asked.
            if (e.NavigationKind == CoreWebView2NavigationKind.NewDocument && !e.RequestHeaders.Contains("Content-Type")
                && _shield.SkipLink(e.Uri) is { } skipTo)
            {
                App.Debug($"link skipped: {Domains.HostOf(e.Uri)} -> {Domains.HostOf(skipTo)}");
                e.Cancel = true;
                _host.DispatcherQueue.TryEnqueue(() => core.Navigate(skipTo));
                return;
            }
            // A page the lists keep from opening ($doc, $all, the malware list's
            // sites): not asked for, and why shown in its place, with a way on.
            if (tab.AllowedPage is { } allowed && allowed == e.Uri) tab.AllowedPage = null;
            else if (_shield.BlockingRuleForPage(e.Uri) is { } stopping)
            {
                App.Debug($"page blocked: {Domains.HostOf(e.Uri)} by {stopping.Text}");
                e.Cancel = true;
                tab.AllowedPage = e.Uri;
                tab.BlockedCount++;
                var html = Shield.BlockedPage.Html(e.Uri, stopping.Text);
                _host.DispatcherQueue.TryEnqueue(() => { try { core.NavigateToString(html); } catch (Exception x) { App.Debug("blocked page: " + x.Message); } });
                return;
            }
            // Tracking parameters taken out of the address before the page is
            // asked for. Only for a new page, not a form being sent or a step
            // back through history.
            if (e.NavigationKind == CoreWebView2NavigationKind.NewDocument
                && !e.RequestHeaders.Contains("Content-Type")
                && _shield.CleanUrl(e.Uri) is { } clean)
            {
                e.Cancel = true;
                _host.DispatcherQueue.TryEnqueue(() => core.Navigate(clean));
                return;
            }
            tab.NavigationId = e.NavigationId;
            tab.PendingTopUri = e.Uri;
            tab.PageUrl = e.Uri;
            tab.IsLoading = true;
            if (!e.IsRedirected) tab.BlockedCount = 0;
            tab.Exemption = _shield.ExemptionsFor(e.Uri);
            tab.FrameHosts.Clear();
            tab.WorkerHosts.Clear();

            // Handed to the engine before this returns, at each address a redirect goes
            // through too: it's then in place before the page's document exists, so the
            // rules are there before the first frame and scriptlets run before the page's
            // own scripts. The page is never cancelled and asked for again for this: the
            // cancelled request had often reached the site already, and used up a
            // sign-in's one-time code.
            await SwapPageScriptAsync(tab, core);
        };
        core.SourceChanged += (_, _) =>
        {
            // Edge's own new-tab page (where an extension's tab lands when the
            // extension reloads or goes): shown as Dungaw's blank tab instead.
            if (core.Source.StartsWith("chrome-search://local-ntp", StringComparison.OrdinalIgnoreCase))
            {
                _host.DispatcherQueue.TryEnqueue(() => MakeBlank(tab));
                return;
            }
            tab.Url = core.Source;
            // Another site may be muted, or not.
            if (_views.ContainsKey(tab)) ApplyMute(tab);
        };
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
        core.NavigationCompleted += (sender, e) =>
        {
            // One given up for a newer one ends after the newer one has started: the
            // page on its way keeps its rules, and is still loading.
            bool latest = e.NavigationId == tab.NavigationId;
            if (latest)
            {
                tab.IsLoading = false;
                tab.PendingTopUri = null;
            }
            if (e.IsSuccess) App.Debug($"page loaded: {Domains.HostOf(core.Source)}");
            else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                App.Debug($"page did not load: {Domains.HostOf(core.Source)} ({e.WebErrorStatus}, HTTP {e.HttpStatusCode})");
            // Not where it set out for: the rules follow the page that's there.
            if (SyncPageUrl(tab, core)) _ = SwapPageScriptAsync(tab, core);
            if (e.IsSuccess && !tab.IsPrivate)
                _state.History.Record(core.Source, core.DocumentTitle, DateTime.UtcNow);
            if (tab == _shown || tab == _shown?.Partner) ResyncSoon();
            ReadGround(tab);
            // Loaded on screen: its picture, once it has settled (taken again as it leaves).
            if (e.IsSuccess) _ = PictureSoonAsync(tab, core);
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
        core.PermissionRequested += (_, e) =>
        {
            if (PermissionAsked is null) return;
            var deferral = e.GetDeferral();
            PermissionAsked(tab, e, deferral);
        };
        core.NewWindowRequested += (sender, e) =>
        {
            App.Debug($"new window: {e.Uri} size={e.WindowFeatures.HasSize} {e.WindowFeatures.Width}x{e.WindowFeatures.Height} " +
                      $"toolbar={e.WindowFeatures.ShouldDisplayToolbar} user={e.IsUserInitiated}");
            // An extension's own pop-up window (Bitwarden's passkey prompt, a login
            // window...): shown in Dungaw's panel, like the extension's popup, not as a tab.
            if (ExtensionWindowRequested is not null && IsExtensionPopupWindow(e))
            {
                var windowDeferral = e.GetDeferral(); _answering++;
                ExtensionWindowRequested(tab, e, windowDeferral);
                return;
            }
            // An ad the lists name ($popup): never opened, clicked for or not.
            var openerUrl = core.Source;
            if (_shield.BlocksPopup(e.Uri, openerUrl))
            {
                App.Debug($"pop-up blocked: {Domains.HostOf(e.Uri)} from {Domains.HostOf(openerUrl)}");
                e.Handled = true;
                tab.BlockedCount++;
                return;
            }
            // Pop-ups nobody clicked for are refused, as in other browsers, unless
            // you let this site open them (site card).
            bool allowed = e.IsUserInitiated
                || (!tab.IsPrivate && _state.Sites.AllowPopups(Domains.HostOf(core.Source)));
            if (!allowed || OpenPopupTab is null) { e.Handled = true; return; }
            // The page that opened it is watched for a moment: sent on to an ad as the
            // pop-up shows the content ($popunder), it stays where it was.
            tab.PopunderSince = DateTime.UtcNow;
            var deferral = e.GetDeferral(); _answering++;
            // A pop-up window with a size or place of its own (a call, a sign-in
            // window) opens as a window of its own, as in other browsers; a link
            // opened in a new tab or window stays behind this page as a tab.
            bool popupWindow = e.WindowFeatures.HasSize || e.WindowFeatures.HasPosition;
            if (popupWindow && PopupWindowRequested is not null)
            {
                PopupWindowRequested(tab, e, deferral);
                return;
            }
            var popup = OpenPopupTab(tab, popupWindow || !e.IsUserInitiated);
            popup.PopupFrom = openerUrl;
            popup.PopupOpened = DateTime.UtcNow;
            _ = AttachPopupAsync(tab, popup, e, deferral);
        };
        core.ContextMenuRequested += (_, e) =>
        {
            ShapeLinkMenu(tab, e, environment);
            OfferDownload(tab, core, e, environment);
            OfferShareQr(tab, core, e, environment);
        };
        core.ContainsFullScreenElementChanged += (_, _) => FullScreenChanged?.Invoke(core.ContainsFullScreenElement);
        core.IsDocumentPlayingAudioChanged += (_, _) =>
        {
            tab.IsPlayingAudio = core.IsDocumentPlayingAudio;
            AudioChanged?.Invoke(tab, core.IsDocumentPlayingAudio);
        };
        core.ContentLoading += (_, _) => { tab.HasContent = true; tab.PageStopped = false; };
        core.DownloadStarting += async (_, e) =>
        {
            var op = e.DownloadOperation;
            // Settings › Downloads › Ask where to save: the panel first. Then fetched by
            // Dungaw itself over several connections when the server allows it
            // (FastDownloads.cs); otherwise by the engine, as before.
            bool ask = AskWhere is not null && _state.Settings.Downloads.AskWhere;
            if (!ask && !Downloads.MayTakeOver(op))
            {
                LeaveToEngine(e, op, null);
                return;
            }
            var deferral = e.GetDeferral();
            bool taken = false, cancelled = false;
            DownloadItem? shown = null;
            try
            {
                if (ask)
                {
                    string? path;
                    try
                    {
                        path = await AskWhere!(new DownloadAsk(tab, op.Uri, core.Source, core.Settings.UserAgent)
                        {
                            EnginePath = e.ResultFilePath,
                            Size = Math.Max(0, op.TotalBytesToReceive),
                            MediaType = op.MimeType,
                        });
                    }
                    catch (Exception ex) { App.Debug("download ask: " + ex.Message); path = e.ResultFilePath; }
                    if (path is null) { e.Cancel = true; cancelled = true; return; }
                    e.ResultFilePath = path;
                }
                if (Downloads.MayTakeOver(op))
                {
                    try
                    {
                        (taken, shown) = await Downloads.TryTakeOverAsync(e, tab.IsPrivate, tab.ProfileName,
                            core.Source, core.Settings.UserAgent);
                    }
                    catch (Exception ex) { App.Debug("download takeover: " + ex.Message); }
                }
                if (!taken) LeaveToEngine(e, op, shown);
            }
            finally
            {
                deferral.Complete();
                // It doesn't need the page, so a tab opened only for it simply goes.
                if ((taken || cancelled) && !tab.HasContent) DownloadOnlyTab?.Invoke(tab);
            }
        };
        void LeaveToEngine(CoreWebView2DownloadStartingEventArgs e, CoreWebView2DownloadOperation op, DownloadItem? shown)
        {
            Downloads.Track(e, tab.IsPrivate, shown);
            if (tab.HasContent) return;
            // A tab opened just for this download would stay empty, so it leaves the
            // row; its page view lives on, hidden, until the download is done (closing
            // it would stop the download).
            _keptForDownloads.Add(tab);
            op.StateChanged += (_, _) =>
            {
                if (op.State == CoreWebView2DownloadState.InProgress || Tabs.Downloads.IsPaused(op)) return;
                _keptForDownloads.Remove(tab);
                if (_closedWhileDownloading.Remove(tab)) Remove(tab);
            };
            DownloadOnlyTab?.Invoke(tab);
        }
        core.WebMessageReceived += (_, e) => OnMessage(tab, core, e);
        if (App.DebuggingAlso("PAGES"))
            MirrorConsole(core, () => "page [" + Domains.HostOf(core.Source) + "]");
        core.ProcessFailed += (sender, e) =>
        {
            App.Debug($"page engine stopped: {e.ProcessFailedKind}, {e.Reason}, exit {e.ExitCode} ({Domains.HostOf(core.Source)})");
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) PageCrashed(tab, core);
            else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) _ = LostPageAsync(tab);
        };
    }

    /// Raised when an extension closed a tab (chrome.tabs.remove): its page is gone.
    public event Action<Tab>? PageClosedByExtension;

    /// A tab or window a page opened turned out to be an ad ($popup), on its way
    /// there: the window closes it.
    public event Action<Tab>? PopupBlocked;

    /// How long a page's new tab or window is watched for being sent on to an ad.
    static readonly TimeSpan PopupWatch = TimeSpan.FromSeconds(10);

    /// A page's own process stopped (it ran out of memory, or hit a bug in the engine).
    /// On screen, it's loaded again; out of sight it sleeps, and loads when you come
    /// back to it. One that stops again and again as it loads isn't tried for ever.
    void PageCrashed(Tab tab, CoreWebView2 core)
    {
        tab.PageStopped = true;
        if (tab != _shown && tab != _shown?.Partner && TrySleep(tab)) return;
        var now = DateTime.UtcNow;
        tab.Crashes.RemoveAll(t => now - t > TimeSpan.FromMinutes(1));
        tab.Crashes.Add(now);
        if (tab.Crashes.Count < 3) { _ = ReloadAsync(tab); return; }
        App.Debug($"page not loaded again: it stopped {tab.Crashes.Count} times in a minute");
        tab.IsLoading = false;
        PageKeepsStopping?.Invoke(tab);
    }

    /// A page that stopped each time it was loaded, and is left as it is.
    public event Action<Tab>? PageKeepsStopping;

    /// A view whose page went with no close request: an extension removed it, or
    /// the engine itself stopped. Only in the first case (the extensions' own page
    /// view still answers a moment later) is the tab closed; an engine that stopped
    /// takes every page with it, and those tabs stay and get their pages back.
    async Task LostPageAsync(Tab tab)
    {
        await Task.Delay(500);
        if (App.WindowGone) return;
        bool helper = Answers(_profileView);
        bool engineAlive = helper || _views.Values.Any(Answers);
        App.Debug($"page lost: engine {(engineAlive ? "alive" : "gone")}");
        if (helper) PageClosedByExtension?.Invoke(tab);
        else if (!engineAlive) await RestartPagesAsync();
    }

    static bool Answers(WebView2? view)
    {
        try { return view?.CoreWebView2?.Source is { Length: > 0 }; }
        catch (Exception) { return false; }
    }

    readonly List<DateTime> _engineStops = [];

    /// The engine stopped, and every page with it. Their views are of no more use: the
    /// tabs sleep, and the one in front is opened again, which starts the engine. Not
    /// when it keeps stopping: then each tab waits to be chosen.
    async Task RestartPagesAsync()
    {
        // Every page it had says so; the first one to get here does it for all.
        var lost = _views.Where(v => !Answers(v.Value)).Select(v => v.Key).ToList();
        if (lost.Count == 0) return;
        foreach (var tab in lost)
        {
            // What it was downloading stopped as well: nothing to keep a closed tab's page for.
            _keptForDownloads.Remove(tab);
            bool closed = _closedWhileDownloading.Remove(tab);
            Remove(tab);
            Forget(tab);
            tab.IsLoading = false;
            tab.PendingTopUri = null;
            if (!closed && tab.Url.Length > 0) tab.IsAsleep = true;
        }
        if (_profileView is { } helper)
        {
            _host.Children.Remove(helper);
            helper.Close();
        }
        _profileView = null;
        _profileViewReady = null;
        _profiles.Clear();
        Downloads.EngineStopped();
        var now = DateTime.UtcNow;
        _engineStops.RemoveAll(t => now - t > TimeSpan.FromMinutes(2));
        _engineStops.Add(now);
        bool again = _engineStops.Count <= 3;
        App.Debug($"engine stopped: {lost.Count} pages let go, {(again ? "opening the one in front again" : "waiting")}");
        EngineStopped?.Invoke(again);
        if (again && _shown is { } shown) await ShowAsync(shown);
        else Arrange(_shown);
    }

    /// The engine stopped and its pages were let go; true when the tab in front is being opened again.
    public event Action<bool>? EngineStopped;

    async Task AttachPopupAsync(Tab opener, Tab popup, CoreWebView2NewWindowRequestedEventArgs e, Windows.Foundation.Deferral deferral)
    {
        var address = e.Uri;
        try
        {
            // Closed already: the window asked for is refused, not left to the engine to open.
            if (await EnsureAsync(popup, navigate: false) is not { } view) { e.Handled = true; return; }
            Attach(opener, view, e, address);
            Arrange(_shown);
        }
        finally
        {
            _answering--; deferral.Complete();
        }
    }

    /// "Open link in new tab" (or private tab) from a page's right-click menu: the
    /// window opens it behind the page.
    public event Action<Tab, string, bool>? OpenLinkRequested;
    /// "Download using Dungaw" on a picture, a video or a link.
    public event Action<DownloadAsk>? DownloadRequested;
    /// Settings › Downloads › Ask where to save: the path chosen, or null to cancel.
    public Func<DownloadAsk, Task<string?>>? AskWhere { get; set; }

    static readonly Dictionary<string, byte[]> _menuIcons = [];

    /// "Download using Dungaw", after the engine's own "Save … as": for a picture or a
    /// video its source (when it's a file at an address, not a stream), else the link.
    void OfferDownload(Tab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e, CoreWebView2Environment environment)
    {
        if (DownloadRequested is null) return;
        var target = e.ContextMenuTarget;
        string? url = null;
        string[] after;
        bool media = target.Kind is CoreWebView2ContextMenuTargetKind.Image or CoreWebView2ContextMenuTargetKind.Video
            or CoreWebView2ContextMenuTargetKind.Audio;
        if (media && target.HasSourceUri && Domains.IsWeb(target.SourceUri))
        {
            url = target.SourceUri;
            after = target.Kind == CoreWebView2ContextMenuTargetKind.Image
                ? ["saveImageAs", "copyImageLocation", "copyImage"]
                : ["saveMediaAs", "saveVideoAs", "saveAudioAs", "copyMediaLocation", "copyVideoLocation", "copyAudioLocation"];
        }
        else if (target.HasLinkUri && Domains.IsWeb(target.LinkUri))
        {
            url = target.LinkUri;
            after = ["saveLinkAs", "copyLinkLocation"];
        }
        else return;
        try
        {
            var items = e.MenuItems;
            int at = -1;
            foreach (var name in after)
            {
                for (int i = 0; i < items.Count && at < 0; i++)
                    if (items[i].Name == name) at = i + 1;
                if (at >= 0) break;
            }
            if (at < 0) at = items.Count;
            var item = environment.CreateContextMenuItem("Download using Dungaw", MenuIcon(), CoreWebView2ContextMenuItemKind.Command);
            var ask = new DownloadAsk(tab, url, core.Source, core.Settings.UserAgent);
            item.CustomItemSelected += (_, _) => _host.DispatcherQueue.TryEnqueue(() => DownloadRequested?.Invoke(ask));
            items.Insert(at, item);
        }
        catch (Exception ex) { App.Debug("download menu: " + ex.Message); }
    }

    /// "Share as QR code" from a page's right-click menu: the address, for a phone.
    public event Action<Tab, string>? ShareQrRequested;

    /// "Share as QR code": a link's address after "Copy link", else the page's own,
    /// before the engine's last items (Inspect). Web addresses only.
    void OfferShareQr(Tab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e, CoreWebView2Environment environment)
    {
        if (ShareQrRequested is null) return;
        var target = e.ContextMenuTarget;
        bool link = target.HasLinkUri && Domains.IsWeb(target.LinkUri);
        // Over text or a field the menu is for editing: nothing to share there.
        if (!link && (target.IsEditable || target.HasSelection)) return;
        var url = link ? target.LinkUri : core.Source;
        if (!Domains.IsWeb(url)) return;
        try
        {
            var items = e.MenuItems;
            int at = -1;
            if (link)
                for (int i = 0; i < items.Count && at < 0; i++)
                    if (items[i].Name == "copyLinkLocation") at = i + 1;
            if (at < 0)
                for (int i = 0; i < items.Count && at < 0; i++)
                    if (items[i].Name == "inspectElement") at = i > 0 && items[i - 1].Kind == CoreWebView2ContextMenuItemKind.Separator ? i - 1 : i;
            if (at < 0) at = items.Count;
            var item = environment.CreateContextMenuItem(link ? "Share link as QR code" : "Share page as QR code", null,
                CoreWebView2ContextMenuItemKind.Command);
            item.CustomItemSelected += (_, _) => _host.DispatcherQueue.TryEnqueue(() => ShareQrRequested?.Invoke(tab, url));
            items.Insert(at, item);
        }
        catch (Exception ex) { App.Debug("share menu: " + ex.Message); }
    }

    /// Dungaw's own mark beside its item.
    static Windows.Storage.Streams.IRandomAccessStream? MenuIcon()
    {
        try
        {
            var name = Look.Palette.Theme == ElementTheme.Dark ? "Dungaw.png" : "Dungaw-light.png";
            if (!_menuIcons.TryGetValue(name, out var icon))
                _menuIcons[name] = icon = File.ReadAllBytes(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", name));
            return new MemoryStream(icon).AsRandomAccessStream();
        }
        catch (IOException) { return null; }
    }

    /// Dungaw has one window, so a link's "Open link in new window" becomes "Open link
    /// in new tab" (which stays behind the page), with "Open link in private tab" after it.
    void ShapeLinkMenu(Tab tab, CoreWebView2ContextMenuRequestedEventArgs e, CoreWebView2Environment environment)
    {
        if (OpenLinkRequested is null || !e.ContextMenuTarget.HasLinkUri) return;
        var url = e.ContextMenuTarget.LinkUri;
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
        var items = e.MenuItems;
        int at = -1;
        for (int i = 0; i < items.Count; i++)
            if (items[i].Name == "openLinkInNewWindow") { at = i; break; }
        try
        {
            var inTab = environment.CreateContextMenuItem("Open link in new tab", null, CoreWebView2ContextMenuItemKind.Command);
            inTab.CustomItemSelected += (_, _) => _host.DispatcherQueue.TryEnqueue(() => OpenLinkRequested?.Invoke(tab, url, false));
            var inPrivate = environment.CreateContextMenuItem("Open link in private tab", null, CoreWebView2ContextMenuItemKind.Command);
            inPrivate.CustomItemSelected += (_, _) => _host.DispatcherQueue.TryEnqueue(() => OpenLinkRequested?.Invoke(tab, url, true));
            if (at >= 0) items.RemoveAt(at); else at = 0;
            items.Insert(at, inTab);
            items.Insert(at + 1, inPrivate);
        }
        catch (Exception ex) { App.Debug("link menu: " + ex.Message); }
    }

    /// Gives a new window's page view to the page that asked for it. If that page
    /// went while the view was being made (an extension's tab, as the extension
    /// reloads), the request is dead (handing it a view crashes), so the view just
    /// opens the address itself.
    void Attach(Tab opener, WebView2 view, CoreWebView2NewWindowRequestedEventArgs e, string address)
    {
        bool alive = IsOpen(opener);
        App.Debug($"new window for {address}: opener {(opener.Title.Length > 0 ? opener.Title : opener.Url)} " +
                  (alive ? "alive" : "gone"));
        if (alive)
        {
            e.NewWindow = view.CoreWebView2;
            e.Handled = true;
        }
        else view.CoreWebView2.Navigate(address);
    }

    // ------------------------------------------------------------ page bridge

    /// Shortcuts that should work while a page has the keyboard, from the command
    /// table: the script listens before the page's own handlers and tells us which
    /// was pressed. Keys are matched by position (KeyboardEvent.code), so they work
    /// on any keyboard layout; the nonce keeps pages from sending these themselves.
    string BridgeScript()
    {
        var keys = new JsonObject();
        foreach (var (command, shortcut) in Commands.CommandTable.Bindings(_state.Settings.Shortcuts))
            if (shortcut.TakenFromPages)
                keys[shortcut.PageId] = new JsonObject { ["id"] = command.Id, ["t"] = command.TypingKeys };
        var json = keys.ToJsonString();
        var peek = _state.Settings.PeekModifier;
        // Alt never reaches pages in WinUI's WebView2 (an earlier build saved it): use Shift.
        if (peek.Contains("Alt", StringComparison.OrdinalIgnoreCase)) peek = "Shift";
        // "Off" (or nothing held) turns peek off: a plain click must stay a plain click.
        bool peekOff = peek.Equals("Off", StringComparison.OrdinalIgnoreCase)
            || !(peek.Contains("Ctrl", StringComparison.OrdinalIgnoreCase) || peek.Contains("Shift", StringComparison.OrdinalIgnoreCase));
        var peekMods = peekOff ? "null" : new JsonObject
        {
            ["c"] = peek.Contains("Ctrl", StringComparison.OrdinalIgnoreCase),
            ["s"] = peek.Contains("Shift", StringComparison.OrdinalIgnoreCase),
            ["a"] = false,
        }.ToJsonString();
        return $$"""
            (() => {
              if (window.top !== window || !window.chrome || !chrome.webview) return;
              const post = chrome.webview.postMessage.bind(chrome.webview);
              const n = '{{_nonce}}';
              const keys = {{json}};
              const editing = el => !!el && (el.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName));
              // After a shortcut that gives the address field the keyboard (Ctrl+T, Ctrl+L),
              // letters typed before it gets there are handed to it, not left to the page.
              const toField = { address: 1, newtab: 1, private: 1 };
              let holdUntil = 0;
              addEventListener('keydown', e => {
                if (Date.now() > holdUntil || e.ctrlKey || e.altKey || e.metaKey) return;
                if (e.key.length !== 1 && e.key !== 'Backspace') return;
                e.preventDefault();
                e.stopImmediatePropagation();
                post({ dungaw: n, typed: e.key === 'Backspace' ? '\b' : e.key });
              }, true);
              addEventListener('blur', () => { holdUntil = 0; }, true);
              addEventListener('keydown', e => {
                // Windows reports Ctrl+Alt as AltGr. Leave it to the page only when it
                // types a character there (an accented letter on many layouts).
                const altGrTyping = e.getModifierState('AltGraph') && e.key.length === 1 && e.key.charCodeAt(0) > 127;
                if (!(e.ctrlKey || e.altKey) || e.metaKey || altGrTyping) return;
                const id = (e.ctrlKey ? 'c' : '') + (e.shiftKey ? 's' : '') + (e.altKey ? 'a' : '') + ':' + e.code;
                const k = keys[id];
                // The engine's own Ctrl+S is never used: saving is Dungaw's command, on whatever key it has.
                if (!k && id === 'c:KeyS') { e.preventDefault(); return; }
                if (!k || (k.t && editing(document.activeElement))) return;
                e.preventDefault();
                e.stopImmediatePropagation();
                if (toField[k.id]) holdUntil = Date.now() + 1500;
                post({ dungaw: n, key: k.id });
              }, true);
              // Peek: the chosen modifier + click on a link previews it over the page.
              const peekMods = {{peekMods}};
              if (peekMods) addEventListener('click', e => {
                if (e.button !== 0 || e.ctrlKey !== peekMods.c || e.shiftKey !== peekMods.s || e.altKey !== peekMods.a) return;
                const a = e.target instanceof Element && e.target.closest('a[href]');
                if (!a || !/^https?:/i.test(a.href)) return;
                e.preventDefault();
                e.stopImmediatePropagation();
                post({ dungaw: n, peek: a.href });
              }, true);
              // Zoom changes devicePixelRatio: the window shows it (WinUI's view has no zoom API).
              const zoom = first => {
                const r = devicePixelRatio;
                post({ dungaw: n, zoom: r, first });
                matchMedia('(resolution: ' + r + 'dppx)').addEventListener('change', () => zoom(false), { once: true });
              };
              zoom(true);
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
            tab.BridgeScriptId = await SwapScriptAsync(core, tab.BridgeScriptId, script);
        }
    }

    /// Something was picked to hide (Ctrl+Shift+H).
    public event Action<Tab, string>? HidePicked;
    /// A page's zoom changed (first: as it loaded, not by a key or the wheel).
    public event Action<Tab, int, bool>? ZoomChanged;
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
                else if (root.TryGetProperty("typed", out var typed) && typed.GetString() is { Length: > 0 } text)
                    TypedAhead?.Invoke(text);

                else if (root.TryGetProperty("peek", out var peek) && peek.GetString() is { } link
                         && Domains.IsWeb(link))
                    PeekRequested?.Invoke(tab, link);
                else if (root.TryGetProperty("zoom", out var zoom) && zoom.TryGetDouble(out var ratio))
                {
                    int percent = ZoomLevels.Percent(ratio, _host.XamlRoot?.RasterizationScale ?? 1);
                    bool first = root.TryGetProperty("first", out var f) && f.ValueKind == JsonValueKind.True;
                    if (percent == tab.Zoom && first) return;
                    tab.Zoom = percent;
                    ZoomChanged?.Invoke(tab, percent, first);
                }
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
                         && reader.Deserialize(StoreJson.Default.ReaderPrefs) is { } prefs)
                    ReaderPrefsChanged?.Invoke(prefs);
            }
        }
        catch (JsonException) { }
    }

    // ------------------------------------------------------------ page tools

    readonly string _actionNonce = Guid.NewGuid().ToString("N");

    /// Ctrl+Shift+H: start (or stop) picking something to hide. "" if the tab has no page, "error: ..." if it failed.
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
        var request = new JsonObject
        {
            ["expression"] = expression,
            ["userGesture"] = userGesture,
            ["awaitPromise"] = true,
            ["returnByValue"] = true,
        }.ToJsonString();
        string reply;
        try { reply = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", request); }
        catch (Exception e) { return "error: " + e.Message; }
        using var doc = JsonDocument.Parse(reply);
        var root = doc.RootElement;
        if (root.TryGetProperty("exceptionDetails", out var ex))
        {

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
            .Replace("__PREFS__", JsonSerializer.Serialize(prefs, StoreJson.Default.ReaderPrefs));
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
    public Task ReloadFromOriginAsync(Tab tab) => ReloadAsync(tab, fromOrigin: true);

    /// Reloads a tab's page with its page script rebuilt first. A reload can run
    /// the script registered earlier before NavigationStarting replaces it, and
    /// that one may be out of date (a page frozen while the rules changed, an
    /// address that never loaded): YouTube's ads came back that way until the
    /// blocker was switched off and on, which rebuilt it first, as this does.
    public async Task ReloadAsync(Tab tab, bool fromOrigin = false)
    {
        // A page whose process stopped never answers about its scripts: waiting for
        // that, it was never loaded again. Loading it renews them (NavigationStarting).
        if (!tab.PageStopped) await RefreshPageScriptAsync(tab);
        if (CoreOf(tab) is not { } core) return;
        if (tab.PageStopped) core.Reload();
        else if (fromOrigin) await core.CallDevToolsProtocolMethodAsync("Page.reload", """{"ignoreCache":true}""");
        else core.Reload();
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
        if (CoreOf(tab) is not { } core) return;
        SyncPageUrl(tab, core);
        if (tab.PageUrl.Length == 0) return;
        await SwapPageScriptAsync(tab, core);
    }

    /// The page as it's loaded now. PageUrl is set as each navigation starts, and
    /// one that never gets there (stopped, failed, handed to a download) leaves it
    /// naming somewhere else, with that address's rules. True when it changed.
    bool SyncPageUrl(Tab tab, CoreWebView2 core)
    {
        string source;
        try { source = core.Source; }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ObjectDisposedException) { return false; }
        // Another page is on its way: the one shown is being left.
        if (tab.PendingTopUri is not null) return false;
        if (source.Length == 0 || source == tab.PageUrl || !Domains.IsWeb(source)) return false;
        tab.PageUrl = source;
        tab.Exemption = _shield.ExemptionsFor(source);
        return true;
    }

    /// Pages that were frozen when the rules changed: brought up to date as they wake.
    readonly HashSet<Tab> _staleScripts = [];

    /// A page shown again after being frozen (or missing a change of rules while
    /// it was): its scripts rebuilt for the rules and its address as they are now,
    /// before anything on it reloads.
    async Task RenewScriptsAsync(Tab tab, CoreWebView2 core)
    {
        try
        {
            tab.SharedScriptId = await SwapScriptAsync(core, tab.SharedScriptId, _shield.SharedScript());
            if (App.WindowGone) return;
            await RefreshPageScriptAsync(tab);
            App.Debug($"shield: scripts renewed for {Domains.HostOf(tab.PageUrl)} as it woke");
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ObjectDisposedException or InvalidOperationException)
        {
            App.Debug("shield: couldn't renew scripts: " + e.Message);
        }
    }

    /// Registers the tab's page script for its page as it is now, then drops the one
    /// it replaces. The engine is given it at once, never behind a swap still going on:
    /// it only answers once the page on its way has begun, which would be too late for
    /// that page, but what it was given before then is in time.
    async Task SwapPageScriptAsync(Tab tab, CoreWebView2 core)
    {
        int number = ++_pageScripts;
        var id = await core.AddScriptToExecuteOnDocumentCreatedAsync(
            _shield.PageScript(tab.PageUrl, tab.Exemption, tab.FrameHosts));
        // Of two at once, the one asked for last stays, whichever is answered first.
        var replaced = id;
        if (number > tab.PageScriptNumber) (replaced, tab.PageScriptId, tab.PageScriptNumber) = (tab.PageScriptId, id, number);
        if (replaced is not null) core.RemoveScriptToExecuteOnDocumentCreated(replaced);
    }

    static int _pageScripts;

    /// A frame about to load from a site with scriptlets the page script doesn't
    /// carry yet: registered again with them, while the frame waits on the network.
    async void ScriptletsForFrame(Tab tab, CoreWebView2 core, string uri)
    {
        var host = Domains.HostOf(uri);
        if (host.Length == 0 || tab.PageUrl.Length == 0 || !Domains.IsWeb(uri)) return;
        tab.WorkerHosts.Add(host);
        if (!tab.FrameHosts.Add(host) || !_shield.HasScriptletsFor(uri)) return;
        await SwapPageScriptAsync(tab, core);
    }


    /// Registers a script for every document from now on, then drops the one it replaces.
    static async Task<string> SwapScriptAsync(CoreWebView2 core, string? previous, string script)
    {
        var id = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
        if (previous is not null) core.RemoveScriptToExecuteOnDocumentCreated(previous);
        return id;
    }

    // ------------------------------------------------------------ app-wide changes

    async void OnRulesUpdated()
    {
        var script = _shield.SharedScript();
        foreach (var (tab, view) in _views.ToList())
        {
            if (view.CoreWebView2 is not { } core) continue;
            try
            {
                // A frozen page isn't woken for this: it's brought up to date when shown.
                if (core.IsSuspended) { _staleScripts.Add(tab); continue; }
                tab.SharedScriptId = await SwapScriptAsync(core, tab.SharedScriptId, script);
                // Its own rules (scriptlets, its site's hiding) come from the lists too.
                if (tab.PageUrl.Length > 0) await SwapPageScriptAsync(tab, core);
            }
            // Closed meanwhile: on to the next, the rest still get the new rules.
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ObjectDisposedException or InvalidOperationException) { }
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

    /// Each space's profile name, to clear what every one of them keeps.
    public Func<IReadOnlyList<string>>? SpaceProfiles { get; set; }

    /// Called as an everyday profile gets a page view (each time: a profile can
    /// close and open again); awaited before the page loads.
    public Func<CoreWebView2Profile, Task>? ProfileOpening { get; set; }

    /// The everyday profiles with a page open now, one each.
    public List<CoreWebView2Profile> OpenProfiles()
    {
        var open = new Dictionary<string, CoreWebView2Profile>();
        foreach (var profile in _profiles.ToList())
        {
            try { if (!profile.IsInPrivateModeEnabled) open.TryAdd(profile.ProfileName, profile); }
            catch (System.Runtime.InteropServices.COMException) { _profiles.Remove(profile); } // already closed
        }
        return open.Values.ToList();
    }

    /// Clears what the engine keeps for browsing in every space: cache, cookies, site data.
    public async Task ClearBrowsingDataAsync()
    {
        var names = (SpaceProfiles?.Invoke() ?? []).Append(Store.SessionState.SharedProfile).Distinct();
        var open = OpenProfiles().ToDictionary(p => p.ProfileName);
        foreach (var name in names)
        {
            if (open.TryGetValue(name, out var profile)) await profile.ClearBrowsingDataAsync();
            // No page of it has opened yet this time, but last time's cookies
            // are still on disk.
            else await WithProfileAsync(name, p => p.ClearBrowsingDataAsync().AsTask());
        }
    }

    /// A deleted space's profile: everything it kept, gone from disk. Its pages
    /// were closed with its tabs.
    public Task DeleteProfileAsync(string name) =>
        name == Store.SessionState.SharedProfile ? Task.CompletedTask
        : WithProfileAsync(name, p => { p.Delete(); return Task.CompletedTask; });

    /// Opens a profile with a page view nobody sees, does something with it and
    /// closes the view.
    async Task WithProfileAsync(string name, Func<CoreWebView2Profile, Task> work)
    {
        var environment = await EnvironmentAsync();
        var view = new WebView2 { Visibility = Visibility.Collapsed };
        _host.Children.Add(view);
        try
        {
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.ProfileName = name;
            await view.EnsureCoreWebView2Async(environment, options);
            await work(view.CoreWebView2.Profile);
        }
        finally
        {
            _host.Children.Remove(view);
            // Deleting a profile closes its views itself.
            try { view.Close(); } catch (System.Runtime.InteropServices.COMException) { }
        }
    }
}
