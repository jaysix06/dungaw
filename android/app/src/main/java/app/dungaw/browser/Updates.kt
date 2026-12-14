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
import android.app.PendingIntent
import android.content.pm.PackageInstaller
import android.os.Build
import android.provider.Settings
import androidx.core.content.IntentCompat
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
 * android-v1.2.3. Dungaw looks each time it's opened. When there's a newer one, a card offers
 * it: Update now, Later (asks again when Dungaw is opened an hour or more later) or Not today
 * (asks again tomorrow). The download happens in the card; Dungaw then installs it through
 * Android's package installer, which asks before installing and checks the new APK is signed by
 * the same key as this one, and the card follows the install to the end. Each check is written
 * to updates.log, on this phone only.
 */
object Updates {
    private const val RELEASES = "https://api.github.com/repos/jaysix06/dungaw/releases?per_page=30"
    const val RELEASES_PAGE = "https://github.com/jaysix06/dungaw/releases"
    private const val HOUR = 60 * 60 * 1000L
    /** Opening Dungaw again within this long doesn't look again: switching apps back and forth isn't opening it. */
    private const val REOPEN = 2 * 60 * 1000L

    data class Release(val version: String, val apk: String, val size: Long, val notes: List<String> = emptyList(), val page: String = RELEASES_PAGE)

    enum class State { Idle, Checking, Downloading, Ready, Installing, Failed, InstallFailed }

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

    /** Why the last install didn't finish, for the card. */
    var installProblem by mutableStateOf<String?>(null)
        private set
    /** Sent to Android's setting to let Dungaw install apps; the install carries on when allowed. */
    private var waitingForPermission = false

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

    /** Called when Dungaw comes to the front: offers what's known, and looks again. */
    fun checkIfDue(activity: Activity) {
        if (!::app.isInitialized) return
        if (available == null) prefs.getString("updateFound", null)?.let(::decode)?.takeIf { newer(it.version, installed) }?.let { available = it }
        offerIfDue()
        if (waitingForPermission && app.packageManager.canRequestPackageInstalls()) {
            waitingForPermission = false
            install(activity)
        }
        if (System.currentTimeMillis() - prefs.getLong("updateCheck", 0) >= REOPEN) check()
    }

    /** Asks GitHub for the newest release. A [manual] check (from Settings) opens the card for what it finds. */
    fun check(manual: Boolean = false) {
        if (state == State.Checking || state == State.Downloading || state == State.Installing) return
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
        if (state == State.InstallFailed) state = if (ready?.exists() == true) State.Ready else State.Idle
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

    /** Update now: downloads the new APK in the card, then installs it. */
    fun download(activity: Activity) {
        val r = available ?: return
        ready?.takeIf { it.exists() }?.let {
            state = State.Ready
            install(activity)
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
                log("Downloaded ${r.version}")
                ready = apk
                state = State.Ready
                if (cardOpen) install(activity)
            }
        }
    }

