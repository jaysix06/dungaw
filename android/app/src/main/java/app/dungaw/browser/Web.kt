package app.dungaw.browser

import android.Manifest
import android.annotation.SuppressLint
import android.app.Activity
import android.content.Context
import android.content.Intent
import android.content.pm.ActivityInfo
import android.graphics.Bitmap
import android.graphics.Canvas
import android.net.Uri
import android.net.http.SslError
import android.os.Handler
import android.os.Looper
import android.os.Message
import android.view.HapticFeedbackConstants
import android.view.MotionEvent
import android.view.View
import android.webkit.GeolocationPermissions
import android.webkit.PermissionRequest
import android.webkit.SslErrorHandler
import android.webkit.ValueCallback
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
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
import app.dungaw.browser.downloads.Downloads
import app.dungaw.browser.shield.PageExemption
import java.io.ByteArrayInputStream
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

/** What a page needs from the activity: the file picker and Android's own permissions. */
interface WebHost {
    fun chooseFiles(params: WebChromeClient.FileChooserParams, done: (Array<Uri>?) -> Unit)
    fun askAndroid(permissions: Array<String>, done: (Boolean) -> Unit)
}

/**
 * A WebView that reports being pulled down past the top of its page, so the page can be
 * reloaded by pulling, as on the web's own pages, without stealing the scrolls of pages
 * that scroll inside themselves.
 */
@SuppressLint("ViewConstructor", "ClickableViewAccessibility")
class PageWebView(context: Context, private val onPull: (Float, Boolean) -> Unit) : WebView(context) {
    private var lastY = 0f
    private var pullFrom = Float.NaN

    override fun onTouchEvent(event: MotionEvent): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                pullFrom = Float.NaN
                lastY = event.y
            }
            MotionEvent.ACTION_MOVE -> {
                lastY = event.y
                if (!pullFrom.isNaN()) {
                    val d = (event.y - pullFrom).coerceAtLeast(0f)
                    onPull(d, false)
                    if (d == 0f) pullFrom = Float.NaN
                }
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                if (!pullFrom.isNaN()) {
                    onPull((lastY - pullFrom).coerceAtLeast(0f), event.actionMasked == MotionEvent.ACTION_UP)
                    pullFrom = Float.NaN
                }
            }
        }
        return super.onTouchEvent(event)
    }

    override fun overScrollBy(
        deltaX: Int, deltaY: Int, scrollX: Int, scrollY: Int,
        scrollRangeX: Int, scrollRangeY: Int, maxOverScrollX: Int, maxOverScrollY: Int, isTouchEvent: Boolean,
    ): Boolean {
        // The page itself is at its top and the finger keeps pulling down: that's a pull to reload.
        if (isTouchEvent && deltaY < 0 && scrollY <= 0 && pullFrom.isNaN()) pullFrom = lastY
        return super.overScrollBy(deltaX, deltaY, scrollX, scrollY, scrollRangeX, scrollRangeY, maxOverScrollX, maxOverScrollY, isTouchEvent)
    }
}

/**
 * Pages are drawn by Android System WebView, the engine already on the phone, so Dungaw
 * carries no browser engine of its own (as the desktop app leans on WebView2).
 */
object Web {
    const val PRIVATE = "private"
    private val main = Handler(Looper.getMainLooper())

    /** Private tabs share one profile of their own: separate cookies and storage. */
    val privateProfiles: Boolean get() = WebViewFeature.isFeatureSupported(WebViewFeature.MULTI_PROFILE)

    /** Deletes the private profile once its last tab has gone, so it leaves nothing behind. */
    fun forgetPrivate() {
        if (!privateProfiles) return
        main.post { runCatching { ProfileStore.getInstance().deleteProfile(PRIVATE) } }
    }

    /** The cookies a tab's pages see, for downloads that need the page's sign-in. */
    fun cookiesFor(private: Boolean, url: String): String? = runCatching {
        if (private && privateProfiles) ProfileStore.getInstance().getProfile(PRIVATE)?.cookieManager?.getCookie(url)
        else android.webkit.CookieManager.getInstance().getCookie(url)
    }.getOrNull()

