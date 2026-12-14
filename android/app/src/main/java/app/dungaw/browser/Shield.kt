package app.dungaw.browser

import android.content.Context
import android.os.Handler
import android.os.Looper
import android.webkit.WebResourceRequest
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import app.dungaw.browser.shield.BlockerLevels
import app.dungaw.browser.shield.CosmeticFilters
import app.dungaw.browser.shield.FilterListInfo
import app.dungaw.browser.shield.FilterLists
import app.dungaw.browser.shield.FilterSet
import app.dungaw.browser.shield.PageExemption
import app.dungaw.browser.shield.Request
import app.dungaw.browser.shield.ResourceType
import app.dungaw.browser.shield.ScriptletFilters
import java.io.File
import java.util.concurrent.Executors
import org.json.JSONArray
import org.json.JSONObject

/**
 * The blocker as pages see it, as on the desktop: the same lists (EasyList, EasyPrivacy,
 * uBlock's), downloaded and refreshed daily, never bundled. Requests are stopped inside the
 * WebView's networking before they're sent; generic hiding is in every page before it draws;
 * each page also gets its own site's hiding and scriptlets as it starts.
 */
object Shield {
    @Volatile var rules: FilterSet = FilterSet.Empty
        private set
    @Volatile private var level: Blocker.Level = Blocker.Level.Standard

    /** Goes up each time new rules are in use, so pages can take the new shared script. */
    var version by mutableIntStateOf(0)
        private set
    var building by mutableStateOf(false)
        private set
    var lastUpdated by mutableStateOf<Long?>(null)
        private set
    /** The first rules are in (or it took too long to wait for them): pages can be made. */
    var ready by mutableStateOf(false)
        private set

    private lateinit var lists: FilterLists
    private lateinit var prefs: android.content.SharedPreferences
    private val main = Handler(Looper.getMainLooper())
    private val io = Executors.newSingleThreadExecutor { Thread(it, "dungaw-shield").apply { isDaemon = true; priority = Thread.MIN_PRIORITY } }
    private var youTube = ""

    fun init(context: Context, start: Blocker.Level) {
        if (::lists.isInitialized) return
        lists = FilterLists(File(context.filesDir, "lists"), "Dungaw-Android")
        prefs = context.getSharedPreferences("dungaw", Context.MODE_PRIVATE)
        level = start
        io.execute {
            ScriptletFilters.library = runCatching { context.assets.open(ScriptletFilters.LibraryAsset).bufferedReader().readText() }.getOrDefault("")
            youTube = runCatching { context.assets.open("youtube.js").bufferedReader().readText() }.getOrDefault("")
        }
        // Reading the lists takes about a second; the first page waits for it, but not long.
        main.postDelayed({ ready = true }, 2500)
        rebuild(refreshAfter = true)
    }

    /** Custom lists added by address in Settings. */
    val customUrls: List<String> get() = prefs.getStringSet("customLists", emptySet()).orEmpty().sorted()

    fun enabledLists(l: Blocker.Level = level): List<FilterListInfo> {
        if (l == Blocker.Level.Off) return emptyList()
        val ids = if (l == Blocker.Level.Strict) BlockerLevels.defaults() + BlockerLevels.StrictExtras else BlockerLevels.defaults()
        return FilterLists.Known.filter { it.id in ids } + customUrls.map(FilterLists::custom)
    }

    fun setLevel(l: Blocker.Level) {
        if (l == level) return
        level = l
        rebuild(refreshAfter = true)
    }

    fun addCustomList(url: String) {
        prefs.edit().putStringSet("customLists", customUrls.toSet() + url).apply()
        refresh(force = false)
    }

    fun removeCustomList(url: String) {
        prefs.edit().putStringSet("customLists", customUrls.toSet() - url).apply()
        rebuild(refreshAfter = false)
    }

    /** Downloads lists that are a day old (all of them, with [force]) and rebuilds if any changed. */
    fun refresh(force: Boolean) {
        io.execute {
            val changed = runCatching { lists.refresh(enabledLists(), force) }.getOrDefault(false)
            if (changed) build()
            else main.post { lastUpdated = newest() }
        }
    }

    private fun rebuild(refreshAfter: Boolean) {
        io.execute {
            build()
            if (refreshAfter && level != Blocker.Level.Off) {
                if (runCatching { lists.refresh(enabledLists(), false) }.getOrDefault(false)) build()
            }
        }
    }

    private fun build() {
        main.post { building = true }
        val started = System.nanoTime()
        val enabled = enabledLists()
        val set = if (enabled.isEmpty()) FilterSet.Empty else runCatching { lists.build(enabled) }.getOrDefault(FilterSet.Empty)
        rules = set
        android.util.Log.i("Dungaw", "Blocker rules read in " + (System.nanoTime() - started) / 1_000_000 + " ms: " + set.stats)
        main.post {
            building = false
            lastUpdated = newest()
            version++
            ready = true
        }
    }

