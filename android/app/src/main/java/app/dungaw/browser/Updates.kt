package app.dungaw.browser

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Handler
import android.os.Looper
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.FileProvider
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.text.SimpleDateFormat
import java.time.LocalDate
import java.util.Date
import java.util.Locale
import java.util.concurrent.Executors
import org.json.JSONArray
import org.json.JSONObject

/**
 * Updates come from the same place as the desktop app's: Dungaw's releases on GitHub, tagged
 * android-v1.2.3. Dungaw looks when it's opened (at most once an hour). When there's a newer
 * one, a card offers it: Update now, Later (asks again when Dungaw is opened an hour or more
 * later) or
 * Not today (asks again tomorrow). The download happens in the card, then Android's installer
 * asks before installing; Android also checks the new APK is signed by the same key as this
 * one. Each check is written to updates.log, on this phone only.
 */
object Updates {
    private const val RELEASES = "https://api.github.com/repos/jaysix06/dungaw/releases?per_page=30"
    const val RELEASES_PAGE = "https://github.com/jaysix06/dungaw/releases"
    private const val HOUR = 60 * 60 * 1000L

    data class Release(val version: String, val apk: String, val size: Long, val notes: List<String> = emptyList(), val page: String = RELEASES_PAGE)

    enum class State { Idle, Checking, Downloading, Ready, Failed }

    var available by mutableStateOf<Release?>(null)
        private set
    var state by mutableStateOf(State.Idle)
        private set
    var done by mutableLongStateOf(0L)
        private set
    var total by mutableLongStateOf(0L)
        private set

    /** Whether the update card is up. */
    var cardOpen by mutableStateOf(false)
        private set

    /** What the last check from Settings found, for its row. */
    var upToDate by mutableStateOf(false)
        private set
    var checkFailed by mutableStateOf(false)
        private set

    @Volatile private var cancelled = false
    private var ready: File? = null

    private lateinit var app: Context
    private lateinit var files: Files
    private val main = Handler(Looper.getMainLooper())
    private val io = Executors.newSingleThreadExecutor { Thread(it, "dungaw-updates").apply { isDaemon = true } }
    private val prefs get() = app.getSharedPreferences("dungaw", Context.MODE_PRIVATE)

    val installed: String get() = runCatching {
        app.packageManager.getPackageInfo(app.packageName, 0).versionName
    }.getOrNull() ?: "0"

    fun init(context: Context, files: Files) {
        app = context.applicationContext
        this.files = files
    }

    /** Called when Dungaw comes to the front: offers what's known, and looks again if it's been an hour. */
    fun checkIfDue() {
        if (!::app.isInitialized) return
        if (available == null) prefs.getString("updateFound", null)?.let(::decode)?.takeIf { newer(it.version, installed) }?.let { available = it }
        offerIfDue()
        if (System.currentTimeMillis() - prefs.getLong("updateCheck", 0) >= HOUR) check()
    }

    /** Asks GitHub for the newest release. A [manual] check (from Settings) opens the card for what it finds. */
    fun check(manual: Boolean = false) {
        if (state == State.Checking || state == State.Downloading) return
        upToDate = false
        checkFailed = false
        val before = state
        state = State.Checking
        io.execute {
            val found = runCatching { latest() }
            found.onSuccess { r ->
                // A failed check is tried again the next time Dungaw is opened.
                prefs.edit().putLong("updateCheck", System.currentTimeMillis()).apply()
                val offer = r?.takeIf { newer(it.version, installed) }
                prefs.edit().putString("updateFound", offer?.let(::encode)).apply()
                log(if (offer != null) "Found ${offer.version} (this is $installed)" else "Up to date ($installed)")
                main.post {
                    if (offer?.version != available?.version) {
                        ready = null
                        state = State.Idle
                    } else {
                        state = if (before == State.Checking) State.Idle else before
                    }
                    available = offer
                    if (manual) {
                        upToDate = offer == null
                        showCard()
                    } else {
                        offerIfDue()
                    }
                }
            }.onFailure { e ->
                log("Couldn’t check: ${e.message}")
                main.post {
                    state = if (before == State.Checking) State.Idle else before
                    if (manual) checkFailed = true
                }
            }
        }
    }