    /** Reads the page's own colours as "theme|background": its theme-color for this light or dark, and its background. */
    private const val COLOUR_SCRIPT = """(function(){
var t='',b='';
var ms=document.querySelectorAll('meta[name="theme-color"]');
for(var i=0;i<ms.length;i++){var m=ms[i];if(!m.media||matchMedia(m.media).matches){if(m.content){t=m.content;break;}}}
var e=[document.body,document.documentElement];
for(var j=0;j<e.length;j++){if(!e[j])continue;var c=getComputedStyle(e[j]).backgroundColor;if(c&&c!=='transparent'&&c!=='rgba(0, 0, 0, 0)'){b=c;break;}}
return t+'|'+b;})()"""

    /**
     * Whether the page keeps something at the bottom of the screen: looks at what's under three
     * points just above the bottom edge for a fixed or sticky element that reaches the edge and
     * isn't a whole-page overlay.
     */
    private const val PINNED_SCRIPT = """(function(){
var h=innerHeight,w=innerWidth;if(!h||!w||!document.elementsFromPoint)return false;
var xs=[0.15,0.5,0.85];
for(var i=0;i<xs.length;i++){var s=document.elementsFromPoint(w*xs[i],h-6);
for(var j=0;j<s.length;j++){for(var el=s[j];el&&el!==document.body&&el!==document.documentElement;el=el.parentElement){
var cs=getComputedStyle(el);if(cs.position!=='fixed'&&cs.position!=='sticky')continue;
var r=el.getBoundingClientRect();
if(r.bottom>=h-2&&r.height>=24&&r.height<h*0.5&&cs.visibility!=='hidden'&&parseFloat(cs.opacity)>0.05)return true;}}}
return false;})()"""

    /**
     * Looks for something kept at the bottom of the page (see [PINNED_SCRIPT]). Once found it
     * stays found until a [fresh] look at a changed page, so a bar that hides while scrolling
     * doesn't make the page resize under the reader.
     */
    private fun checkPinned(view: WebView, tab: Tab, model: BrowserModel, fresh: Boolean = false) {
        view.evaluateJavascript(PINNED_SCRIPT) { raw ->
            val pinned = raw == "true"
            if (pinned && !tab.pinnedBottom) {
                tab.pinnedBottom = true
            } else if (!pinned && fresh) {
                tab.pinnedBottom = false
            }
        }
    }

    /** The colour an icon is made of (see SiteColour.iconAccent), read from a copy at most 48 px across. */
    fun iconAccent(icon: Bitmap): Int? = runCatching {
        val soft = if (icon.config == Bitmap.Config.HARDWARE) icon.copy(Bitmap.Config.ARGB_8888, false) else icon
        val scale = minOf(1f, 48f / maxOf(soft.width, soft.height))
        val small = if (scale < 1f) Bitmap.createScaledBitmap(soft, maxOf(1, (soft.width * scale).toInt()), maxOf(1, (soft.height * scale).toInt()), true) else soft
        val pixels = IntArray(small.width * small.height)
        small.getPixels(pixels, 0, small.width, 0, 0, small.width, small.height)
        SiteColour.iconAccent(pixels)
    }.getOrNull()

    /** The shape of the video in full screen, to turn the phone the way it fits. */
    private const val VIDEO_SHAPE_SCRIPT = """(function(){
var e=document.fullscreenElement||document.webkitFullscreenElement;
var v=e&&(e.tagName==='VIDEO'?e:e.querySelector('video'));
if(!v){var a=document.querySelectorAll('video');for(var i=0;i<a.length;i++){if(a[i].videoWidth&&(!v||!a[i].paused))v=a[i];}}
return v&&v.videoWidth?(v.videoWidth+'x'+v.videoHeight):'';})()"""

