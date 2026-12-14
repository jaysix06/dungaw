package app.dungaw.browser

import android.content.Context
import android.net.Uri
import android.webkit.CookieManager
import android.webkit.WebStorage
import android.webkit.WebView
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import java.net.URLEncoder
import org.json.JSONArray
import org.json.JSONObject

enum class Engine(val label: String, val query: String) {
    DuckDuckGo("DuckDuckGo", "https://duckduckgo.com/?q="),
    Google("Google", "https://www.google.com/search?q="),
    Bing("Bing", "https://www.bing.com/search?q="),
    Startpage("Startpage", "https://www.startpage.com/do/search?query="),
    Brave("Brave Search", "https://search.brave.com/search?q="),
    Ecosia("Ecosia", "https://www.ecosia.org/search?q="),
}

enum class ThemeChoice(val label: String) { System("Same as phone"), Light("Light"), Dark("Dark") }

enum class Permission(val label: String) { Ask("Ask"), Allow("Allow"), Block("Block") }

data class Visit(val url: String, val title: String, val time: Long)
data class Bookmark(val url: String, val title: String)

/** One tab. Everything the interface reads is state, so the bar and the tabs follow it. */
class Tab(val id: Long, val private: Boolean, initialUrl: String = "") {
    var url by mutableStateOf(initialUrl)
    var title by mutableStateOf("")
    var progress by mutableFloatStateOf(1f)
    var loading by mutableStateOf(false)
    var canGoBack by mutableStateOf(false)
    var canGoForward by mutableStateOf(false)
    var blocked by mutableIntStateOf(0)
    /** The page's own colour (its theme-color, else its background), once read. */
    var pageColor by mutableStateOf<Color?>(null)
    var favicon by mutableStateOf<ImageBitmap?>(null)
    var thumbnail by mutableStateOf<ImageBitmap?>(null)
    var desktop by mutableStateOf(false)

    /** The site whose page this is, read from the network thread by the blocker. */
    @Volatile var pageHost: String = hostOf(initialUrl)
    var web: WebView? = null
    /** Switches the page between the phone and desktop versions of a site. */
    var desktopAgent: (Boolean) -> Unit = {}

    val host: String get() = hostOf(url)
    val blank: Boolean get() = url.isEmpty()
    val secure: Boolean get() = url.startsWith("https://")
    val label: String get() = title.ifBlank { host.ifBlank { "New tab" } }
}

fun hostOf(url: String): String =
    if (url.isEmpty()) "" else (runCatching { Uri.parse(url).host }.getOrNull() ?: url).removePrefix("www.")

/** The browser's state: tabs, history, bookmarks and settings, kept above every screen. */
class BrowserModel(context: Context) {
    private val prefs = context.getSharedPreferences("dungaw", Context.MODE_PRIVATE)

    val tabs = mutableStateListOf<Tab>()
    var currentId by mutableLongStateOf(0L)
    val current: Tab get() = tabs.firstOrNull { it.id == currentId } ?: tabs.first()
    private var nextId = 1L

    val history = mutableStateListOf<Visit>()
    val bookmarks = mutableStateListOf<Bookmark>()

    var engine by mutableStateOf(Engine.entries.firstOrNull { it.name == prefs.getString("engine", null) } ?: Engine.DuckDuckGo)
        private set
    var theme by mutableStateOf(ThemeChoice.entries.firstOrNull { it.name == prefs.getString("theme", null) } ?: ThemeChoice.System)
        private set
    var level by mutableStateOf(Blocker.Level.entries.firstOrNull { it.name == prefs.getString("blocker", null) } ?: Blocker.Level.Standard)
        private set
    var siteColours by mutableStateOf(prefs.getBoolean("siteColours", true))
        private set
    var foldBar by mutableStateOf(prefs.getBoolean("foldBar", true))
        private set

    /** Sites the shield was turned off for, and a copy the network thread can read. */
    val allowedSites = mutableStateListOf<String>().apply { addAll(prefs.getStringSet("allowed", emptySet()).orEmpty()) }
    @Volatile var allowedSnapshot: Set<String> = allowedSites.toSet()
        private set
    @Volatile var levelSnapshot: Blocker.Level = level
        private set