    private fun newest(): Long? = enabledLists().mapNotNull { lists.lastUpdated(it) }.maxOrNull()

    val ruleCount: Int get() = version.let { rules.stats.networkRules } + rules.stats.cosmeticRules + rules.stats.scriptletRules
    val skipped: Int get() = version.let { rules.stats.unsupported }

    // Requests

    /** What kind of thing a request is, as well as Android lets on: by what it accepts, then by its name. */
    fun typeOf(request: WebResourceRequest): ResourceType {
        val accept = request.requestHeaders.entries.firstOrNull { it.key.equals("Accept", true) }?.value.orEmpty()
        when {
            accept.startsWith("text/html") || accept.contains("application/xhtml") -> return ResourceType.Subdocument
            accept.startsWith("text/css") -> return ResourceType.Stylesheet
            accept.startsWith("image/") -> return ResourceType.Image
            accept.startsWith("video/") || accept.startsWith("audio/") -> return ResourceType.Media
        }
        val path = request.url.path.orEmpty().lowercase()
        val ext = path.substringAfterLast('.', "").substringBefore(';')
        return when (ext) {
            "js", "mjs" -> ResourceType.Script
            "css" -> ResourceType.Stylesheet
            "png", "jpg", "jpeg", "gif", "webp", "avif", "svg", "ico", "bmp" -> ResourceType.Image
            "woff", "woff2", "ttf", "otf", "eot" -> ResourceType.Font
            "mp4", "webm", "m3u8", "mpd", "mp3", "m4a", "m4s", "ts", "aac", "ogg" -> ResourceType.Media
            "json" -> ResourceType.XmlHttpRequest
            else -> ResourceType.Other
        }
    }

    fun blocks(url: String, pageUrl: String, type: ResourceType): Boolean =
        runCatching { rules.network.match(Request.create(url, pageUrl, type)).blocked }.getOrDefault(false)

    fun exemptionsFor(pageUrl: String): PageExemption =
        runCatching { rules.network.exemptionsFor(pageUrl) }.getOrDefault(PageExemption.None)

    /** The page's address without the tracking parameters the lists take out; null when it has none. */
    fun clean(url: String): String? = runCatching { rules.query.clean(url) }.getOrNull()

    // Page scripts

    /**
     * In every page before it draws: the lists' generic hiding, as one constructed stylesheet
     * the page script can take rules back out of; and YouTube's ad handling, which stands aside
     * where the blocker is off.
     */
    fun sharedScript(): String {
        val css = Scripts.string(rules.cosmetic.sharedCss)
        return """(() => {
  if (document.__dungawShared) return;
  const s = new CSSStyleSheet();
  s.replaceSync($css);
  Object.defineProperty(document, '__dungawShared', { value: s, configurable: true });
  const p = document.__dungawPlan;
  if (p) { if (p.noShared) return; __dungawPrune(s, p.remove); }
  document.adoptedStyleSheets = [...document.adoptedStyleSheets, s];
})();
""" + youTube
    }

    /** As a page starts: what its site hides on top of the shared sheet, and its scriptlets. */
    fun pageScript(pageUrl: String, off: Boolean, exemption: PageExemption): String {
        val host = hostOfUrl(pageUrl)
        val plan = if (off) CosmeticFilters.PagePlan("", emptyList(), true) else rules.cosmetic.planFor(host, exemption)
        val json = JSONObject()
            .put("host", host)
            .put("css", plan.specificCss)
            .put("remove", JSONArray(plan.removeFromShared))
            .put("noShared", plan.noShared)
            .put("off", off)
            .toString()
        val hiding = """(() => {
  const p = $json;
  window.__dungawPrune = window.__dungawPrune || ((sheet, list) => {
    if (!list || !list.length) return;
    const drop = new Set(list);
    for (let i = sheet.cssRules.length - 1; i >= 0; i--)
      if (drop.has(sheet.cssRules[i].selectorText)) sheet.deleteRule(i);
  });
  document.__dungawPlan = p;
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
})();
"""
        if (off) return hiding
        val scriptlets = rules.scriptlets.scriptFor(host, exemption)
        if (scriptlets.isEmpty()) return hiding
        // Scriptlets run only in the page's own site, in any of its frames.
        return hiding + "if (location.hostname === ${Scripts.string(host)}) {\n" + scriptlets + "}\n"
    }

    private fun hostOfUrl(url: String): String = android.net.Uri.parse(url).host?.lowercase().orEmpty()
}

private object Scripts {
    fun string(text: String) = ScriptletFilters.jsString(text)
}