    /** Opens the card for the release on offer, unless it was put off with Later or Not today. */
    private fun offerIfDue() {
        val r = available ?: return
        if (System.currentTimeMillis() - prefs.getLong("updateLaterAt", 0) < HOUR) return
        if (prefs.getString("updateHiddenVersion", null) == r.version && prefs.getString("updateHiddenDate", null) == LocalDate.now().toString()) return
        cardOpen = true
    }

    /** Opens the card from the menu or Settings, whatever was chosen before. */
    fun showCard() {
        if (available != null) cardOpen = true
    }

    /** Later: closes the card; it comes back when Dungaw is opened an hour or more from now. */
    fun later() {
        if (state == State.Downloading) cancel()
        if (state == State.Failed) state = State.Idle
        prefs.edit().putLong("updateLaterAt", System.currentTimeMillis()).apply()
        cardOpen = false
    }

    /** Not today: closes the card until tomorrow, for this version. A newer one is offered at once. */
    fun notToday() {
        val r = available ?: return later()
        prefs.edit().putString("updateHiddenVersion", r.version).putString("updateHiddenDate", LocalDate.now().toString()).apply()
        later()
    }

    fun cancel() {
        cancelled = true
    }

    /** Update now: downloads the new APK in the card, then hands it to Android's installer. */
    fun download(activity: Activity) {
        val r = available ?: return
        ready?.takeIf { it.exists() }?.let {
            state = State.Ready
            openInstaller(activity, it)
            return
        }
        if (state == State.Downloading) return
        state = State.Downloading
        cancelled = false
        done = 0L
        total = r.size
        io.execute {
            val dir = File(app.cacheDir, "updates").apply { mkdirs() }
            val apk = File(dir, "dungaw-${r.version}.apk")
            val ok = runCatching {
                if (!apk.exists() || (r.size > 0 && apk.length() != r.size)) {
                    dir.listFiles()?.forEach { it.delete() }
                    fetch(r, apk)
                }
            }
            main.post {
                if (ok.isFailure) {
                    apk.delete()
                    File(dir, apk.name + ".part").delete()
                    if (cancelled) {
                        log("Stopped downloading ${r.version}")
                        state = State.Idle
                    } else {
                        log("Couldn’t download ${r.version}: ${ok.exceptionOrNull()?.message}")
                        state = State.Failed
                    }
                    return@post
                }
                log("Downloaded ${r.version}, opening the installer")
                ready = apk
                state = State.Ready
                if (cardOpen) openInstaller(activity, apk)
            }
        }
    }

    /** Android's own install screen; it asks to confirm, and the first time to let Dungaw install apps. */
    fun openInstaller(activity: Activity, file: File? = null) {
        val apk = file ?: ready ?: return
        val uri = FileProvider.getUriForFile(activity, "${activity.packageName}.files", apk)
        val install = Intent(Intent.ACTION_VIEW)
            .setDataAndType(uri, "application/vnd.android.package-archive")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        runCatching { activity.startActivity(install) }.onFailure { state = State.Failed }
    }

