package app.dungaw

import android.content.Intent
import android.os.Bundle
import android.webkit.CookieManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import app.dungaw.browser.BrowserModel
import app.dungaw.browser.DungawApp

class MainActivity : ComponentActivity() {
    // The configuration changes the activity handles itself (manifest) keep this alive
    // across rotation and theme changes, so tabs and their pages survive them.
    private lateinit var model: BrowserModel

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        model = BrowserModel(this)
        open(intent)
        setContent { DungawApp(model) }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        open(intent)
    }

    /** A link from another app opens in a new tab (or the blank one already open). */
    private fun open(intent: Intent?) {
        val url = intent?.takeIf { it.action == Intent.ACTION_VIEW }?.dataString ?: return
        val tab = if (model.current.blank && !model.current.private) model.current else model.newTab(private = false)
        model.go(url, tab)
    }

    override fun onPause() {
        super.onPause()
        CookieManager.getInstance().flush()
        model.tabs.forEach { it.web?.onPause() }
    }

    override fun onResume() {
        super.onResume()
        model.tabs.forEach { it.web?.onResume() }
    }
}
