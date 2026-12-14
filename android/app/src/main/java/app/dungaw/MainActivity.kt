package app.dungaw

import android.app.SearchManager
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Bundle
import android.os.SystemClock
import android.webkit.CookieManager
import android.webkit.WebChromeClient
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.content.ContextCompat
import app.dungaw.browser.BrowserModel
import app.dungaw.browser.DefaultBrowser
import app.dungaw.browser.DungawApp
import app.dungaw.browser.Shield
import app.dungaw.browser.nightMode
import app.dungaw.browser.Updates
import app.dungaw.browser.WebHost
import app.dungaw.browser.downloads.Downloads
import app.dungaw.browser.incomingAddress

class MainActivity : ComponentActivity(), WebHost {
    // The configuration changes the activity handles itself (manifest) keep this alive
    // across rotation and theme changes, so tabs and their pages survive them.
    private lateinit var model: BrowserModel

    private var filesDone: ((Array<Uri>?) -> Unit)? = null
    private val pickFiles = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        filesDone?.invoke(WebChromeClient.FileChooserParams.parseResult(result.resultCode, result.data))
        filesDone = null
    }

    private var androidDone: ((Boolean) -> Unit)? = null
    private val askPermissions = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { result ->
        androidDone?.invoke(result.values.any { it })
        androidDone = null
    }

    // Android answers at once, without showing its dialog, once someone has said no to it
    // twice; then its Default apps page is opened instead.
    private var askedAt = 0L
    private val askDefault = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        DefaultBrowser.refresh(this)
        if (!DefaultBrowser.held && SystemClock.elapsedRealtime() - askedAt < 400) DefaultBrowser.openSettings(this)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        model = BrowserModel(this)
        nightMode(this, model.theme)
        Shield.init(this, model.level)
        Downloads.init(this, model.files)
        Updates.init(this, model.files)
        DefaultBrowser.refresh(this)
        // Brought back from Recents, or remade after Android stopped it: the link it was
        // started with has been opened already.
        if (savedInstanceState == null && intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY == 0) open(intent)
        setContent { DungawApp(model) }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        open(intent)
    }

    /**
     * A link from another app opens in a new tab (or the blank one already open), and Back at
     * its first page goes back to that app. Web searches and shared text open the same way.
     */
    private fun open(intent: Intent?) {
        if (intent?.action == SHOW_DOWNLOADS) {
            model.showDownloads = true
            return
        }
        val address = incomingAddress(
            intent?.action,
            intent?.dataString,
            intent?.getStringExtra(SearchManager.QUERY),
            intent?.getCharSequenceExtra(Intent.EXTRA_TEXT)?.toString(),
        ) ?: return
        val tab = if (model.current.blank && !model.current.private) model.current else model.newTab(private = false)
        tab.openedByApp = intent?.action == Intent.ACTION_VIEW
        model.go(address, tab)
        model.linkArrived++
    }

    /** Android's dialog to make Dungaw the default browser, or its Default apps page. */
    fun makeDefault() {
        val ask = DefaultBrowser.request(this)
        if (ask == null || DefaultBrowser.held) {
            DefaultBrowser.openSettings(this)
            return
        }
        askedAt = SystemClock.elapsedRealtime()
        try {
            askDefault.launch(ask)
        } catch (_: Exception) {
            DefaultBrowser.openSettings(this)
        }
    }

    override fun chooseFiles(params: WebChromeClient.FileChooserParams, done: (Array<Uri>?) -> Unit) {
        filesDone?.invoke(null)
        filesDone = done
        try {
            pickFiles.launch(params.createIntent())
        } catch (_: Exception) {
            filesDone = null
            done(null)
        }
    }

    override fun askAndroid(permissions: Array<String>, done: (Boolean) -> Unit) {
        if (permissions.any { ContextCompat.checkSelfPermission(this, it) == PackageManager.PERMISSION_GRANTED }) {
            done(true)
            return
        }
        androidDone?.invoke(false)
        androidDone = done
        askPermissions.launch(permissions)
    }

    override fun onPause() {
        super.onPause()
        CookieManager.getInstance().flush()
        model.saveSession()
        model.tabs.forEach { it.web?.onPause() }
    }

    override fun onResume() {
        super.onResume()
        model.tabs.forEach { it.web?.onResume() }
        DefaultBrowser.refresh(this)
        Updates.checkIfDue(this)
    }

    companion object {
        const val SHOW_DOWNLOADS = "app.dungaw.SHOW_DOWNLOADS"
    }
}
