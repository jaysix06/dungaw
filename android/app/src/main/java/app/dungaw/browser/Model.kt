package app.dungaw.browser

import android.content.Context
import android.net.Uri
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.Parcel
import android.view.View
import android.webkit.CookieManager
import android.webkit.WebStorage
import android.webkit.WebView
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.webkit.ScriptHandler
import app.dungaw.browser.shield.PageExemption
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

/** What a site can ask for. WebView has no web notifications, so they aren't offered. */
enum class SiteAccess(val key: String, val label: String, val noun: String) {
    Location("location", "Location", "your location"),
    Camera("camera", "Camera and microphone", "your camera and microphone"),
}

data class Visit(val url: String, val title: String, val time: Long)
data class Bookmark(val url: String, val title: String)

/** Why a page couldn't be shown. */
sealed interface PageError {
    val host: String
    data class Unreachable(override val host: String) : PageError
    data class Certificate(override val host: String) : PageError
}

/** A site asking for something, shown as a bar above the address bar until answered. */
data class SitePrompt(val tabId: Long, val host: String, val access: SiteAccess, val answer: (Boolean) -> Unit)

/** A video (or anything) a page put in full screen, and how to bring it back. */
data class FullScreen(val view: View, val exit: () -> Unit)

/** What was long-pressed on a page: a link, an image, or an image that is a link. */
data class LinkTarget(val link: String?, val image: String?, val private: Boolean)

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
    /**
     * The page keeps something at the bottom of the screen (a tab bar, a cookie banner), so it
     * ends above the address bar instead of running under it, and the bar doesn't fold.
     */
    var pinnedBottom by mutableStateOf(false)
    var favicon by mutableStateOf<ImageBitmap?>(null)
    /** The site's own colour, for Dungaw to take on (see SiteColour); held while a new page loads. */
    var seed by mutableStateOf<Int?>(null)
    /** What the seed is read from: the page's theme-color and its icon's colour. */
    var themeColor: Int? = null
    var iconAccent: Int? = null
    var iconRead = false
    var thumbnail by mutableStateOf<ImageBitmap?>(null)
    var desktop by mutableStateOf(false)
    var error by mutableStateOf<PageError?>(null)
    /** Find on page: which match is lit (from 0) and how many there are. */
    var findIndex by mutableIntStateOf(0)
    var findCount by mutableIntStateOf(0)
    /** Opened by a page (a link to a new window) and waiting for its first address. */
    var pending by mutableStateOf(false)
    var openedByPage = false
    /** Opened for another app's link: Back at its first page closes it and goes back there. */
    var openedByApp = false

    /** The pages behind and ahead of this one, kept from the last time Dungaw ran. */
    var restore: Bundle? = null

    /** The site whose page this is, read from the network thread by the blocker. */
    @Volatile var pageHost: String = hostOf(initialUrl)
    @Volatile var pageUrl: String = initialUrl
    /** Page-wide exceptions the lists make for this page ($document, $generichide…). */
    @Volatile var exemption: PageExemption = PageExemption.None
    /** The blocker's scripts registered in this tab's view, and which rules the shared one has. */
    var sharedScript: ScriptHandler? = null
    var sharedVersion = -1
    var pageScript: ScriptHandler? = null
    var lateScript = ""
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
    private val appContext: Context = context.applicationContext
    val files = Files(context.filesDir)
    private val main = Handler(Looper.getMainLooper())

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
    var welcomed by mutableStateOf(prefs.getBoolean("welcomed", false))
        private set

    /** Sites the shield was turned off for, and a copy the network thread can read. */
    val allowedSites = mutableStateListOf<String>().apply { addAll(prefs.getStringSet("allowed", emptySet()).orEmpty()) }
    @Volatile var allowedSnapshot: Set<String> = allowedSites.toSet()
        private set
    @Volatile var levelSnapshot: Blocker.Level = level
        private set

    /** Sites that keep the screen on while they're open. */
    val screenOnSites = mutableStateListOf<String>().apply { addAll(prefs.getStringSet("screenOn", emptySet()).orEmpty()) }

    /** Answers sites were given, by "host|access". Private tabs' answers are kept apart, in memory. */
    private val permissions = mutableStateMapOf<String, Permission>()
    private val privatePermissions = mutableStateMapOf<String, Permission>()

    /** Each site's colour, so a site seen before is in its colour from the first frame. Never private tabs'. */
    private val siteColourCache = mutableMapOf<String, Int>()
    private var siteColoursChanged = false

    /** The colour Dungaw wears now: the current tab's site's, unless it's private, blank, an error, Site colours is off or the welcome is showing. */
    val themeSeed: Int?
        get() = current.takeIf { welcomed && siteColours && !it.private && !it.blank && it.error == null }?.seed

    /** The bar folds to the site's name while reading down a page. */
    var barFolded by mutableStateOf(false)
    /** The reader opened the bar themselves on this page, so it doesn't tuck itself away again. */
    var barHeld = false

    var prompt by mutableStateOf<SitePrompt?>(null)
    var fullscreen by mutableStateOf<FullScreen?>(null)
    var link by mutableStateOf<LinkTarget?>(null)
    var finding by mutableStateOf(false)
    /** Set when a notification asks for the Downloads list. */
    var showDownloads by mutableStateOf(false)
    /** Goes up when a link from another app arrives: the page it opens comes to the front. */
    var linkArrived by mutableIntStateOf(0)
    /** How far the page has been pulled down past its top, in pixels, to reload it. */
    var pull by mutableFloatStateOf(0f)

    init {
        load()
        restoreSession()
        if (tabs.isEmpty()) newTab(private = false)
    }

    // Tabs

    fun newTab(private: Boolean, url: String = "", select: Boolean = true): Tab {
        val tab = Tab(nextId++, private, url)
        val i = tabs.indexOfFirst { it.id == currentId }
        if (i >= 0 && tabs[i].private == private) tabs.add(i + 1, tab) else tabs.add(tab)
        if (select) {
            currentId = tab.id
            barFolded = false
            barHeld = false
            finding = false
        }
        sessionChanged()
        return tab
    }

    fun select(tab: Tab) {
        currentId = tab.id
        barFolded = false
        barHeld = false
        finding = false
        sessionChanged()
    }

    private var closed: Pair<Int, Tab>? = null

    /** Closes [tab]; it stays alive until the next close so Undo can bring it back. */
    fun close(tab: Tab) {
        closed?.second?.let { destroy(it) }
        val i = tabs.indexOf(tab)
        if (i < 0) return
        tabs.removeAt(i)
        closed = i to tab
        if (prompt?.tabId == tab.id) answerPrompt(false)
        if (tabs.none { it.private == tab.private } && !tab.private) {
            newTab(private = false)
        } else if (currentId == tab.id) {
            val same = tabs.filter { it.private == tab.private }
            currentId = (same.getOrNull((i - 1).coerceAtLeast(0)) ?: same.firstOrNull() ?: tabs.first()).id
        }
        if (tabs.isEmpty()) newTab(private = false)
        sessionChanged()
    }

    fun undoClose() {
        val (i, tab) = closed ?: return
        closed = null
        tabs.add(i.coerceAtMost(tabs.size), tab)
        currentId = tab.id
        sessionChanged()
    }

    private fun destroy(tab: Tab) {
        tab.web?.let {
            (it.parent as? android.view.ViewGroup)?.removeView(it)
            it.destroy()
        }
        tab.web = null
        if (tab.private && tabs.none { it.private }) forgetPrivate()
    }

    fun closeAllPrivate() {
        tabs.filter { it.private }.forEach { tabs.remove(it); destroy(it) }
        if (tabs.isEmpty()) newTab(false)
        if (tabs.none { it.id == currentId }) currentId = tabs.last().id
        sessionChanged()
    }

    private fun forgetPrivate() {
        privatePermissions.clear()
        Web.forgetPrivate()
    }

    // Loading

    /** What was typed, as an address (the desktop's rules: Omnibox), or a search with the chosen engine. */
    fun resolve(input: String): String =
        Omnibox.resolve(input, SearchEngine(engine.name, engine.label, engine.query + "%s")).orEmpty()

    fun go(input: String, tab: Tab = current) {
        val typed = resolve(input)
        if (typed.isEmpty()) return
        // Tracking parameters come off an address before it's sent, unless the blocker is off for it.
        val url = if (level != Blocker.Level.Off && hostOf(typed) !in allowedSites) Shield.clean(typed) ?: typed else typed
        tab.url = url
        tab.pageHost = hostOf(url)
        tab.loading = true
        tab.progress = 0.08f
        tab.error = null
        barFolded = false
        barHeld = false
        tab.web?.loadUrl(url)
    }

    fun reload(tab: Tab = current) {
        tab.error = null
        tab.web?.reload()
    }

    // History and bookmarks

    fun recordVisit(url: String, title: String) {
        if (url.isEmpty() || url.startsWith("about:") || url.startsWith("data:")) return
        history.removeAll { it.url == url }
        history.add(0, Visit(url, title, System.currentTimeMillis()))
        while (history.size > 2000) history.removeAt(history.lastIndex)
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
        siteColourCache.clear()
        files.write("site-colours.json", "{}")
        siteColoursChanged = false
    }

    /** [tab] went to another site: its colour from before if it has one; otherwise the last colour holds until the new one is read. */
    fun siteChanged(tab: Tab) {
        tab.themeColor = null
        tab.iconAccent = null
        tab.iconRead = false
        if (!tab.private) siteColourCache[tab.host]?.let { tab.seed = it }
    }

    /**
     * Reads [tab]'s colour again from its theme-color and icon. Once the page is in ([final]) and
     * its icon has been read, finding no colour means the site is grey.
     */
    fun recolour(tab: Tab, final: Boolean = false) {
        if (tab.private) return
        val host = tab.host
        val seed = SiteColour.seed(tab.themeColor, tab.iconAccent)
        if (seed != null) {
            tab.seed = seed
            if (siteColourCache[host] != seed) {
                siteColourCache[host] = seed
                siteColoursChanged = true
            }
        } else if (final) {
            if (tab.iconRead) {
                tab.seed = null
                if (siteColourCache.remove(host) != null) siteColoursChanged = true
            } else {
                tab.seed = siteColourCache[host]
            }
        }
    }

    fun removeVisit(v: Visit) {
        history.remove(v)
        saveHistory()
    }

    fun restoreVisit(v: Visit) {
        history.add(0, v)
        history.sortByDescending { it.time }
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

    fun restoreBookmark(b: Bookmark, at: Int = 0) {
        bookmarks.add(at.coerceIn(0, bookmarks.size), b)
        saveBookmarks()
    }

    /** History and bookmarks that match what's typed, bookmarks first. Nothing leaves the phone. */
    fun suggest(query: String): List<Pair<String, String>> {
        val q = query.trim().lowercase()
        val fromBookmarks = bookmarks.map { it.url to it.title }
        val fromHistory = history.map { it.url to it.title }
        val all = (fromBookmarks + fromHistory).distinctBy { it.first }
        // With nothing typed, the latest places, each page once even if visited by several addresses.
        if (q.isEmpty()) return fromHistory.distinctBy { hostOf(it.first) + "|" + it.second }.take(5)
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

    fun setScreenOn(host: String, on: Boolean) {
        if (on) { if (host !in screenOnSites) screenOnSites.add(host) } else screenOnSites.remove(host)
        prefs.edit().putStringSet("screenOn", screenOnSites.toSet()).apply()
    }

    fun permission(host: String, access: SiteAccess, private: Boolean): Permission =
        (if (private) privatePermissions else permissions)["$host|${access.key}"] ?: Permission.Ask

    fun setPermission(host: String, access: SiteAccess, private: Boolean, p: Permission) {
        val map = if (private) privatePermissions else permissions
        if (p == Permission.Ask) map.remove("$host|${access.key}") else map["$host|${access.key}"] = p
        if (!private) savePermissions()
    }

    /** Answers the bar's question; the answer is kept for the site. */
    fun answerPrompt(allow: Boolean) {
        val p = prompt ?: return
        prompt = null
        val tab = tabs.firstOrNull { it.id == p.tabId }
        if (tab != null) setPermission(p.host, p.access, tab.private, if (allow) Permission.Allow else Permission.Block)
        p.answer(allow)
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
    fun chooseTheme(t: ThemeChoice) {
        theme = t
        prefs.edit().putString("theme", t.name).apply()
        nightMode(appContext, t)
    }
    fun chooseLevel(l: Blocker.Level) {
        level = l
        levelSnapshot = l
        Shield.setLevel(l)
        prefs.edit().putString("blocker", l.name).apply()
    }
    fun chooseSiteColours(on: Boolean) { siteColours = on; prefs.edit().putBoolean("siteColours", on).apply() }
    fun chooseFoldBar(on: Boolean) { foldBar = on; barFolded = false; prefs.edit().putBoolean("foldBar", on).apply() }
    fun chooseWelcomed(done: Boolean) { welcomed = done; prefs.edit().putBoolean("welcomed", done).apply() }

    // The session: tabs and their back and forward pages, kept for the next launch.

    private val saveSoon = Runnable { saveSession() }

    /** Saves the session a moment from now, once a burst of changes has settled. */
    fun sessionChanged() {
        main.removeCallbacks(saveSoon)
        main.postDelayed(saveSoon, 1500)
    }

    /** Writes the open tabs and each one's pages. Private tabs are never kept. */
    fun saveSession() {
        main.removeCallbacks(saveSoon)
        if (siteColoursChanged) {
            siteColoursChanged = false
            val o = JSONObject()
            siteColourCache.forEach { (host, c) -> o.put(host, c) }
            files.write("site-colours.json", o.toString())
        }
        val kept = tabs.filter { !it.private && !it.blank }
        val list = JSONArray()
        kept.forEach { t -> list.put(JSONObject().put("id", t.id).put("url", t.url).put("title", t.title)) }
        val current = current.takeIf { !it.private }?.id ?: kept.lastOrNull()?.id ?: 0L
        files.write("session.json", JSONObject().put("current", current).put("tabs", list).toString())
        kept.forEach { t ->
            val web = t.web
            val state = if (web != null) Bundle().also { runCatching { web.saveState(it) } } else t.restore
            if (state != null && !state.isEmpty) marshall(state)?.let { files.writeBytes("tabs/${t.id}.state", it) }
        }
        val keep = kept.map { "${it.id}.state" }.toSet()
        files.after { files.file("tabs").listFiles()?.filter { it.name !in keep }?.forEach { it.delete() } }
    }

    private fun restoreSession() {
        val json = files.read("session.json") ?: return
        runCatching {
            val o = JSONObject(json)
            val list = o.getJSONArray("tabs")
            for (i in 0 until list.length()) {
                val t = list.getJSONObject(i)
                val tab = Tab(t.getLong("id"), private = false, t.getString("url"))
                tab.title = t.optString("title")
                tab.loading = false
                tab.restore = files.readBytes("tabs/${tab.id}.state")?.let(::unmarshall)
                tabs.add(tab)
            }
            nextId = (tabs.maxOfOrNull { it.id } ?: 0L) + 1
            val current = o.optLong("current")
            currentId = tabs.firstOrNull { it.id == current }?.id ?: tabs.lastOrNull()?.id ?: 0L
        }
    }

    private fun marshall(b: Bundle): ByteArray? {
        val p = Parcel.obtain()
        return try {
            p.writeBundle(b)
            p.marshall()
        } catch (_: Throwable) {
            null
        } finally {
            p.recycle()
        }
    }

    private fun unmarshall(bytes: ByteArray): Bundle? {
        val p = Parcel.obtain()
        return try {
            p.unmarshall(bytes, 0, bytes.size)
            p.setDataPosition(0)
            p.readBundle(javaClass.classLoader)
        } catch (_: Throwable) {
            null
        } finally {
            p.recycle()
        }
    }

    // Storage

    private fun load() {
        // Earlier builds kept history and bookmarks in preferences; they move to files once.
        val history = files.read("history.json") ?: prefs.getString("history", null)
        val bookmarks = files.read("bookmarks.json") ?: prefs.getString("bookmarks", null)
        runCatching {
            val h = JSONArray(history ?: "[]")
            for (i in 0 until h.length()) h.getJSONObject(i).let { this.history.add(Visit(it.getString("u"), it.optString("t"), it.getLong("w"))) }
        }
        runCatching {
            val b = JSONArray(bookmarks ?: "[]")
            for (i in 0 until b.length()) b.getJSONObject(i).let { this.bookmarks.add(Bookmark(it.getString("u"), it.optString("t"))) }
        }
        runCatching {
            val p = JSONObject(files.read("permissions.json") ?: "{}")
            p.keys().forEach { k -> Permission.entries.firstOrNull { it.name == p.getString(k) }?.let { permissions[k] = it } }
        }
        runCatching {
            val o = JSONObject(files.read("site-colours.json") ?: "{}")
            o.keys().forEach { k -> siteColourCache[k] = o.getInt(k) }
        }
        if (prefs.contains("history") || prefs.contains("bookmarks")) {
            saveHistory()
            saveBookmarks()
            prefs.edit().remove("history").remove("bookmarks").apply()
        }
    }

    private fun saveHistory() {
        val a = JSONArray()
        history.forEach { a.put(JSONObject().put("u", it.url).put("t", it.title).put("w", it.time)) }
        files.write("history.json", a.toString())
    }

    private fun saveBookmarks() {
        val a = JSONArray()
        bookmarks.forEach { a.put(JSONObject().put("u", it.url).put("t", it.title)) }
        files.write("bookmarks.json", a.toString())
    }

    private fun savePermissions() {
        val o = JSONObject()
        permissions.forEach { (k, v) -> o.put(k, v.name) }
        files.write("permissions.json", o.toString())
    }
}

/**
 * Tells Android which theme Dungaw keeps, so pages follow it too: a page's own dark mode
 * (prefers-color-scheme) and WebView's darkening go by the app's light or dark, not the
 * phone's. Android 12 and later; before that, pages follow the phone.
 */
fun nightMode(context: Context, t: ThemeChoice) {
    if (android.os.Build.VERSION.SDK_INT < 31) return
    val ui = context.getSystemService(android.app.UiModeManager::class.java) ?: return
    ui.setApplicationNightMode(
        when (t) {
            ThemeChoice.System -> android.app.UiModeManager.MODE_NIGHT_AUTO
            ThemeChoice.Light -> android.app.UiModeManager.MODE_NIGHT_NO
            ThemeChoice.Dark -> android.app.UiModeManager.MODE_NIGHT_YES
        },
    )
}
