using System.Text.Json;
using System.Text.Json.Nodes;
using Dungaw.Store;
using Microsoft.UI.Dispatching;
using Microsoft.Web.WebView2.Core;
using Dungaw.Tabs;

namespace Dungaw.Shield;

/// The blocker as the pages see it: decides each request, writes the scripts that
/// hide elements, and keeps the filter lists fresh.
///
/// Requests are stopped inside WebView2's networking, before they are sent: a
/// blocked script is never downloaded, so there is nothing to run or render.
public sealed class ShieldService
{
    readonly AppState _state;
    readonly DispatcherQueue _queue;
    readonly FilterLists _lists = new(AppInfo.PathFor("Filters"));
    readonly DispatcherQueueTimer _refreshTimer;
    /// After a download that failed, the next tries come sooner than the timer's: a
    /// connection that dropped for a moment shouldn't cost hours of old rules.
    static readonly TimeSpan[] RetryAfter = [TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30)];
    readonly DispatcherQueueTimer _retryTimer;
    int _retries;
    volatile FilterSet _set = FilterSet.Empty;
    /// What the YouTube script looks for: the last good copy downloaded, or the built-in one.
    volatile YouTubeRules _youTube = YouTubeRules.Bundled;
    bool _building;

    /// Raised on the UI thread when a new set of rules is in use.
    public event Action? Updated;

    public ShieldService(AppState state, DispatcherQueue queue)
    {
        _state = state;
        _queue = queue;
        _refreshTimer = queue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromHours(3);
        _refreshTimer.Tick += (_, _) => _ = RefreshAsync(force: false);
        _retryTimer = queue.CreateTimer();
        _retryTimer.IsRepeating = false;
        _retryTimer.Tick += (_, _) => _ = RefreshAsync(force: false);
    }

    public FilterSet Rules => _set;

    readonly TaskCompletionSource _firstRules = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// Waits, at most wait, for the rules to be read the first time. They're read
    /// from the lists at launch, off the UI thread, in about half a second; a page
    /// made before then would load with nothing blocked or hidden. At once when
    /// they're ready, or the blocker is off.
    public Task WhenFirstRulesAsync(TimeSpan wait) =>
        _firstRules.Task.IsCompleted || !_state.Settings.BlockerOn
            ? Task.CompletedTask
            : Task.WhenAny(_firstRules.Task, Task.Delay(wait));
    public FilterLists Lists => _lists;
    public bool IsBuilding => _building;

    public IReadOnlyList<FilterListInfo> EnabledLists()
    {
        var s = _state.Settings;
        var known = FilterLists.Known.Where(l => s.EnabledLists?.Contains(l.Id) ?? l.OnByDefault);
        return known.Concat(s.CustomListUrls.Select(FilterLists.Custom)).ToList();
    }

    /// Loads the lists already on disk (or the built-in fallback), then
    /// downloads any that are missing or more than a day old.
    public async Task StartAsync()
    {
        _youTube = await Task.Run(() => _lists.CurrentYouTubeRules());
        await RebuildAsync();
        _refreshTimer.Start();
        _ = RefreshAsync(force: false);
    }

    /// Downloads the lists and YouTube rules that are due (with force, all of them).
    public async Task<ListRefresh> RefreshAsync(bool force)
    {
        var youTube = force || _lists.YouTubeRulesNeedRefresh(DateTime.UtcNow) ? RefreshYouTubeRulesAsync() : null;
        var failed = new List<string>();
        var due = EnabledLists().Where(l => force || _lists.NeedsRefresh(l, DateTime.UtcNow)).ToList();
        if (due.Count > 0)
        {
            var results = await Task.WhenAll(due.Select(l => _lists.DownloadAsync(l)));
            if (results.Any(ok => ok)) await RebuildAsync();
            // One saved with a part missing is still due: not all of it was had.
            var now = DateTime.UtcNow;
            failed.AddRange(due.Where((l, i) => !results[i] || _lists.NeedsRefresh(l, now)).Select(l => l.Name));
        }
        if (youTube is not null && !await youTube) failed.Add("Dungaw's YouTube rules");
        _queue.TryEnqueue(RetryIfStillDue);
        return new(due.Count + (youTube is null ? 0 : 1), failed);
    }

    /// Anything still due after a refresh failed to download: tried again soon, a
    /// few times, then left to the timer.
    void RetryIfStillDue()
    {
        var now = DateTime.UtcNow;
        var failed = EnabledLists().Where(l => _lists.NeedsRefresh(l, now)).Select(l => l.Id).ToList();
        if (_lists.YouTubeRulesNeedRefresh(now)) failed.Add("youtube.json");
        _retryTimer.Stop();
        if (failed.Count == 0) { _retries = 0; return; }
        if (_retries >= RetryAfter.Length)
        {
            _retries = 0;
            App.Debug($"filter lists still not downloaded: {string.Join(", ", failed)}; next try with the timer");
            return;
        }
        _retryTimer.Interval = RetryAfter[_retries++];
        App.Debug($"filter lists not downloaded: {string.Join(", ", failed)}; trying again in {_retryTimer.Interval.TotalMinutes:0} min");
        _retryTimer.Start();
    }

    /// Fetches the YouTube rules; a new copy that passes its checks is used at
    /// once, by pages from then on. False when it couldn't be had.
    async Task<bool> RefreshYouTubeRulesAsync()
    {
        var isNew = await _lists.DownloadYouTubeRulesAsync();
        if (isNew == true)
        {
            _youTube = await Task.Run(() => _lists.CurrentYouTubeRules());
            _queue.TryEnqueue(() => Updated?.Invoke());
        }
        return isNew is not null;
    }

    int _build;

    /// Builds the rules again from the enabled lists, off the UI thread. Asked again
    /// before it's done (lists switched one after the other), only the last one counts:
    /// an earlier one that finished later would put the older choice back.
    public async Task RebuildAsync()
    {
        int build = Interlocked.Increment(ref _build);
        _building = true;
        var lists = EnabledLists();
        try
        {
            var set = await Task.Run(() =>
            {
                var texts = lists.Select(l => (Text: _lists.Cached(l), List: l))
                    .Where(t => t.Text is not null)
                    .Select(t => new ListText(t.Text!, t.List.Trusted, t.List.BlocksPages)).ToList();
                if (texts.Count == 0) texts.Add(new ListText(BuiltinFilters.Text));
                return FilterSet.FromLists(texts);
            });
            if (build != Volatile.Read(ref _build)) return;
            _set = set;
        }
        finally
        {
            if (build == Volatile.Read(ref _build))
            {
                _building = false;
                // Ready or not, the first pages wait no longer.
                _firstRules.TrySetResult();
            }
        }
        // Reading the lists leaves tens of megabytes behind.
        Tidy.Soon();
        _queue.TryEnqueue(() => Updated?.Invoke());
    }

    // ------------------------------------------------------------ per site

    public bool IsOffFor(string pageUrl)
    {
        if (!_state.Settings.BlockerOn) return true;
        var site = SiteOf(pageUrl);
        return site.Length > 0 && _state.Settings.BlockerOffSites.Contains(site);
    }

    sealed record PageSite(string Url, string Site);
    PageSite _lastSite = new("", "");

    /// The site of a page's address. Asked for each request the page makes, with
    /// the same address every time, so the last answer is kept rather than the
    /// address being parsed again.
    string SiteOf(string pageUrl)
    {
        var last = _lastSite;
        if (string.Equals(last.Url, pageUrl, StringComparison.Ordinal)) return last.Site;
        var host = Domains.HostOf(pageUrl);
        var site = host.Length > 0 ? Domains.Site(host) : "";
        _lastSite = new(pageUrl, site);
        return site;
    }

    public void SetOffFor(string pageUrl, bool off)
    {
        var host = Domains.HostOf(pageUrl);
        if (host.Length == 0) return;
        var site = Domains.Site(host);
        bool changed = off ? _state.Settings.BlockerOffSites.Add(site) : _state.Settings.BlockerOffSites.Remove(site);
        if (changed) _state.SettingsChanged();
    }

    public PageExemption ExemptionsFor(string pageUrl) =>
        IsWeb(pageUrl) ? _set.Network.ExemptionsFor(pageUrl) : PageExemption.None;

    // ------------------------------------------------------------ requests

    /// Called for every request a page or a worker makes (on the UI thread, so it must
    /// be quick). openPages: the tabs with a page open in tab's profile, tab first.
    public void OnRequest(Tab tab, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Environment environment,
        Func<Tab, List<Tab>> openPages)
    {
        var uri = e.Request.Uri;
        if (!IsWeb(uri)) return;
        var context = e.ResourceContext;
        if (e.RequestedSourceKind is CoreWebView2WebResourceRequestSourceKinds.SharedWorker
            or CoreWebView2WebResourceRequestSourceKinds.ServiceWorker)
        {
            OnWorkerRequest(uri, e, environment, openPages(tab));
            return;
        }
        // The page itself is never blocked; a frame inside it can be.
        if (context == CoreWebView2WebResourceContext.Document && uri == tab.PendingTopUri) return;

        // Frames within frames too, which FrameHosts never hears of.
        if (context == CoreWebView2WebResourceContext.Document) tab.WorkerHosts.Add(Domains.HostOf(uri));

        var page = tab.PageUrl;
        if (page.Length == 0 || IsOffFor(page)) return;
        if ((tab.Exemption & PageExemption.Document) != 0) return;
        Judge(uri, page, tab, e, environment);
    }

    /// A shared or service worker's request: judged by the worker's own site, not by
    /// the page of whichever tab was offered it (WorkerRequests). The first tab to
    /// answer settles it: no other is asked, so it's counted here for the right one.
    void OnWorkerRequest(string uri, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Environment environment, List<Tab> tabs)
    {
        var kind = e.RequestedSourceKind == CoreWebView2WebResourceRequestSourceKinds.SharedWorker ? WorkerKind.Shared : WorkerKind.Service;
        var pages = tabs.ConvertAll(t => new WorkerPage(t.PageUrl, t.WorkerHosts, t.PendingTopUri,
            (t.Exemption & PageExemption.Document) != 0));
        var decision = WorkerRequests.Decide(kind, uri, HeaderOf(e.Request, "Origin"), HeaderOf(e.Request, "Referer"), pages, IsOffFor);
        if (decision.JudgeAs is { } site)
            Judge(uri, site, decision.CountFor < 0 ? null : tabs[decision.CountFor], e, environment);
    }

    /// Answers a request the lists stop, redirect or clean, as one made by page, and
    /// counts a blocked one on countOn.
    void Judge(string uri, string page, Tab? countOn, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Environment environment)
    {
        // YouTube tests for a blocker with this one-line script: let it run on its
        // pages, so its ad-blocker wall has no reason to go up (the ads are taken
        // out of the player's data instead: YouTubeScript).
        if (uri.Contains("static.doubleclick.net/instream/ad_status.js", StringComparison.Ordinal)
            && _youTube.IsYouTube(Domains.HostOf(page))) return;
        var type = TypeOf(e.ResourceContext);
        var request = Request.Create(uri, page, type, e.Request.Method);
        var set = _set;
        var result = set.Network.Match(request);
        if (result.Blocked)
        {
            // $redirect: a harmless stand-in of the same kind, so a page waiting on
            // what was blocked carries on; otherwise just refused.
            e.Response = set.Network.RedirectFor(request, result) is { } name && StandIns.For(name) is { } standIn
                ? environment.CreateWebResourceResponse(new MemoryStream(standIn.Body).AsRandomAccessStream(), 200, "OK",
                    $"Content-Type: {standIn.ContentType}\r\n{CorsHeaders(e.Request)}Cache-Control: no-store")
                : environment.CreateWebResourceResponse(null, 403, "Blocked", "");
            if (countOn is not null) countOn.BlockedCount++;
            return;
        }
        // $removeparam on what a page loads: sent on to the address without the
        // tracking parameters (WebView2 can't change a request's address, but follows a redirect).
        if (type != ResourceType.Subdocument && set.Query.Clean(uri, page, type) is { } clean)
            e.Response = environment.CreateWebResourceResponse(null, 307, "Temporary Redirect",
                $"Location: {clean}\r\n{CorsHeaders(e.Request)}Cache-Control: no-store");
    }

    /// A made-up answer to a request from another site is let through as the real
    /// one would be: the asking page's origin allowed, with its credentials.
    static string CorsHeaders(CoreWebView2WebResourceRequest request)
    {
        var origin = HeaderOf(request, "Origin");
        return origin.Length > 0 && origin != "null"
            ? $"Access-Control-Allow-Origin: {origin}\r\nAccess-Control-Allow-Credentials: true\r\nVary: Origin\r\n"
            : "Access-Control-Allow-Origin: *\r\n";
    }

    /// A request's header, or "" when it isn't sent.
    static string HeaderOf(CoreWebView2WebResourceRequest request, string name)
    {
        try { return request.Headers.Contains(name) ? request.Headers.GetHeader(name) : ""; }
        catch (Exception) { return ""; }
    }

    /// Whether the page that just opened a pop-up is being sent on, at url, to an
    /// ad the lists name ($popunder): the pop-up shows the content, this page the ad.
    public bool BlocksPopunder(string url, string pageUrl)
    {
        if (!Domains.IsWeb(url) || !Domains.IsWeb(pageUrl) || IsOffFor(pageUrl)) return false;
        return _set.Network.Match(Request.Create(url, pageUrl, ResourceType.Popunder)).Blocked;
    }

    /// Where a page's address really goes ($urlskip, $uritransform), or null.
    public string? SkipLink(string url) => IsOffFor(url) ? null : _set.Links.Skip(url);

    /// Whether a new tab or window the page at openerUrl opens, at url, is one the
    /// lists' $popup rules name (pop-under ads on streaming sites, mostly): it's
    /// closed before it shows. A click doesn't let it through: those ads come on
    /// the first click anywhere on the page.
    public bool BlocksPopup(string url, string openerUrl)
    {
        if (!Domains.IsWeb(url) || !Domains.IsWeb(openerUrl) || IsOffFor(openerUrl)) return false;
        if ((ExemptionsFor(openerUrl) & PageExemption.Document) != 0) return false;
        return _set.Network.Match(Request.Create(url, openerUrl, ResourceType.Popup)).Blocked;
    }

    /// The rule that keeps a page from opening at all ($doc or $all rules, and the
    /// malware list's sites), or null. Nothing where the blocker is off for that
    /// site, or the lists make an exception for the page.
    public NetworkRule? BlockingRuleForPage(string url)
    {
        if (!Domains.IsWeb(url) || IsOffFor(url)) return null;
        if ((ExemptionsFor(url) & PageExemption.Document) != 0) return null;
        var result = _set.Network.Match(Request.Create(url, url, ResourceType.Document));
        return result.Blocked ? result.Rule : null;
    }

    /// Web pages, and their sockets.
    static bool IsWeb(string uri) =>
        Domains.IsWeb(uri)
        || uri.StartsWith("wss:", StringComparison.OrdinalIgnoreCase)
        || uri.StartsWith("ws:", StringComparison.OrdinalIgnoreCase);

    static ResourceType TypeOf(CoreWebView2WebResourceContext context) => context switch
    {
        CoreWebView2WebResourceContext.Document => ResourceType.Subdocument,
        CoreWebView2WebResourceContext.Stylesheet => ResourceType.Stylesheet,
        CoreWebView2WebResourceContext.Image => ResourceType.Image,
        CoreWebView2WebResourceContext.Media or CoreWebView2WebResourceContext.TextTrack => ResourceType.Media,
        CoreWebView2WebResourceContext.Font => ResourceType.Font,
        CoreWebView2WebResourceContext.Script => ResourceType.Script,
        CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch
            or CoreWebView2WebResourceContext.EventSource => ResourceType.XmlHttpRequest,
        CoreWebView2WebResourceContext.Websocket => ResourceType.WebSocket,
        CoreWebView2WebResourceContext.Ping or CoreWebView2WebResourceContext.CspViolationReport => ResourceType.Ping,
        _ => ResourceType.Other,
    };

    // ------------------------------------------------------------ element hiding

    /// Added to every page at creation: the generic hiding rules every site gets,
    /// as one constructed stylesheet. The page script below can take rules back
    /// out of it, or drop it, whichever of the two runs first. YouTube's ad
    /// stripping is here too, not in the page script: this one is in place from
    /// the moment the page view is made, so it's never late for the first page
    /// (a tab waking from sleep, a link opened behind the page), which the page
    /// script, registered as each page starts loading, can be.
    public string SharedScript()
    {
        // The same for every page until the rules change: made once, not per tab.
        var set = _set;
        var youTube = _youTube;
        if (_shared is { } made && made.For == set && made.YouTube == youTube) return made.Script;
        var script = MakeSharedScript(set, youTube);
        _shared = (set, youTube, script);
        return script;
    }

    (FilterSet For, YouTubeRules YouTube, string Script)? _shared;

    static string MakeSharedScript(FilterSet set, YouTubeRules youTube)
    {
        var css = JsText.Of(set.Cosmetic.SharedCss());
        return $$"""
            (() => {
              // Once a page: a pop-up's view can be given it twice.
              if (document.__dungawShared) return;
              const s = new CSSStyleSheet();
              s.replaceSync({{css}});
              Object.defineProperty(document, '__dungawShared', { value: s });
              const p = document.__dungawPlan;
              if (p) { if (p.noShared) return; __dungawPrune(s, p.remove); }
              document.adoptedStyleSheets = [...document.adoptedStyleSheets, s];
            })();
            """ + YouTubeScript(youTube);
    }

    // ------------------------------------------------------------ addresses

    /// The page's address without the tracking parameters the lists take out
    /// ($removeparam), or null when there are none to take.
    public string? CleanUrl(string url) => IsOffFor(url) ? null : _set.Query.Clean(url);

    // ------------------------------------------------------------ scriptlets

    /// Whether a page or frame at url would run any scriptlets.
    public bool HasScriptletsFor(string url) =>
        IsWeb(url) && !IsOffFor(url)
        && (_set.Scriptlets.For(Domains.HostOf(url)).Count > 0 || _set.Csp.For(url) is not null);

    /// The scriptlets for a page, and for the frames in it seen so far, by host.
    /// The script goes to every frame and each runs its own host's, before any
    /// of the frame's own scripts. Empty when none apply.
    string ScriptletScript(string pageUrl, PageExemption exemption, IEnumerable<string>? frameHosts)
    {
        if (IsOffFor(pageUrl) || !IsWeb(pageUrl) || _set.Scriptlets.IsEmpty) return "";
        var byHost = new Dictionary<string, List<string[]>>(StringComparer.Ordinal);
        void Add(string host, PageExemption hostExemption)
        {
            if (host.Length == 0 || byHost.ContainsKey(host)) return;
            var calls = _set.Scriptlets.For(host, hostExemption);
            if (calls.Count > 0) byHost[host] = calls.Select(c => c.Args.Prepend(c.Name).ToArray()).ToList();
        }
        Add(Domains.HostOf(pageUrl), exemption);
        foreach (var host in frameHosts ?? [])
            Add(host, _set.Network.ExemptionsFor("https://" + host + "/"));
        if (byHost.Count == 0) return "";
        // Concatenated, not interpolated: the library is full of braces.
        return "(() => {\n"
            + "  const byHost = " + JsonSerializer.Serialize(byHost, ScriptJson.Default.DictionaryStringListStringArray) + ";\n"
            + "  let host = location.hostname;\n"
            + "  if (!host) try { host = parent.location.hostname; } catch (e) { }\n"
            + "  const calls = byHost[host];\n"
            // Once a page: the last page's script is still there as a page of the same site begins.
            + "  if (!calls || document.__dungawScriptlets) return;\n"
            + "  Object.defineProperty(document, '__dungawScriptlets', { value: true });\n"
            + "  (" + ScriptletFilters.Library + ")(calls);\n"
            + "})();\n";
    }

    /// Added when a page starts loading: what that site gets on top of the shared
    /// sheet, and the scriptlets for it and for the frames seen in it so far.
    public string PageScript(string pageUrl, PageExemption exemption, IEnumerable<string>? frameHosts = null)
    {
        return HidingScript(pageUrl, exemption) + ScriptletScript(pageUrl, exemption, frameHosts);
    }

    string HidingScript(string pageUrl, PageExemption exemption)
    {
        var host = Domains.HostOf(pageUrl);
        var plan = IsOffFor(pageUrl) || !IsWeb(pageUrl)
            ? new CosmeticFilters.PagePlan("", [], true)
            : _set.Cosmetic.PlanFor(host, exemption);
        var json = new JsonObject
        {
            ["host"] = host,
            ["css"] = plan.SpecificCss,
            ["remove"] = new JsonArray([.. plan.RemoveFromShared.Select(s => (JsonNode?)s)]),
            ["noShared"] = plan.NoShared,
            // The blocker is off here: YouTube's part of the shared script stands aside.
            ["off"] = IsOffFor(pageUrl),
            // What you hid here yourself: applied even where the blocker is off.
            ["user"] = IsWeb(pageUrl) ? _state.Hidden.CssFor(host) : "",
            // Procedural hiding (:has-text and the like): its steps, for the engine.
            ["procedural"] = new JsonArray([.. (plan.Procedural ?? []).Select(steps => JsonNode.Parse(steps))]),
            // $csp: a policy the lists add to this page.
            ["csp"] = IsOffFor(pageUrl) || !IsWeb(pageUrl) || (exemption & PageExemption.Document) != 0 ? "" : _set.Csp.For(pageUrl) ?? "",
        }.ToJsonString();
        return $$"""
            (() => {
              const p = {{json}};
              // The last page's script is still there as the next page begins: another
              // site's rules aren't for here (a frame goes by the page it's in).
              let site = location.hostname;
              try { const up = location.ancestorOrigins; if (up.length) site = new URL(up[up.length - 1]).hostname; } catch (e) { }
              if (site && site !== p.host) return;
              window.__dungawPrune = window.__dungawPrune || {{CosmeticFilters.PruneScript}};
              document.__dungawPlan = p;
              document.__dungawSite = p.host;
              const g = document.__dungawShared;
              if (g) {
                if (p.noShared) document.adoptedStyleSheets = document.adoptedStyleSheets.filter(x => x !== g);
                else __dungawPrune(g, p.remove);
              }
              const y = window.__dungawYouTubeSheet;
              if (y && p.off) document.adoptedStyleSheets = document.adoptedStyleSheets.filter(x => x !== y);
              if (p.css) {
                const s = new CSSStyleSheet();
                s.replaceSync(p.css);
                document.adoptedStyleSheets = [...document.adoptedStyleSheets, s];
              }
              if (p.user && window.top === window) {
                const u = new CSSStyleSheet();
                u.replaceSync(p.user);
                Object.defineProperty(window, '__dungawUserSheet', { value: u, configurable: true });
                document.adoptedStyleSheets = [...document.adoptedStyleSheets, u];
              }
              // Procedural hiding, run as the page builds itself and whenever it changes.
              if (p.procedural.length && location.hostname === p.host)
                ({{CosmeticFilters.ProceduralScript}})(p.procedural);
              // $csp: the page's own policy, as if the site had sent it, put first in
              // its head the moment there is one, before any of its scripts runs.
              if (p.csp && window.top === window && !document.__dungawCsp) {
                Object.defineProperty(document, '__dungawCsp', { value: true });
                const put = head => {
                  const m = document.createElement('meta');
                  m.httpEquiv = 'Content-Security-Policy';
                  m.content = p.csp;
                  head.prepend(m);
                };
                if (document.head) put(document.head);
                else {
                  const watch = new MutationObserver(() => {
                    if (!document.head) return;
                    watch.disconnect();
                    put(document.head);
                  });
                  watch.observe(document, { childList: true, subtree: true });
                }
              }
            })();
            """;
    }

    // ------------------------------------------------------------ YouTube

    /// YouTube's ads, which no network rule stops: YouTube announces them in the
    /// player's own data (the page's ytInitialPlayerResponse, then each player
    /// answer) and plays them from the same servers as the video. So on its
    /// hosts, in every frame, this takes the ad schedule (the rules' adKeys:
    /// adPlacements, adSlots...) out of anything shaped like a player answer
    /// (holding one of the rules' playerMarkers), as the page parses it, before the player reads it: on its own, as
    /// another answer's playerResponse, in a list of those (get_watch), or sent
    /// ahead with a link (resolve_url). The blank frames YouTube makes inside its
    /// pages are covered too: their fetch and JSON would hand a player its ads
    /// untouched. Anything of
    /// another shape is handed on as it came, so a change at YouTube leaves the
    /// video playing, with its ads, rather than broken.
    ///
    /// An ad that plays all the same is muted, its Skip pressed as soon as
    /// YouTube offers it, and the sound given back after; and the ad slots in
    /// YouTube's pages are hidden. Dungaw's own, after the approach Search
    /// (github.com/driceroland/Search) documents; it sends nothing anywhere and
    /// runs nothing it is given.
    ///
    /// Part of the shared script, so it's in every page; where the blocker is
    /// off, the page script says so (its plan's off) and this leaves things be.
    ///
    /// The names and selectors it looks for are data (YouTubeRules), handed in as
    /// JSON: they're only ever compared, looked up or used as CSS, never run.
    static string YouTubeScript(YouTubeRules rules)
    {
        static JsonArray Array(string[] items) => new([.. items.Select(s => (JsonNode?)s)]);
        var data = new JsonObject
        {
            ["hosts"] = Array(rules.Hosts),
            ["adKeys"] = Array(rules.AdKeys),
            ["markers"] = Array(rules.PlayerMarkers),
            ["player"] = rules.Player,
            ["adShowing"] = Array(rules.AdShowing),
            ["skip"] = Array(rules.SkipButtons),
            ["hide"] = rules.HideCss(),
        }.ToJsonString();
        return $$"""
        (() => {
          const y = {{data}};
          // A blank frame has no host of its own: it's the page's that made it.
          const hostOf = w => {
            try { while (!w.location.hostname && w.parent !== w) w = w.parent; return w.location.hostname; }
            catch (e) { return ''; }
          };
          if (!y.hosts.includes(hostOf(window)) || window.__dungawYouTube) return;
          Object.defineProperty(window, '__dungawYouTube', { value: true });
          const off = () => { const p = document.__dungawPlan; return !!(p && p.off); };
          const adKeys = y.adKeys;
          const isPlayer = o => !!o && typeof o === 'object' && !Array.isArray(o) && y.markers.some(k => k in o);
          const find = (root, selector) => { try { return root.querySelector(selector); } catch (e) { return null; } };
          const strip = o => {
            try {
              if (!o || typeof o !== 'object' || off()) return o;
              for (const part of Array.isArray(o) ? o : [o]) {
                const ahead = part?.endpoint?.watchEndpoint?.unserializedPrefetchData;
                for (const answer of [part, part?.playerResponse, ahead?.playerResponse])
                  if (isPlayer(answer)) for (const key of adKeys) if (key in answer) delete answer[key];
              }
            } catch (e) { }
            return o;
          };
          // The first page's player data, as the page sets it.
          let initial;
          try {
            Object.defineProperty(window, 'ytInitialPlayerResponse', {
              configurable: true, get: () => initial, set: v => { initial = strip(v); },
            });
          } catch (e) { }
          // Every later player answer, however the page reads it. Proxies, so the
          // page still sees native functions when it looks.
          const apply = Reflect.apply;
          JSON.parse = new Proxy(JSON.parse, { apply: (f, self, args) => strip(apply(f, self, args)) });
          Response.prototype.json = new Proxy(Response.prototype.json, {
            apply: (f, self, args) => apply(f, self, args).then(strip),
          });
          // A blank frame has no player and no page to tidy.
          if (!location.hostname) return;

          // An ad playing all the same: muted, skipped as soon as YouTube lets it
          // be, and the sound given back after. Never sped up: YouTube can see
          // that, as no one watching could do it. Checked the moment the player
          // turns to an ad, not only on the timer: out of sight, a page's timers
          // slow to once a second or less, and an ad would be heard until the next.
          let mutedHere = false;
          const watched = new WeakSet();
          const check = () => {
            if (off()) return;
            const player = find(document, y.player);
            if (!player) return;
            if (!watched.has(player)) {
              watched.add(player);
              new MutationObserver(check).observe(player, { attributes: true, attributeFilter: ['class'] });
            }
            const video = player.querySelector('video');
            if (!video) return;
            if (y.adShowing.some(c => player.classList.contains(c))) {
              if (!video.muted) { video.muted = true; mutedHere = true; }
              for (const selector of y.skip) {
                const skip = find(player, selector);
                if (skip) { skip.click(); break; }
              }
            } else if (mutedHere) { video.muted = false; mutedHere = false; }
          };
          setInterval(check, 300);

          // The ad slots in YouTube's own pages (taken out by the page script
          // where the blocker is off, whichever of the two runs first).
          const sheet = new CSSStyleSheet();
          Object.defineProperty(window, '__dungawYouTubeSheet', { value: sheet });
          sheet.replaceSync(y.hide);
          if (!off()) document.adoptedStyleSheets = [...document.adoptedStyleSheets, sheet];
        })();
        """;
    }

    /// Replaces what's hidden on an open page (after Unhide), without reloading it.
    public string UserCssScript(string host)
    {
        var css = JsText.Of(_state.Hidden.CssFor(host));
        return $$"""
            (() => {
              let u = window.__dungawUserSheet;
              if (!u) {
                u = new CSSStyleSheet();
                Object.defineProperty(window, '__dungawUserSheet', { value: u, configurable: true });
                document.adoptedStyleSheets = [...document.adoptedStyleSheets, u];
              }
              u.replaceSync({{css}});
            })();
            """;
    }
}
