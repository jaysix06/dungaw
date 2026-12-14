package app.dungaw.browser

import android.annotation.SuppressLint
import android.app.Activity
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Handler
import android.os.Looper
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.toArgb
import androidx.webkit.ProfileStore
import androidx.webkit.WebSettingsCompat
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import java.io.ByteArrayInputStream

/**
 * Pages are drawn by Android System WebView, the engine already on the phone, so Dungaw
 * carries no browser engine of its own (as the desktop app leans on WebView2).
 */
object Web {
    private const val PRIVATE = "private"
    private val main = Handler(Looper.getMainLooper())

    /** Private tabs share one profile of their own: separate cookies and storage. */
    val privateProfiles: Boolean get() = WebViewFeature.isFeatureSupported(WebViewFeature.MULTI_PROFILE)

    /** Deletes the private profile once its last tab has gone, so it leaves nothing behind. */
    fun forgetPrivate() {
        if (!privateProfiles) return
        main.post { runCatching { ProfileStore.getInstance().deleteProfile(PRIVATE) } }
    }

    /** Reads the page's own colour: its theme-color for this light or dark, else its background. */
    private const val COLOUR_SCRIPT = """(function(){
var ms=document.querySelectorAll('meta[name="theme-color"]');
for(var i=0;i<ms.length;i++){var m=ms[i];if(!m.media||matchMedia(m.media).matches){if(m.content)return m.content;}}
var e=[document.body,document.documentElement];
for(var j=0;j<e.length;j++){if(!e[j])continue;var c=getComputedStyle(e[j]).backgroundColor;if(c&&c!=='transparent'&&c!=='rgba(0, 0, 0, 0)')return c;}
return '';})()"""

    private val desktopAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36"

    @SuppressLint("SetJavaScriptEnabled")
    fun create(activity: Activity, model: BrowserModel, tab: Tab, ground: Color): WebView {
        val web = WebView(activity)
        if (tab.private && privateProfiles) WebViewCompat.setProfile(web, PRIVATE)
        web.setBackgroundColor(ground.toArgb())
        web.settings.apply {
            javaScriptEnabled = true
            domStorageEnabled = true
            loadWithOverviewMode = true
            useWideViewPort = true
            builtInZoomControls = true
            displayZoomControls = false
            mediaPlaybackRequiresUserGesture = true
            setSupportMultipleWindows(false)
            if (tab.private) cacheMode = WebSettings.LOAD_NO_CACHE
        }
        if (WebViewFeature.isFeatureSupported(WebViewFeature.ALGORITHMIC_DARKENING)) {
            WebSettingsCompat.setAlgorithmicDarkeningAllowed(web.settings, true)
        }
        val mobileAgent = web.settings.userAgentString

        web.webViewClient = object : WebViewClient() {
            override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse? {
                val host = request.url.host ?: return null
                if (request.isForMainFrame) {
                    tab.pageHost = host.removePrefix("www.")
                    return null
                }
                val page = tab.pageHost
                if (page in model.allowedSnapshot) return null
                if (!Blocker.blocks(host, page, model.levelSnapshot)) return null
                main.post { tab.blocked++ }
                return WebResourceResponse("text/plain", "utf-8", 204, "Blocked", emptyMap(), ByteArrayInputStream(ByteArray(0)))
            }

            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                val scheme = request.url.scheme ?: return false
                if (scheme == "http" || scheme == "https" || scheme == "about" || scheme == "data" || scheme == "blob") return false
                // mailto:, tel:, intent: and apps' own links go to the app that handles them.
                runCatching {
                    val intent = if (scheme == "intent") Intent.parseUri(request.url.toString(), Intent.URI_INTENT_SCHEME) else Intent(Intent.ACTION_VIEW, request.url)
                    intent.addCategory(Intent.CATEGORY_BROWSABLE)
                    activity.startActivity(intent)
                }
                return true
            }

            override fun onPageStarted(view: WebView, url: String, favicon: Bitmap?) {
                if (hostOf(url) != tab.host) {
                    tab.favicon = favicon?.asImageBitmap()
                }
                tab.url = url
                tab.loading = true
                tab.blocked = 0
                model.barFolded = false
            }

            override fun onPageCommitVisible(view: WebView, url: String) = readColour(view, tab)

            override fun onPageFinished(view: WebView, url: String) {
                tab.loading = false
                tab.progress = 1f
                readColour(view, tab)
            }

            override fun doUpdateVisitedHistory(view: WebView, url: String, isReload: Boolean) {
                tab.url = url
                tab.canGoBack = view.canGoBack()
                tab.canGoForward = view.canGoForward()
                if (!isReload && !tab.private) model.recordVisit(url, view.title.orEmpty())
            }
        }