    fun openReleasePage(activity: Activity) {
        runCatching { activity.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(available?.page ?: RELEASES_PAGE))) }
    }

    private fun fetch(r: Release, to: File) {
        val conn = URL(r.apk).openConnection() as HttpURLConnection
        conn.setRequestProperty("User-Agent", "Dungaw-Android")
        conn.connectTimeout = 15_000
        conn.readTimeout = 30_000
        try {
            if (conn.responseCode != 200) throw IllegalStateException("HTTP ${conn.responseCode}")
            val size = conn.contentLengthLong.takeIf { it > 0 } ?: r.size
            main.post { total = size }
            val tmp = File(to.parentFile, to.name + ".part")
            conn.inputStream.use { input ->
                tmp.outputStream().use { out ->
                    val buf = ByteArray(64 * 1024)
                    var got = 0L
                    var shown = 0L
                    while (true) {
                        if (cancelled) throw InterruptedException("Stopped")
                        val n = input.read(buf)
                        if (n < 0) break
                        out.write(buf, 0, n)
                        got += n
                        if (got - shown >= 128 * 1024) {
                            shown = got
                            val now = got
                            main.post { done = now }
                        }
                    }
                    val now = got
                    main.post { done = now }
                }
            }
            if (size > 0 && tmp.length() != size) throw IllegalStateException("Got ${tmp.length()} of $size bytes")
            if (!tmp.renameTo(to)) throw IllegalStateException("Couldn’t keep the download")
        } finally {
            conn.disconnect()
        }
    }

    private fun latest(): Release? {
        val conn = URL(RELEASES).openConnection() as HttpURLConnection
        conn.setRequestProperty("User-Agent", "Dungaw-Android")
        conn.setRequestProperty("Accept", "application/vnd.github+json")
        conn.connectTimeout = 15_000
        conn.readTimeout = 20_000
        try {
            if (conn.responseCode != 200) throw IllegalStateException("HTTP ${conn.responseCode}")
            val releases = JSONArray(conn.inputStream.bufferedReader().readText())
            var best: Release? = null
            for (i in 0 until releases.length()) {
                val rel = releases.getJSONObject(i)
                if (rel.optBoolean("draft") || rel.optBoolean("prerelease")) continue
                val tag = rel.optString("tag_name")
                if (!tag.startsWith("android-v")) continue
                val version = tag.removePrefix("android-v")
                val assets = rel.optJSONArray("assets") ?: continue
                for (j in 0 until assets.length()) {
                    val a = assets.getJSONObject(j)
                    if (!a.optString("name").endsWith(".apk")) continue
                    val r = Release(
                        version,
                        a.getString("browser_download_url"),
                        a.optLong("size"),
                        releaseNotes(rel.optString("body")),
                        rel.optString("html_url").takeIf { it.startsWith("https://github.com/") } ?: RELEASES_PAGE,
                    )
                    if (best == null || newer(r.version, best.version)) best = r
                    break
                }
            }
            return best
        } finally {
            conn.disconnect()
        }
    }

    private fun newer(a: String, b: String) = isNewerVersion(a, b)

    private fun encode(r: Release) = JSONObject()
        .put("version", r.version).put("apk", r.apk).put("size", r.size).put("page", r.page)
        .put("notes", JSONArray(r.notes)).toString()

    private fun decode(s: String): Release? = runCatching {
        val o = JSONObject(s)
        val notes = o.optJSONArray("notes")?.let { a -> List(a.length()) { a.getString(it) } }.orEmpty()
        Release(o.getString("version"), o.getString("apk"), o.optLong("size"), notes, o.optString("page", RELEASES_PAGE))
    }.getOrElse {
        // 0.0.2 kept it as three lines.
        s.split('\n').takeIf { it.size == 3 }?.let { Release(it[0], it[1], it[2].toLongOrNull() ?: 0) }
    }

    private fun log(line: String) {
        val stamp = SimpleDateFormat("yyyy-MM-dd HH:mm", Locale.ROOT).format(Date())
        val old = files.read("updates.log").orEmpty().lines().filter { it.isNotBlank() }.takeLast(199)
        files.write("updates.log", (old + "$stamp  $line").joinToString("\n") + "\n")
    }
}

/** Whether version [a] is later than [b], number by number (1.10.0 is after 1.9.2). */
fun isNewerVersion(a: String, b: String): Boolean {
    val x = a.split('.', '-').map { it.toIntOrNull() ?: 0 }
    val y = b.split('.', '-').map { it.toIntOrNull() ?: 0 }
    for (i in 0 until maxOf(x.size, y.size)) {
        val d = x.getOrElse(i) { 0 } - y.getOrElse(i) { 0 }
        if (d != 0) return d > 0
    }
    return false
}

/**
 * A release's list items as plain sentences, for the update card: "- **Faster.** Pages load"
 * becomes "Faster. Pages load". Paragraphs that aren't list items are left to the release page.
 */
fun releaseNotes(body: String, most: Int = 5): List<String> =
    body.lineSequence()
        .map { it.trim() }
        .filter { it.startsWith("- ") || it.startsWith("* ") }
        .map { line ->
            line.drop(2)
                .replace(Regex("""\[([^\]]+)]\([^)]*\)"""), "$1")
                .replace("**", "")
                .replace("__", "")
                .replace("`", "")
                .trim()
        }
        .filter { it.isNotEmpty() }
        .take(most)
        .toList()