    private val desktopAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36"

    @SuppressLint("SetJavaScriptEnabled")
    fun create(activity: Activity, model: BrowserModel, tab: Tab, ground: Color): WebView {
        val host = activity as WebHost
        val web = PageWebView(activity) { distance, released ->
            if (model.currentId != tab.id || tab.blank) return@PageWebView
            model.pull = if (released) 0f else distance
            if (released && distance >= pullToReload(activity)) model.reload(tab)
        }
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
            setSupportMultipleWindows(true)
            javaScriptCanOpenWindowsAutomatically = false
            setGeolocationEnabled(true)
            if (tab.private) cacheMode = WebSettings.LOAD_NO_CACHE
        }
        if (WebViewFeature.isFeatureSupported(WebViewFeature.ALGORITHMIC_DARKENING)) {
            WebSettingsCompat.setAlgorithmicDarkeningAllowed(web.settings, true)
        }
        // WebView tells every site which app it's in (X-Requested-With); Dungaw doesn't.
        if (WebViewFeature.isFeatureSupported(WebViewFeature.REQUESTED_WITH_HEADER_ALLOW_LIST)) {
            WebSettingsCompat.setRequestedWithHeaderOriginAllowList(web.settings, emptySet())
        }
        val mobileAgent = web.settings.userAgentString
        useSharedScript(web, tab)

        web.webViewClient = object : WebViewClient() {
            override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse? {
                val requestHost = request.url.host ?: return null
                val url = request.url.toString()
                if (request.isForMainFrame) {
                    // A new page: its hiding and scriptlets are put in place before its document
                    // is made (this thread waits a moment for that), so nothing shows and vanishes.
                    tab.pageHost = requestHost.removePrefix("www.")
                    tab.pageUrl = url
                    val off = model.levelSnapshot == Blocker.Level.Off || tab.pageHost in model.allowedSnapshot
                    tab.exemption = if (off) PageExemption.None else Shield.exemptionsFor(url)
                    preparePage(web, tab, url, off)
                    return null
                }
                if (model.levelSnapshot == Blocker.Level.Off) return null
                val page = tab.pageUrl
                if (tab.pageHost in model.allowedSnapshot || tab.exemption.has(PageExemption.Document)) return null
                // YouTube checks for a blocker with this one script: letting it load keeps its
                // ad-blocker wall down (its ads are taken out of the player's data instead).
                if (url.contains("static.doubleclick.net/instream/ad_status.js") && tab.pageHost.endsWith("youtube.com")) return null
                if (!Shield.blocks(url, page, Shield.typeOf(request))) return null
                main.post { tab.blocked++ }
                return WebResourceResponse("text/plain", "utf-8", 204, "Blocked", emptyMap(), ByteArrayInputStream(ByteArray(0)))
            }

            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                val scheme = request.url.scheme ?: return false
                if (scheme == "http" || scheme == "https") {
                    // Tracking parameters (utm_source, fbclid…) come off a link before it's followed.
                    if (request.isForMainFrame && model.levelSnapshot != Blocker.Level.Off && hostOf(request.url.toString()) !in model.allowedSnapshot) {
                        val clean = Shield.clean(request.url.toString())
                        if (clean != null) {
                            view.loadUrl(clean)
                            return true
                        }
                    }
                    return false
                }
                if (scheme == "about" || scheme == "data" || scheme == "blob") return false
                // mailto:, tel:, intent: and apps' own links go to the app that handles them.
                runCatching {
                    val intent = if (scheme == "intent") Intent.parseUri(request.url.toString(), Intent.URI_INTENT_SCHEME) else Intent(Intent.ACTION_VIEW, request.url)
                    intent.addCategory(Intent.CATEGORY_BROWSABLE)
                    intent.component = null
                    intent.selector = null
                    activity.startActivity(intent)
                }
                return true
            }

