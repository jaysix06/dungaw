package app.dungaw.browser

import android.app.role.RoleManager
import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.provider.Settings
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

/**
 * Whether Dungaw is the phone's browser, the one other apps' links open in. Android's own
 * dialog makes it so (the browser role); once someone has said no to it twice Android stops
 * showing it, and the Default apps page in Android's settings is the way left.
 */
object DefaultBrowser {
    /** Dungaw is the default browser. Read again each time Dungaw comes back to the front. */
    var held by mutableStateOf(false)
        private set

    /** The phone lets apps ask for the browser role (some work profiles and kiosks don't). */
    var available by mutableStateOf(false)
        private set

    fun refresh(context: Context) {
        val roles = context.getSystemService(RoleManager::class.java)
        available = roles?.isRoleAvailable(RoleManager.ROLE_BROWSER) == true
        held = available && roles?.isRoleHeld(RoleManager.ROLE_BROWSER) == true
    }

    /** Android's dialog asking to make Dungaw the default browser, or null where there's none. */
    fun request(context: Context): Intent? =
        context.getSystemService(RoleManager::class.java)
            ?.takeIf { it.isRoleAvailable(RoleManager.ROLE_BROWSER) }
            ?.createRequestRoleIntent(RoleManager.ROLE_BROWSER)

    /** Android's Default apps page, where the browser can be changed either way. */
    fun openSettings(context: Context) {
        try {
            context.startActivity(Intent(Settings.ACTION_MANAGE_DEFAULT_APPS_SETTINGS))
        } catch (_: ActivityNotFoundException) {
            context.startActivity(Intent(Settings.ACTION_SETTINGS))
        }
    }
}

/**
 * What another app handed Dungaw, as something to load: a link, a web search, or shared text
 * (its first web address if it has one, else the text itself, searched for). Null for anything
 * that isn't for the web.
 */
fun incomingAddress(action: String?, data: String?, query: String?, text: String?): String? = when (action) {
    Intent.ACTION_VIEW -> data?.trim()?.takeIf { it.startsWith("http://", true) || it.startsWith("https://", true) }
    Intent.ACTION_WEB_SEARCH -> query?.trim()?.takeIf { it.isNotEmpty() }
    Intent.ACTION_SEND -> text?.trim()?.takeIf { it.isNotEmpty() }?.let { t ->
        Regex("""https?://\S+""", RegexOption.IGNORE_CASE).find(t)?.value?.trimEnd('.', ',', ')', '"', '\'', '>', ']') ?: t.take(500)
    }
    else -> null
}
