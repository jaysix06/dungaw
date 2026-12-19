using System.Text;

namespace Dungaw.Shield;

/// What a $redirect rule hands a page in place of what it blocked: a harmless
/// stand-in of the same kind (an empty script, a blank image, a short silence),
/// or, for an ad or analytics library a page waits on, a small one of Dungaw's
/// own that answers its calls with "no ads" and calls its callbacks, so the page
/// carries on as if it had loaded. The names are uBlock Origin's, so the lists'
/// rules work as written; everything served is Dungaw's own, written from each
/// library's published API (and the two media files made for Dungaw with ffmpeg).
public static class StandIns
{
    public sealed record StandIn(string ContentType, byte[] Body);

    static readonly Dictionary<string, Func<StandIn>> Makers = new(StringComparer.Ordinal);
    static readonly Dictionary<string, StandIn> Made = new(StringComparer.Ordinal);

    static void Add(Func<StandIn> make, params string[] names)
    {
        foreach (var name in names) Makers[name] = make;
    }

    static Func<StandIn> Text(string type, string text) => () => new(type, Encoding.UTF8.GetBytes(text));
    static Func<StandIn> Script(string text) => Text("text/javascript; charset=utf-8", text);
    static Func<StandIn> Image(int w, int h) => () => new("image/png", Wall.Png.Encode(w, h, new byte[w * h * 4]));
    static Func<StandIn> Resource(string type, string file) => () =>
    {
        using var stream = typeof(StandIns).Assembly.GetManifestResourceStream("Dungaw.Shield.StandIns." + file)!;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return new(type, copy.ToArray());
    };