    val awakeSites = mutableStateListOf<String>()
    val permissions = mutableStateListOf<Pair<String, Permission>>()

    /** The bar folds to the site's name while reading down a page. */
    var barFolded by mutableStateOf(false)

    init {
        load()
        newTab(private = false)
    }

    // Tabs

    fun newTab(private: Boolean, url: String = ""): Tab {
        val tab = Tab(nextId++, private, url)
        val i = tabs.indexOfFirst { it.id == currentId }
        if (i >= 0 && tabs[i].private == private) tabs.add(i + 1, tab) else tabs.add(tab)
        currentId = tab.id
        barFolded = false
        return tab
    }

    fun select(tab: Tab) {
        currentId = tab.id
        barFolded = false
    }

    private var closed: Pair<Int, Tab>? = null

    /** Closes [tab]; it stays alive until the next close so Undo can bring it back. */
    fun close(tab: Tab) {
        closed?.second?.let { destroy(it) }
        val i = tabs.indexOf(tab)
        if (i < 0) return
        tabs.removeAt(i)
        closed = i to tab
        if (tabs.none { it.private == tab.private } && !tab.private) {
            newTab(private = false)
        } else if (currentId == tab.id) {
            val same = tabs.filter { it.private == tab.private }
            currentId = (same.getOrNull((i - 1).coerceAtLeast(0)) ?: same.firstOrNull() ?: tabs.first()).id
        }
    }

    fun undoClose() {
        val (i, tab) = closed ?: return
        closed = null
        tabs.add(i.coerceAtMost(tabs.size), tab)
        currentId = tab.id
    }

    private fun destroy(tab: Tab) {
        tab.web?.let {
            (it.parent as? android.view.ViewGroup)?.removeView(it)
            it.destroy()
        }
        tab.web = null
        if (tab.private && tabs.none { it.private }) Web.forgetPrivate()
    }

    fun closeAllPrivate() {
        tabs.filter { it.private }.forEach { tabs.remove(it); destroy(it) }
        if (tabs.isEmpty()) newTab(false)
        if (tabs.none { it.id == currentId }) currentId = tabs.last().id
    }

    // Loading

    /** An address goes there; words are searched for. Nothing is sent until this is called. */
    fun resolve(input: String): String {
        val t = input.trim()
        if (t.isEmpty()) return ""
        if (Regex("^[a-zA-Z][a-zA-Z0-9+.-]*:").containsMatchIn(t) && (t.contains("://") || t.startsWith("about:"))) return t
        val looksLikeHost = !t.contains(' ') && !t.endsWith('.') &&
            (Regex("^[^/]+\\.[a-zA-Z]{2,}(:\\d+)?(/.*)?$").matches(t) || t.startsWith("localhost"))
        return if (looksLikeHost) "https://$t" else engine.query + URLEncoder.encode(t, "UTF-8")
    }

    fun go(input: String, tab: Tab = current) {
        val url = resolve(input)
        if (url.isEmpty()) return
        tab.url = url
        tab.pageHost = hostOf(url)
        tab.loading = true
        tab.progress = 0.08f
        barFolded = false
        tab.web?.loadUrl(url)
    }

    // History and bookmarks

    fun recordVisit(url: String, title: String) {
        if (url.isEmpty() || url.startsWith("about:")) return
        history.removeAll { it.url == url }
        history.add(0, Visit(url, title, System.currentTimeMillis()))
        while (history.size > 500) history.removeAt(history.lastIndex)
        saveHistory()
    }

    fun retitle(url: String, title: String) {
        val i = history.indexOfFirst { it.url == url }
        if (i >= 0 && history[i].title != title) {
            history[i] = history[i].copy(title = title)
            saveHistory()
        }
    }

    fun clearHistory() {
        history.clear()
        saveHistory()
    }

    fun removeVisit(v: Visit) {
        history.remove(v)
        saveHistory()
    }

    fun isBookmarked(url: String) = bookmarks.any { it.url == url }

    /** Returns whether the page is bookmarked now. */
    fun toggleBookmark(tab: Tab): Boolean {
        if (tab.blank) return false
        val had = bookmarks.removeAll { it.url == tab.url }
        if (!had) bookmarks.add(0, Bookmark(tab.url, tab.label))
        saveBookmarks()
        return !had
    }

