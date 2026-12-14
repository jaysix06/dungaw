package app.dungaw

import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Bundle
import android.webkit.CookieManager
import android.webkit.WebChromeClient
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.content.ContextCompat
import app.dungaw.browser.BrowserModel
import app.dungaw.browser.DungawApp
import app.dungaw.browser.Shield
import app.dungaw.browser.Updates
import app.dungaw.browser.WebHost
import app.dungaw.browser.downloads.Downloads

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

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        model = BrowserModel(this)
        Shield.init(this, model.level)
        Downloads.init(this, model.files)
        Updates.init(this, model.files)
        open(intent)
        setContent { DungawApp(model) }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        open(intent)
    }

    /** A link from another app opens in a new tab (or the blank one already open). */
    private fun open(intent: Intent?) {
        if (intent?.action == SHOW_DOWNLOADS) {
            model.showDownloads = true
            return
        }
        val url = intent?.takeIf { it.action == Intent.ACTION_VIEW }?.dataString ?: return
        if (!url.startsWith("http://") && !url.startsWith("https://")) return
        val tab = if (model.current.blank && !model.current.private) model.current else model.newTab(private = false)
        model.go(url, tab)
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
        Updates.checkIfDue()
    }

    companion object {
        const val SHOW_DOWNLOADS = "app.dungaw.SHOW_DOWNLOADS"
    }
}