    static StandIns()
    {
        Add(Script("(function () {})();\n"), "noopjs", "noop.js", "abp-resource:blank-js");
        Add(Text("text/plain", ""), "nooptext", "noop.txt", "empty", "abp-resource:blank-text");
        Add(Text("text/css", ""), "noopcss", "noop.css", "abp-resource:blank-css");
        Add(Text("text/html; charset=utf-8", "<!doctype html><html><head></head><body></body></html>"),
            "noopframe", "noop.html", "abp-resource:blank-html");
        Add(Text("application/json", "{}"), "noopjson", "noop.json");
        Add(Text("text/xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><VAST version=\"2.0\"></VAST>"), "noopvast-2.0", "noop-vast2.xml");
        Add(Text("text/xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><VAST version=\"3.0\"></VAST>"), "noopvast-3.0", "noop-vast3.xml");
        Add(Text("text/xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><VAST version=\"4.0\"></VAST>"), "noopvast-4.0", "noop-vast4.xml");
        Add(Text("text/xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><vmap:VMAP xmlns:vmap=\"http://www.iab.net/videosuite/vmap\" version=\"1.0\"></vmap:VMAP>"),
            "noopvmap-1.0", "noop-vmap1.0.xml");
        // The smallest transparent GIF there is: a 1x1 image, its one colour transparent.
        Add(() => new("image/gif", Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7")),
            "1x1.gif", "1x1-transparent.gif", "abp-resource:1x1-transparent-gif");
        Add(Image(2, 2), "2x2.png", "2x2-transparent.png", "abp-resource:2x2-transparent-png");
        Add(Image(3, 2), "3x2.png", "3x2-transparent.png", "abp-resource:3x2-transparent-png");
        Add(Image(32, 32), "32x32.png", "32x32-transparent.png", "abp-resource:32x32-transparent-png");
        Add(Resource("audio/mpeg", "noop-0.1s.mp3"), "noopmp3-0.1s", "noop-0.1s.mp3", "abp-resource:blank-mp3");
        Add(Resource("video/mp4", "noop-1s.mp4"), "noopmp4-1s", "noop-1s.mp4", "abp-resource:blank-mp4");

        Add(Script(GoogleIma), "google-ima.js", "google-ima3", "google-ima3.js");
        Add(Script(GoogleTag), "googletagservices_gpt.js", "googletagservices.com/gpt.js", "googletagservices-gpt");
        Add(Script(TagManager), "googletagmanager_gtm.js", "googletagmanager.com/gtm.js", "google-analytics_gtm.js");
        Add(Script(AdsByGoogle), "googlesyndication_adsbygoogle.js", "googlesyndication.com/adsbygoogle.js", "googlesyndication-adsbygoogle");
        Add(Script(Analytics), "google-analytics_analytics.js", "google-analytics.com/analytics.js", "googletagmanager_gtag.js");
        Add(Script("window.canRunAds = true; window.isAdBlockActive = false;\n"), "prebid-ads.js");
        Add(Script(AmazonApstag), "amazon_apstag.js", "amazon-adsystem.com/aax2/amzn_ads.js");
        Add(Script(Fingerprint2), "fingerprint2.js");
        Add(Script(AdBlockCheckers), "fuckadblock.js-3.2.0", "fuckadblock.js", "nobab2.js", "blockadblock.js");
        Add(Script(ScorecardBeacon), "scorecardresearch_beacon.js", "scorecardresearch.com/beacon.js");
    }

    /// Whether a $redirect rule may name it.
    public static bool IsKnown(string name) => Makers.ContainsKey(Normalize(name));

    /// The stand-in a rule names, made the first time it's asked for; null if unknown.
    public static StandIn? For(string name)
    {
        name = Normalize(name);
        lock (Made)
        {
            if (Made.TryGetValue(name, out var made)) return made;
            if (!Makers.TryGetValue(name, out var make)) return null;
            return Made[name] = make();
        }
    }

    /// "noopjs:100" (uBlock's priority after the name) is "noopjs".
    public static string Normalize(string name)
    {
        name = name.Trim();
        int colon = name.LastIndexOf(':');
        if (colon > 0 && colon < name.Length - 1 && name.AsSpan(colon + 1).IndexOfAnyExceptInRange('0', '9') < 0)
            name = name[..colon];
        return name;
    }

    // ------------------------------------------------------------ the scripts

    /// Google's IMA SDK for video ads: everything a player calls is there, and
    /// asking for ads answers at once with an error (no ads), so the player goes
    /// on to the video.
    const string GoogleIma = """
        (function () {
          'use strict';
          if (window.google && window.google.ima && window.google.ima.__dungaw) return;
          const noop = function () {};
          const later = fn => setTimeout(fn, 0);
          class Listeners {
            constructor() { this.listeners = new Map(); }
            addEventListener(types, fn) {
              for (const type of [].concat(types)) {
                if (!this.listeners.has(type)) this.listeners.set(type, new Set());
                this.listeners.get(type).add(fn);
              }
            }
            removeEventListener(types, fn) { for (const type of [].concat(types)) this.listeners.get(type)?.delete(fn); }
            emit(type, event) { for (const fn of this.listeners.get(type) || []) { try { fn(event); } catch (e) { } } }
          }
          const ErrorCode = { VAST_EMPTY_RESPONSE: 1009, FAILED_TO_REQUEST_ADS: 1005, UNKNOWN_ERROR: 900 };
          const ErrorType = { AD_LOAD: 'adLoadError', AD_PLAY: 'adPlayError' };
          class AdError {
            constructor() { this.errorCode = ErrorCode.VAST_EMPTY_RESPONSE; this.type = ErrorType.AD_LOAD; this.message = 'No ads'; }
            getErrorCode() { return this.errorCode; } getMessage() { return this.message; } getType() { return this.type; }
            getInnerError() { return null; } getVastErrorCode() { return this.errorCode; } toString() { return 'AdError ' + this.errorCode + ': ' + this.message; }
          }
          AdError.ErrorCode = ErrorCode; AdError.Type = ErrorType;
          class AdErrorEvent {
            constructor(error, context) { this.error = error; this.context = context; }
            getError() { return this.error; } getUserRequestContext() { return this.context || {}; }
          }
          AdErrorEvent.Type = { AD_ERROR: 'adError' };
          const eventTypes = ['AD_BREAK_READY', 'AD_BUFFERING', 'AD_METADATA', 'AD_PROGRESS', 'ALL_ADS_COMPLETED', 'CLICK',
            'COMPLETE', 'CONTENT_PAUSE_REQUESTED', 'CONTENT_RESUME_REQUESTED', 'DURATION_CHANGE', 'FIRST_QUARTILE', 'IMPRESSION',
            'INTERACTION', 'LINEAR_CHANGED', 'LOADED', 'LOG', 'MIDPOINT', 'PAUSED', 'RESUMED', 'SKIPPABLE_STATE_CHANGED',
            'SKIPPED', 'STARTED', 'THIRD_QUARTILE', 'USER_CLOSE', 'VIDEO_CLICKED', 'VIDEO_ICON_CLICKED', 'VOLUME_CHANGED',
            'VOLUME_MUTED', 'AD_CAN_PLAY', 'AD_BREAK_FETCH_ERROR'];
          const AdEvent = function (type) { this.type = type; };
          AdEvent.prototype.getAd = () => null; AdEvent.prototype.getAdData = () => ({});
          AdEvent.Type = {};
          for (const t of eventTypes) AdEvent.Type[t] = t.toLowerCase().replace(/_([a-z])/g, (_, c) => c.toUpperCase());
          class AdsManager extends Listeners {
            init() {} start() { later(() => { this.emit(AdEvent.Type.CONTENT_RESUME_REQUESTED, new AdEvent(AdEvent.Type.CONTENT_RESUME_REQUESTED)); this.emit(AdEvent.Type.ALL_ADS_COMPLETED, new AdEvent(AdEvent.Type.ALL_ADS_COMPLETED)); }); }
            destroy() {} pause() {} resume() {} resize() {} skip() {} stop() {} collapse() {} expand() {} focus() {} clicked() {} discardAdBreak() {} updateAdsRenderingSettings() {} configureAdsManager() {}
            getAdSkippableState() { return false; } getCuePoints() { return []; } getCurrentAd() { return null; }
            getRemainingTime() { return 0; } getVolume() { return 1; } setVolume() {} isCustomClickTrackingUsed() { return false; }
            isCustomPlaybackUsed() { return false; } setAdWillAutoPlay() {} setAdWillPlayMuted() {}
          }
          class AdsManagerLoadedEvent {
            constructor(context) { this.context = context; }
            getAdsManager() { return new AdsManager(); } getUserRequestContext() { return this.context || {}; }
          }
          AdsManagerLoadedEvent.Type = { ADS_MANAGER_LOADED: 'adsManagerLoaded' };
          class ImaSdkSettings {
            constructor() { this.values = {}; }
            getCompanionBackfill() { return 'always'; } getDisableCustomPlaybackForIOS10Plus() { return false; }
            getFeatureFlags() { return {}; } getLocale() { return 'en'; } getNumRedirects() { return 4; }
            getPlayerType() { return ''; } getPlayerVersion() { return ''; } getPpid() { return ''; }
            isCookiesEnabled() { return true; } isVpaidAdapter() { return false; }
          }
          for (const name of ['setAutoPlayAdBreaks', 'setCompanionBackfill', 'setCookiesEnabled', 'setDisableCustomPlaybackForIOS10Plus',
            'setFeatureFlags', 'setLocale', 'setNumRedirects', 'setPlayerType', 'setPlayerVersion', 'setPpid', 'setVpaidAllowed',
            'setVpaidMode', 'setSessionId', 'setSkippablesExplicitlySupported'])
            ImaSdkSettings.prototype[name] = noop;
          ImaSdkSettings.CompanionBackfillMode = { ALWAYS: 'always', ON_MASTER_AD: 'on_master_ad' };
          ImaSdkSettings.VpaidMode = { DISABLED: 0, ENABLED: 1, INSECURE: 2 };
          const settings = new ImaSdkSettings();
          class AdsLoader extends Listeners {
            constructor() { super(); this.settings = new ImaSdkSettings(); }
            getSettings() { return this.settings; } contentComplete() {} destroy() {} getVersion() { return '3'; }
            requestAds(request, context) {
              later(() => this.emit(AdErrorEvent.Type.AD_ERROR, new AdErrorEvent(new AdError(), context)));
            }
          }
          class AdDisplayContainer { constructor() {} initialize() {} destroy() {} }
          class AdsRequest { constructor() { this.adTagUrl = ''; } setAdWillAutoPlay() {} setAdWillPlayMuted() {} setContinuousPlayback() {} }
          class AdsRenderingSettings { constructor() { this.restoreCustomPlaybackStateOnAdBreakComplete = false; } }
          const ima = {
            __dungaw: true, VERSION: '3.0.0', settings,
            AdDisplayContainer, AdError, AdErrorEvent, AdEvent, AdsLoader, AdsManager, AdsManagerLoadedEvent,
            AdsRenderingSettings, AdsRequest, ImaSdkSettings,
            CompanionAdSelectionSettings: function () {},
            UiElements: { AD_ATTRIBUTION: 'adAttribution', COUNTDOWN: 'countdown' },
            ViewMode: { FULLSCREEN: 'fullscreen', NORMAL: 'normal' },
            OmidAccessMode: { DOMAIN: 'domain', FULL: 'full', LIMITED: 'limited' },
            OmidVerificationVendor: {}, ImaSdkSettings_: ImaSdkSettings,
            dai: undefined,
          };
          ima.CompanionAdSelectionSettings.CreativeType = { ALL: 'All', FLASH: 'Flash', IMAGE: 'Image' };
          ima.CompanionAdSelectionSettings.ResourceType = { ALL: 'All', HTML: 'Html', IFRAME: 'IFrame', STATIC: 'Static' };
          ima.CompanionAdSelectionSettings.SizeCriteria = { IGNORE: 'IgnoreSize', SELECT_EXACT_MATCH: 'SelectExactMatch', SELECT_NEAR_MATCH: 'SelectNearMatch' };
          window.google = window.google || {};
          window.google.ima = ima;
        })();
        """;

    /// Google Publisher Tags: commands run at once, every slot and service a
    /// no-op that returns itself, so chained calls go on.
    const string GoogleTag = """
        (function () {
          'use strict';
          const chain = () => {
            const target = function () {};
            const proxy = new Proxy(target, {
              get: (t, name) => name === 'then' ? undefined : name === Symbol.toPrimitive ? () => '' :
                name === 'getSlots' || name === 'getTargeting' || name === 'getTargetingKeys' || name === 'getAttributeKeys' ? () => [] :
                name === 'getSlotElementId' || name === 'getAdUnitPath' ? () => '' :
                name === 'isInitialLoadDisabled' ? () => false : (() => proxy),
              apply: () => proxy,
            });
            return proxy;
          };
          const pubads = chain(), slot = chain(), companion = chain(), content = chain();
          const tag = window.googletag || {};
          const queue = Array.isArray(tag.cmd) ? tag.cmd : [];
          Object.assign(tag, {
            apiReady: true, pubadsReady: true,
            pubads: () => pubads, companionAds: () => companion, content: () => content,
            defineSlot: () => slot, defineOutOfPageSlot: () => slot, defineUnit: () => slot,
            destroySlots: () => true, disablePublisherConsole: () => {}, display: () => {}, enableServices: () => {},
            getVersion: () => '', openConsole: () => {}, setAdIframeTitle: () => {}, sizeMapping: () => chain(),
            setConfig: () => {}, getConfig: () => ({}),
            enums: { OutOfPageFormat: { BOTTOM_ANCHOR: 3, INTERSTITIAL: 5, REWARDED: 4, TOP_ANCHOR: 2 }, TrafficSource: {} },
            cmd: { push: fn => { try { fn(); } catch (e) { } return 1; } },
          });
          window.googletag = tag;
          for (const fn of queue) try { fn(); } catch (e) { }
        })();
        """;

    /// Google Tag Manager: the data layer as an array whose pushes call back
    /// (eventCallback) at once, as when the tags have fired.
    const string TagManager = """
        (function () {
          'use strict';
          const run = item => {
            if (item && typeof item === 'object' && typeof item.eventCallback === 'function') setTimeout(() => { try { item.eventCallback(); } catch (e) { } }, 1);
          };
          const layer = window.dataLayer = window.dataLayer || [];
          for (const item of layer) run(item);
          const push = Array.prototype.push;
          layer.push = function (...items) { for (const item of items) run(item); return push.apply(this, items); };
          window.google_tag_manager = window.google_tag_manager || { dataLayer: { get: () => undefined, gtmDom: true, gtmLoad: true, subscribers: 1 } };
        })();
        """;

    /// AdSense: loaded, and every push is taken without filling anything.
    const string AdsByGoogle = """
        (function () {
          'use strict';
          const queue = window.adsbygoogle;
          window.adsbygoogle = { loaded: true, push() {} };
          if (Array.isArray(queue)) queue.length = 0;
          for (const ins of document.querySelectorAll('ins.adsbygoogle')) ins.setAttribute('data-adsbygoogle-status', 'done');
        })();
        """;

    /// Google Analytics (analytics.js and gtag): every call taken, and any
    /// hitCallback or event_callback called, as when the hit has been sent.
    const string Analytics = """
        (function () {
          'use strict';
          const call = args => {
            for (const a of args) {
              if (!a || typeof a !== 'object') continue;
              for (const k of ['hitCallback', 'event_callback']) if (typeof a[k] === 'function') setTimeout(() => { try { a[k](); } catch (e) { } }, 1);
            }
          };
          const tracker = { get: () => undefined, set: () => {}, send: (...args) => call(args) };
          const ga = function (...args) { call(args); };
          ga.create = () => tracker; ga.getByName = () => tracker; ga.getAll = () => [tracker]; ga.remove = () => {}; ga.loaded = true;
          const name = window.GoogleAnalyticsObject || 'ga';
          const queue = window[name] && window[name].q;
          window[name] = ga;
          if (Array.isArray(queue)) for (const args of queue) call(Array.from(args));
          const gtag = function (...args) { call(args); };
          if (typeof window.gtag !== 'function') window.gtag = gtag;
          window.dataLayer = window.dataLayer || [];
        })();
        """;

    /// Amazon's publisher tags: bids asked for come back at once, empty.
    const string AmazonApstag = """
        (function () {
          'use strict';
          const queue = window.apstag && window.apstag._Q;
          window.apstag = {
            _Q: [], init() {}, setDisplayBids() {}, targetingKeys: () => [], debug() {}, deleteId() {}, renderImp() {}, rpa() {}, upa() {}, thirdPartyData: {},
            fetchBids(config, callback) { if (typeof callback === 'function') setTimeout(() => { try { callback([]); } catch (e) { } }, 1); },
          };
          if (Array.isArray(queue)) for (const [name, args] of queue) if (name === 'f') window.apstag.fetchBids(...(args || []));
        })();
        """;

    /// Fingerprint2: asked for a fingerprint, it answers at once with nothing in it.
    const string Fingerprint2 = """
        (function () {
          'use strict';
          const hash = '0000000000000000000000000000000' + '0';
          const Fingerprint2 = function () {};
          Fingerprint2.prototype.get = function (done) { setTimeout(() => { try { done(hash, []); } catch (e) { } }, 1); };
          Fingerprint2.get = (options, done) => { if (typeof options === 'function') done = options; setTimeout(() => { try { done([]); } catch (e) { } }, 1); };
          Fingerprint2.getPromise = () => Promise.resolve([]);
          Fingerprint2.getV18 = (options, done) => { if (typeof options === 'function') done = options; setTimeout(() => { try { done(hash, []); } catch (e) { } }, 1); };
          Fingerprint2.x64hash128 = () => hash;
          Fingerprint2.VERSION = '2.1.0';
          window.Fingerprint2 = Fingerprint2;
        })();
        """;

    /// FuckAdBlock, BlockAdBlock and their kind: asked, they always say no ad blocker.
    const string AdBlockCheckers = """
        (function () {
          'use strict';
          const Checker = function () {};
          Checker.prototype = {
            check() { return false; }, clearEvent() {}, emitEvent() { return this; }, setOption() { return this; },
            on(detected, fn) { if (!detected && typeof fn === 'function') setTimeout(fn, 1); return this; },
            onDetected() { return this; },
            onNotDetected(fn) { if (typeof fn === 'function') setTimeout(fn, 1); return this; },
          };
          const instance = new Checker();
          for (const [name, value] of [['FuckAdBlock', Checker], ['BlockAdBlock', Checker], ['SniffAdBlock', Checker],
                                       ['fuckAdBlock', instance], ['blockAdBlock', instance], ['sniffAdBlock', instance]])
            try { Object.defineProperty(window, name, { configurable: true, get: () => value, set: () => {} }); } catch (e) { }
        })();
        """;

    /// ComScore's beacon: every call taken, nothing sent.
    const string ScorecardBeacon = """
        (function () {
          'use strict';
          window.COMSCORE = { beacon() {}, purge() { window._comscore = []; } };
          window._comscore = [];
        })();
        """;
}
