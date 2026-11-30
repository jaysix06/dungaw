using System.Text.Json;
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
    volatile FilterSet _set = FilterSet.Empty;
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
    }

    public FilterSet Rules => _set;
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
        await RebuildAsync();
        _refreshTimer.Start();
        _ = RefreshAsync(force: false);
    }

    public async Task RefreshAsync(bool force)
    {
        var due = EnabledLists().Where(l => force || _lists.NeedsRefresh(l, DateTime.UtcNow)).ToList();
        if (due.Count == 0) return;
        var results = await Task.WhenAll(due.Select(l => _lists.DownloadAsync(l)));
        if (results.Any(ok => ok)) await RebuildAsync();
    }

    /// Builds the rules again from the enabled lists, off the UI thread.
    public async Task RebuildAsync()
    {
        _building = true;
        var lists = EnabledLists();
        var set = await Task.Run(() =>
        {
            var texts = lists.Select(_lists.Cached).OfType<string>().ToList();
            if (texts.Count == 0) texts.Add(BuiltinFilters.Text);
            return FilterSet.FromLists(texts);
        });
        _set = set;
        _building = false;
        _queue.TryEnqueue(() => Updated?.Invoke());
    }

    // ------------------------------------------------------------ per site

    public bool IsOffFor(string pageUrl)
    {
        if (!_state.Settings.BlockerOn) return true;
        var host = Domains.HostOf(pageUrl);
        return host.Length > 0 && _state.Settings.BlockerOffSites.Contains(Domains.Site(host));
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

    /// Called for every request a page makes (on the UI thread, so it must be quick).
    public void OnRequest(Tab tab, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Environment environment)
    {
        var uri = e.Request.Uri;
        if (!IsWeb(uri)) return;
        var context = e.ResourceContext;
        // The page itself is never blocked; a frame inside it can be.
        if (context == CoreWebView2WebResourceContext.Document && uri == tab.PendingTopUri) return;

        var page = tab.PageUrl;
        if (page.Length == 0 || IsOffFor(page)) return;
        if ((tab.Exemption & PageExemption.Document) != 0) return;

        var result = _set.Network.Match(Request.Create(uri, page, TypeOf(context)));
        if (!result.Blocked) return;
        e.Response = environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        tab.BlockedCount++;
    }

    static bool IsWeb(string uri) =>
        uri.StartsWith("https:", StringComparison.OrdinalIgnoreCase)
        || uri.StartsWith("http:", StringComparison.OrdinalIgnoreCase)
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
    /// out of it, or drop it, whichever of the two runs first.
    public string SharedScript()
    {
        var css = JsonSerializer.Serialize(_set.Cosmetic.SharedCss);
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
            """;
    }

    /// Added when a page starts loading: what that site gets on top of the shared sheet.
    public string PageScript(string pageUrl, PageExemption exemption)
    {
        var host = Domains.HostOf(pageUrl);
        var plan = IsOffFor(pageUrl) || !IsWeb(pageUrl)
            ? new CosmeticFilters.PagePlan("", [], true)
            : _set.Cosmetic.PlanFor(host, exemption);
        var json = JsonSerializer.Serialize(new
        {
            host,
            css = plan.SpecificCss,
            remove = plan.RemoveFromShared,
            noShared = plan.NoShared,
            // What you hid here yourself: applied even where the blocker is off.
            user = IsWeb(pageUrl) ? _state.Hidden.CssFor(host) : "",
        });
        return $$"""
            (() => {
              const p = {{json}};
              window.__dungawPrune = window.__dungawPrune || ((sheet, list) => {
                if (!list || !list.length) return;
                const drop = new Set(list);
                for (let i = sheet.cssRules.length - 1; i >= 0; i--)
                  if (drop.has(sheet.cssRules[i].selectorText)) sheet.deleteRule(i);
              });
              document.__dungawPlan = p;
              document.__dungawSite = p.host;
              const g = document.__dungawShared;
              if (g) {
                if (p.noShared) document.adoptedStyleSheets = document.adoptedStyleSheets.filter(x => x !== g);
                else __dungawPrune(g, p.remove);
              }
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
            })();
            """;
    }

    /// Replaces what's hidden on an open page (after Unhide), without reloading it.
    public string UserCssScript(string host)
    {
        var css = JsonSerializer.Serialize(_state.Hidden.CssFor(host));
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