            override fun onPageStarted(view: WebView, url: String, favicon: Bitmap?) {
                if (hostOf(url) != tab.host) {
                    tab.favicon = favicon?.asImageBitmap()
                    tab.pageColor = null
                    tab.pinnedBottom = false
                    tab.url = url
                    model.siteChanged(tab)
                    if (favicon != null) {
                        tab.iconAccent = iconAccent(favicon)
                        tab.iconRead = true
                        model.recolour(tab)
                    }
                    // A question from the last site goes unanswered once it's gone.
                    if (model.prompt?.tabId == tab.id) model.answerPrompt(false)
                }
                tab.url = url
                tab.pending = false
                tab.loading = true
                tab.blocked = 0
                tab.error = null
                model.barFolded = false
                model.barHeld = false
            }

            override fun onPageCommitVisible(view: WebView, url: String) {
                lateScripts(view, tab)
                readColour(view, tab, model)
                checkPinned(view, tab, model)
            }

            override fun onPageFinished(view: WebView, url: String) {
                tab.loading = false
                tab.progress = 1f
                readColour(view, tab, model, final = true)
                checkPinned(view, tab, model, fresh = true)
                if (!tab.private) model.sessionChanged()
            }

            override fun doUpdateVisitedHistory(view: WebView, url: String, isReload: Boolean) {
                tab.url = url
                tab.canGoBack = view.canGoBack()
                tab.canGoForward = view.canGoForward()
                if (!isReload && !tab.private) model.recordVisit(url, view.title.orEmpty())
                // A page that changes in place (a web app moving between its screens) is looked at again once it has drawn.
                if (!isReload) view.postDelayed({ if (tab.web === view) checkPinned(view, tab, model, fresh = true) }, 700)
            }