        web.webChromeClient = object : WebChromeClient() {
            override fun onProgressChanged(view: WebView, newProgress: Int) {
                tab.progress = newProgress / 100f
            }

            override fun onReceivedTitle(view: WebView, title: String?) {
                tab.title = title.orEmpty()
                if (!tab.private && title != null) model.retitle(view.url.orEmpty(), title)
            }

            override fun onReceivedIcon(view: WebView, icon: Bitmap?) {
                tab.favicon = icon?.asImageBitmap()
            }
        }

        // Reading down a page folds the bar to the site's name; scrolling back up opens it.
        web.setOnScrollChangeListener { _, _, y, _, oldY ->
            if (!model.foldBar || model.currentId != tab.id) return@setOnScrollChangeListener
            val dy = y - oldY
            when {
                y < 24 -> model.barFolded = false
                dy > 10 -> model.barFolded = true
                dy < -18 -> model.barFolded = false
            }
        }

        tab.desktopAgent = { on ->
            web.settings.userAgentString = if (on) desktopAgent else mobileAgent
            web.reload()
        }
        if (tab.url.isNotEmpty()) web.loadUrl(tab.url)
        tab.web = web
        return web
    }

    private fun readColour(view: WebView, tab: Tab) {
        view.evaluateJavascript(COLOUR_SCRIPT) { raw ->
            parseCssColour(raw?.trim('"').orEmpty())?.let { tab.pageColor = it }
        }
    }

    /** A picture of the tab as it is, at half size, for the tabs overview. */
    fun capture(tab: Tab) {
        val web = tab.web ?: return
        if (web.width == 0 || web.height == 0) return
        val scale = 0.5f
        runCatching {
            val bmp = Bitmap.createBitmap((web.width * scale).toInt(), (web.height * scale).toInt(), Bitmap.Config.ARGB_8888)
            val canvas = Canvas(bmp)
            canvas.scale(scale, scale)
            canvas.translate(-web.scrollX.toFloat(), -web.scrollY.toFloat())
            web.draw(canvas)
            tab.thumbnail = bmp.asImageBitmap()
        }
    }
}

/** `#rgb`, `#rrggbb`, `#rrggbbaa`, `rgb(…)` and `rgba(…)`; anything see-through or unknown is null. */
fun parseCssColour(s: String): Color? {
    val t = s.trim().lowercase()
    if (t.startsWith("#")) {
        val h = t.drop(1)
        val full = when (h.length) {
            3 -> h.map { "$it$it" }.joinToString("")
            6 -> h
            8 -> h.take(6)
            else -> return null
        }
        return full.toLongOrNull(16)?.let { Color(0xFF000000 or it) }
    }
    val m = Regex("rgba?\\(([^)]+)\\)").find(t) ?: return null
    val parts = m.groupValues[1].split(',', ' ', '/').filter { it.isNotBlank() }.map { it.trim() }
    if (parts.size < 3) return null
    val (r, g, b) = parts.take(3).map { it.removeSuffix("%").toFloatOrNull() ?: return null }
    val a = parts.getOrNull(3)?.let { if (it.endsWith("%")) it.removeSuffix("%").toFloatOrNull()?.div(100f) else it.toFloatOrNull() } ?: 1f
    if (a < 0.5f) return null
    return Color(r / 255f, g / 255f, b / 255f)
}