    /** Install: Android's package installer takes the downloaded APK, asks to confirm, and reports back to the card. */
    fun install(activity: Activity) {
        val apk = ready?.takeIf { it.exists() } ?: return download(activity)
        if (state == State.Installing) return
        // The first time, Android has to be told Dungaw may install apps; it carries on once that's allowed.
        if (!app.packageManager.canRequestPackageInstalls()) {
            waitingForPermission = true
            runCatching {
                activity.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${app.packageName}")))
            }.onFailure {
                waitingForPermission = false
                installFailed("Android couldn’t open the setting that lets Dungaw install apps.")
            }
            return
        }
        val version = available?.version.orEmpty()
        state = State.Installing
        installProblem = null
        io.execute {
            val started = runCatching {
                val installer = app.packageManager.packageInstaller
                val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
                    setAppPackageName(app.packageName)
                    setSize(apk.length())
                }
                val id = installer.createSession(params)
                try {
                    installer.openSession(id).use { s ->
                        apk.inputStream().use { input ->
                            s.openWrite("dungaw.apk", 0, apk.length()).use { out ->
                                input.copyTo(out, 64 * 1024)
                                s.fsync(out)
                            }
                        }
                        val answer = Intent(app, UpdateInstallReceiver::class.java).setPackage(app.packageName)
                        val mutable = if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
                        s.commit(PendingIntent.getBroadcast(app, id, answer, PendingIntent.FLAG_UPDATE_CURRENT or mutable).intentSender)
                    }
                } catch (e: Exception) {
                    runCatching { installer.abandonSession(id) }
                    throw e
                }
                id
            }
            main.post {
                started.onSuccess { log("Handed $version to Android to install") }
                    .onFailure { installFailed("Android couldn’t start installing it.", it.message) }
            }
        }
    }

    /** Android's answers about the install: its confirm screen to show, then how it ended. */
    internal fun installAnswered(context: Context, intent: Intent) {
        val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)
        val message = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE)
        when (status) {
            PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                val confirm = IntentCompat.getParcelableExtra(intent, Intent.EXTRA_INTENT, Intent::class.java)
                if (confirm == null) {
                    installFailed("Android didn’t show its install screen.", message)
                    return
                }
                runCatching { context.startActivity(confirm.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
                    .onFailure { installFailed("Android didn’t show its install screen.", it.message) }
            }
            // Android closes Dungaw as it replaces it; the new version opens next time.
            PackageInstaller.STATUS_SUCCESS -> log("Installed")
            PackageInstaller.STATUS_FAILURE_ABORTED -> {
                log("Install cancelled")
                state = State.Ready
            }
            else -> {
                if (status == PackageInstaller.STATUS_FAILURE_INVALID) {
                    ready?.delete()
                    ready = null
                }
                installFailed(
                    when (status) {
                        PackageInstaller.STATUS_FAILURE_BLOCKED -> "Android or Play Protect stopped it."
                        PackageInstaller.STATUS_FAILURE_CONFLICT -> "It doesn’t match the Dungaw you have. Install it from the release page."
                        PackageInstaller.STATUS_FAILURE_INCOMPATIBLE -> "This phone can’t run this version."
                        PackageInstaller.STATUS_FAILURE_INVALID -> "The download was damaged. Try again to download it afresh."
                        PackageInstaller.STATUS_FAILURE_STORAGE -> "There isn’t enough space. Free some up and try again."
                        else -> "Android couldn’t install it."
                    },
                    "status $status ${message.orEmpty()}",
                )
            }
        }
    }

    private fun installFailed(problem: String, detail: String? = null) {
        log("Couldn’t install: $problem ${detail.orEmpty()}".trim())
        installProblem = problem
        state = State.InstallFailed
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
        // Asks only whether anything changed since the last answer: an unchanged answer is quick
        // and doesn't count against GitHub's limit, so Dungaw can look every time it's opened.
        val known = prefs.getString("updateLatest", null)
        val tag = prefs.getString("updateEtag", null)
        if (known != null && tag != null) conn.setRequestProperty("If-None-Match", tag)
        try {
            if (conn.responseCode == HttpURLConnection.HTTP_NOT_MODIFIED && known != null) {
                return known.takeIf { it.isNotEmpty() }?.let(::decode)
            }
            if (conn.responseCode != 200) throw IllegalStateException("HTTP ${conn.responseCode}")
            val best = newest(JSONArray(conn.inputStream.bufferedReader().readText()))
            prefs.edit()
                .putString("updateLatest", best?.let(::encode).orEmpty())
                .putString("updateEtag", conn.getHeaderField("ETag"))
                .apply()
            return best
        } finally {
            conn.disconnect()
        }
    }

    /** The newest android-v release with an APK, of those GitHub listed. */
    private fun newest(releases: JSONArray): Release? {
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
        if (!::files.isInitialized) return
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

/** Receives Android's answers about an update being installed (see [Updates.install]). */
class UpdateInstallReceiver : android.content.BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) = Updates.installAnswered(context, intent)
}