    fun removeBookmark(b: Bookmark) {
        bookmarks.remove(b)
        saveBookmarks()
    }

    /** History and bookmarks that match what's typed, bookmarks first. Nothing leaves the phone. */
    fun suggest(query: String): List<Pair<String, String>> {
        val q = query.trim().lowercase()
        val fromBookmarks = bookmarks.map { it.url to it.title }
        val fromHistory = history.map { it.url to it.title }
        val all = (fromBookmarks + fromHistory).distinctBy { it.first }
        if (q.isEmpty()) return fromHistory.take(5)
        return all.filter { (url, title) ->
            hostOf(url).lowercase().startsWith(q) || title.lowercase().contains(q) || url.lowercase().contains(q)
        }.take(5)
    }

    // Site settings

    fun blockerOn(host: String) = level != Blocker.Level.Off && host !in allowedSites

    fun setSiteBlocker(host: String, on: Boolean) {
        if (on) allowedSites.remove(host) else if (host !in allowedSites) allowedSites.add(host)
        allowedSnapshot = allowedSites.toSet()
        prefs.edit().putStringSet("allowed", allowedSnapshot).apply()
        current.web?.reload()
    }

    fun setAwake(host: String, on: Boolean) {
        if (on) awakeSites.add(host) else awakeSites.remove(host)
    }

    fun permission(host: String, kind: String): Permission =
        permissions.firstOrNull { it.first == "$host|$kind" }?.second ?: Permission.Ask

    fun setPermission(host: String, kind: String, p: Permission) {
        permissions.removeAll { it.first == "$host|$kind" }
        permissions.add("$host|$kind" to p)
    }

    /** Removes the site's cookies and stored data. */
    fun clearSiteData(tab: Tab) {
        val url = tab.url
        val origin = Uri.parse(url).let { "${it.scheme}://${it.authority}" }
        WebStorage.getInstance().deleteOrigin(origin)
        val cookies = CookieManager.getInstance()
        cookies.getCookie(url)?.split(';')?.forEach { pair ->
            val name = pair.substringBefore('=').trim()
            if (name.isNotEmpty()) {
                cookies.setCookie(url, "$name=; Max-Age=0; Path=/")
                cookies.setCookie(url, "$name=; Max-Age=0; Path=/; Domain=.${tab.host}")
            }
        }
        cookies.flush()
        tab.web?.reload()
    }

    // Settings

    fun chooseEngine(e: Engine) { engine = e; prefs.edit().putString("engine", e.name).apply() }
    fun chooseTheme(t: ThemeChoice) { theme = t; prefs.edit().putString("theme", t.name).apply() }
    fun chooseLevel(l: Blocker.Level) {
        level = l
        levelSnapshot = l
        prefs.edit().putString("blocker", l.name).apply()
    }
    fun chooseSiteColours(on: Boolean) { siteColours = on; prefs.edit().putBoolean("siteColours", on).apply() }
    fun chooseFoldBar(on: Boolean) { foldBar = on; barFolded = false; prefs.edit().putBoolean("foldBar", on).apply() }

    // Storage

    private fun load() {
        runCatching {
            val h = JSONArray(prefs.getString("history", "[]"))
            for (i in 0 until h.length()) h.getJSONObject(i).let { history.add(Visit(it.getString("u"), it.optString("t"), it.getLong("w"))) }
            val b = JSONArray(prefs.getString("bookmarks", "[]"))
            for (i in 0 until b.length()) b.getJSONObject(i).let { bookmarks.add(Bookmark(it.getString("u"), it.optString("t"))) }
        }
    }

    private fun saveHistory() {
        val a = JSONArray()
        history.forEach { a.put(JSONObject().put("u", it.url).put("t", it.title).put("w", it.time)) }
        prefs.edit().putString("history", a.toString()).apply()
    }

    private fun saveBookmarks() {
        val a = JSONArray()
        bookmarks.forEach { a.put(JSONObject().put("u", it.url).put("t", it.title)) }
        prefs.edit().putString("bookmarks", a.toString()).apply()
    }
}