            override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
                if (!request.isForMainFrame) return
                // A cancelled load or a link to an app isn't a page that failed.
                if (error.errorCode == ERROR_UNKNOWN || error.errorCode == ERROR_UNSUPPORTED_SCHEME) return
                tab.error = PageError.Unreachable(hostOf(request.url.toString()))
                tab.loading = false
            }

            @SuppressLint("WebViewClientOnReceivedSslError")
            override fun onReceivedSslError(view: WebView, handler: SslErrorHandler, error: SslError) {
                // Never proceed: a page with a bad certificate isn't shown, and nothing is sent to it.
                handler.cancel()
                val errorHost = hostOf(error.url)
                if (errorHost == tab.pageHost || errorHost == hostOf(view.url.orEmpty()) || tab.loading && tab.progress < 0.3f) {
                    tab.error = PageError.Certificate(errorHost)
                    tab.loading = false
                }
            }

            override fun onRenderProcessGone(view: WebView, detail: android.webkit.RenderProcessGoneDetail): Boolean {
                // The page's engine stopped (out of memory, or it crashed): this tab starts over,
                // the app carries on.
                main.post {
                    (view.parent as? android.view.ViewGroup)?.removeView(view)
                    if (tab.web === view) tab.web = null
                    view.destroy()
                    tab.restore = null
                    tab.error = PageError.Unreachable(tab.host)
                }
                return true
            }
        }

        web.webChromeClient = object : WebChromeClient() {
            private var custom: View? = null

            override fun onProgressChanged(view: WebView, newProgress: Int) {
                tab.progress = newProgress / 100f
            }

            override fun onReceivedTitle(view: WebView, title: String?) {
                tab.title = title.orEmpty()
                if (!tab.private && title != null) model.retitle(view.url.orEmpty(), title)
            }

            override fun onReceivedIcon(view: WebView, icon: Bitmap?) {
                tab.favicon = icon?.asImageBitmap()
                if (icon != null) {
                    tab.iconAccent = iconAccent(icon)
                    tab.iconRead = true
                    model.recolour(tab, final = !tab.loading)
                }
            }

            // Location and camera: the site asks in Dungaw's own words first; Android asks only
            // after the answer is yes.

            override fun onGeolocationPermissionsShowPrompt(origin: String, callback: GeolocationPermissions.Callback) {
                val site = hostOf(origin)
                val perms = arrayOf(Manifest.permission.ACCESS_FINE_LOCATION, Manifest.permission.ACCESS_COARSE_LOCATION)
                decide(site, SiteAccess.Location) { allow ->
                    if (!allow) callback.invoke(origin, false, false)
                    else host.askAndroid(perms) { granted -> callback.invoke(origin, granted, false) }
                }
            }

            override fun onPermissionRequest(request: PermissionRequest) {
                val media = request.resources.filter {
                    it == PermissionRequest.RESOURCE_VIDEO_CAPTURE || it == PermissionRequest.RESOURCE_AUDIO_CAPTURE
                }
                // Protected media (films and music services' DRM) is let through without asking.
                val quiet = request.resources.filter { it == PermissionRequest.RESOURCE_PROTECTED_MEDIA_ID }
                if (media.isEmpty()) {
                    if (quiet.isNotEmpty()) request.grant(quiet.toTypedArray()) else request.deny()
                    return
                }
                val perms = buildList {
                    if (PermissionRequest.RESOURCE_VIDEO_CAPTURE in media) add(Manifest.permission.CAMERA)
                    if (PermissionRequest.RESOURCE_AUDIO_CAPTURE in media) add(Manifest.permission.RECORD_AUDIO)
                }.toTypedArray()
                decide(hostOf(request.origin.toString()), SiteAccess.Camera) { allow ->
                    if (!allow) request.deny()
                    else host.askAndroid(perms) { granted -> if (granted) request.grant((media + quiet).toTypedArray()) else request.deny() }
                }
            }

            override fun onPermissionRequestCanceled(request: PermissionRequest) {
                if (model.prompt?.tabId == tab.id) model.prompt = null
            }

            private fun decide(site: String, access: SiteAccess, then: (Boolean) -> Unit) {
                when (model.permission(site, access, tab.private)) {
                    Permission.Allow -> then(true)
                    Permission.Block -> then(false)
                    Permission.Ask -> {
                        model.prompt?.let { model.answerPrompt(false) }
                        model.prompt = SitePrompt(tab.id, site, access, then)
                    }
                }
            }

            override fun onShowFileChooser(view: WebView, callback: ValueCallback<Array<Uri>>, params: FileChooserParams): Boolean {
                host.chooseFiles(params) { callback.onReceiveValue(it) }
                return true
            }

            // Full screen video covers everything and turns the phone the way the video fits.

            override fun onShowCustomView(view: View, callback: CustomViewCallback) {
                if (custom != null) {
                    callback.onCustomViewHidden()
                    return
                }
                custom = view
                model.fullscreen = FullScreen(view) {
                    callback.onCustomViewHidden()
                    hide()
                }
                turnToVideo(view, tries = 5)
            }

            /**
             * Turns the phone the way the video fits. The page marks its full-screen element a
             * moment after this is called, so the shape is asked for a few times.
             */
            private fun turnToVideo(view: View, tries: Int) {
                web.evaluateJavascript(VIDEO_SHAPE_SCRIPT) { raw ->
                    if (custom !== view) return@evaluateJavascript
                    val size = raw.trim('"').split('x').mapNotNull { it.toIntOrNull() }
                    if (size.size != 2) {
                        if (tries > 1) main.postDelayed({ turnToVideo(view, tries - 1) }, 150)
                        return@evaluateJavascript
                    }
                    activity.requestedOrientation = if (size[0] >= size[1]) ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE else ActivityInfo.SCREEN_ORIENTATION_SENSOR_PORTRAIT
                }
            }

            override fun onHideCustomView() = hide()

            private fun hide() {
                if (custom == null) return
                custom = null
                model.fullscreen = null
                activity.requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
            }

            // A link that opens a new window opens a new tab beside this one, if a tap asked for it.

            override fun onCreateWindow(view: WebView, isDialog: Boolean, isUserGesture: Boolean, resultMsg: Message): Boolean {
                if (!isUserGesture) return false
                val opened = model.newTab(tab.private)
                opened.pending = true
                opened.openedByPage = true
                val child = create(activity, model, opened, ground)
                (resultMsg.obj as WebView.WebViewTransport).webView = child
                resultMsg.sendToTarget()
                return true
            }

            override fun onCloseWindow(window: WebView) {
                model.tabs.firstOrNull { it.web === window }?.let { model.close(it) }
            }
        }

        // Find on page counts matches as they're found.
        web.setFindListener { active, count, done ->
            if (done || count > 0) {
                tab.findIndex = active
                tab.findCount = count
            }
        }

        // A long press on a link or picture offers what to do with it.
        web.setOnLongClickListener {
            val hit = web.hitTestResult
            when (hit.type) {
                WebView.HitTestResult.SRC_ANCHOR_TYPE -> show(web, model, LinkTarget(hit.extra, null, tab.private))
                WebView.HitTestResult.IMAGE_TYPE -> show(web, model, LinkTarget(null, hit.extra, tab.private))
                WebView.HitTestResult.SRC_IMAGE_ANCHOR_TYPE -> {
                    val image = hit.extra
                    val msg = Handler(Looper.getMainLooper()) { m ->
                        show(web, model, LinkTarget(m.data.getString("url"), image, tab.private))
                        true
                    }.obtainMessage()
                    web.requestFocusNodeHref(msg)
                    true
                }
                else -> false
            }
        }

        web.setDownloadListener { url, userAgent, disposition, mime, length ->
            // The page the download came from, if one is showing (not the download's own address).
            val shown = web.url?.takeIf { it.startsWith("http") && it != url }
            Downloads.fromPage(activity, url, userAgent, disposition, mime, length, referer = shown ?: "", private = tab.private)
            // A tab opened only to start a download has nothing else to show.
            if ((tab.openedByPage || tab.openedByApp) && !web.canGoBack() && shown == null) {
                model.close(tab)
                return@setDownloadListener
            }
            // A download never becomes a page: the tab goes back to what it showed, or to blank.
            tab.url = shown ?: ""
            tab.pageHost = hostOf(tab.url)
            tab.loading = false
            tab.progress = 0f
            tab.pending = false
        }

        // Reading down a page tucks the bar away; scrolling back up opens it, except on a page that
        // keeps its own bar at the bottom (YouTube's tabs), where the open bar would cover it: there
        // only the pill opens it. Once scrolling stops, look again for something kept at the bottom.
        val settled = Runnable { checkPinned(web, tab, model) }
        web.setOnScrollChangeListener { _, _, y, _, oldY ->
            web.removeCallbacks(settled)
            web.postDelayed(settled, 350)
            if (!model.foldBar || model.currentId != tab.id || model.finding) return@setOnScrollChangeListener
            val dy = y - oldY
            when {
                dy > 10 -> {
                    model.barFolded = true
                    model.barHeld = false
                }
                dy < -18 && !tab.pinnedBottom -> model.barFolded = false
            }
        }

        tab.desktopAgent = { on ->
            web.settings.userAgentString = if (on) desktopAgent else mobileAgent
            web.reload()
        }
        val restore = tab.restore
        tab.restore = null
        val restored = restore != null && runCatching { web.restoreState(restore) }.getOrNull() != null
        if (!restored && tab.url.isNotEmpty()) {
            // An address given before the rules were read (a link from another app at launch)
            // is cleaned now that they are.
            if (model.levelSnapshot != Blocker.Level.Off && tab.host !in model.allowedSnapshot) Shield.clean(tab.url)?.let { tab.url = it }
            web.loadUrl(tab.url)
        }
        tab.web = web
        return web
    }


    private val documentStart: Boolean get() = WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)

    /** Puts the blocker's shared script (generic hiding, YouTube) in every page this view makes. */
    fun useSharedScript(web: WebView, tab: Tab) {
        if (!documentStart) return
        tab.sharedScript?.remove()
        tab.sharedScript = runCatching { WebViewCompat.addDocumentStartJavaScript(web, Shield.sharedScript(), setOf("*")) }.getOrNull()
        tab.sharedVersion = Shield.version
    }

    /**
     * New rules are in: every view gets the new shared script, and the page it shows takes
     * them at once (the old shared sheet comes out first), as on the desktop.
     */
    fun refreshBlocker(web: WebView, tab: Tab, model: BrowserModel) {
        useSharedScript(web, tab)
        val url = tab.pageUrl
        if (tab.blank || originOf(url) == null) return
        val off = model.levelSnapshot == Blocker.Level.Off || tab.pageHost in model.allowedSnapshot
        tab.exemption = if (off) PageExemption.None else Shield.exemptionsFor(url)
        val page = Shield.pageScript(url, off, tab.exemption)
        if (documentStart) {
            tab.pageScript?.remove()
            tab.pageScript = runCatching { WebViewCompat.addDocumentStartJavaScript(web, page, setOf(originOf(url)!!)) }.getOrNull()
        }
        val swap = "(() => { const g = document.__dungawShared; if (g) { document.adoptedStyleSheets = document.adoptedStyleSheets.filter(x => x !== g); delete document.__dungawShared; } })();\n"
        web.evaluateJavascript(swap + Shield.sharedScript() + page, null)
    }

    /**
     * Called on the network thread as a page is asked for: its site's hiding and scriptlets are
     * registered for its origin before its document exists. The thread waits briefly for that.
     */
    private fun preparePage(web: WebView, tab: Tab, url: String, off: Boolean) {
        val script = Shield.pageScript(url, off, tab.exemption)
        val origin = originOf(url) ?: return
        val done = CountDownLatch(1)
        main.post {
            try {
                if (documentStart) {
                    if (tab.sharedVersion != Shield.version) useSharedScript(web, tab)
                    tab.pageScript?.remove()
                    tab.pageScript = runCatching { WebViewCompat.addDocumentStartJavaScript(web, script, setOf(origin)) }.getOrNull()
                } else {
                    tab.lateScript = script
                }
            } finally {
                done.countDown()
            }
        }
        done.await(300, TimeUnit.MILLISECONDS)
    }

    /** On WebViews too old to add scripts before a page's own, they go in as it first shows. */
    private fun lateScripts(view: WebView, tab: Tab) {
        if (documentStart || tab.lateScript.isEmpty()) return
        view.evaluateJavascript(tab.lateScript + Shield.sharedScript(), null)
        tab.lateScript = ""
    }

    private fun originOf(url: String): String? {
        val u = Uri.parse(url)
        val scheme = u.scheme ?: return null
        val host = u.host ?: return null
        if (scheme != "http" && scheme != "https") return null
        return "$scheme://$host" + if (u.port != -1) ":${u.port}" else ""
    }

    private fun show(web: WebView, model: BrowserModel, target: LinkTarget): Boolean {
        if (target.link == null && target.image == null) return false
        web.performHapticFeedback(HapticFeedbackConstants.LONG_PRESS)
        model.link = target
        return true
    }

    /** How far a page is pulled down before letting go reloads it. */
    fun pullToReload(context: Context) = 96f * context.resources.displayMetrics.density

    /** The strip takes the theme-color, else the background; Dungaw's own colour is read from both and the icon. */
    private fun readColour(view: WebView, tab: Tab, model: BrowserModel, final: Boolean = false) {
        view.evaluateJavascript(COLOUR_SCRIPT) { raw ->
            val parts = raw?.trim('"').orEmpty().split('|')
            val theme = parseCssColour(parts.getOrNull(0).orEmpty())
            val background = parseCssColour(parts.getOrNull(1).orEmpty())
            (theme ?: background)?.let { tab.pageColor = it }
            tab.themeColor = theme?.toArgb()
            model.recolour(tab, final)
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
