package app.dungaw.browser

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.os.Handler
import android.os.Looper
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.FileProvider
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.concurrent.Executors
import org.json.JSONArray

/**
 * Updates come from the same place as the desktop app's: Dungaw's releases on GitHub, tagged
 * android-v1.2.3. Dungaw looks once a day; when there's a newer one, a dot on ⋯ says so and
 * Settings offers to install it. Android checks the new APK is signed by the same key as this
 * one before it installs anything. Each check is written to updates.log, on this phone only.
 */
object Updates {
    private const val RELEASES = "https://api.github.com/repos/jaysix06/dungaw/releases?per_page=30"
    private const val DAY = 24 * 60 * 60 * 1000L

    data class Release(val version: String, val apk: String, val size: Long)

    enum class State { Idle, Checking, Downloading, Failed }

    var available by mutableStateOf<Release?>(null)
        private set
    var state by mutableStateOf(State.Idle)
        private set
    var progress by mutableFloatStateOf(0f)
        private set

    private lateinit var app: Context
    private lateinit var files: Files
    private val main = Handler(Looper.getMainLooper())
    private val io = Executors.newSingleThreadExecutor { Thread(it, "dungaw-updates").apply { isDaemon = true } }

    val installed: String get() = runCatching {
        app.packageManager.getPackageInfo(app.packageName, 0).versionName
    }.getOrNull() ?: "0"

    fun init(context: Context, files: Files) {
        app = context.applicationContext
        this.files = files
    }

    fun checkIfDue() {
        if (!::app.isInitialized) return
        val prefs = app.getSharedPreferences("dungaw", Context.MODE_PRIVATE)
        if (System.currentTimeMillis() - prefs.getLong("updateCheck", 0) < DAY) {
            // A newer release found earlier is still offered.
            if (available == null) prefs.getString("updateFound", null)?.let(::decode)?.takeIf { newer(it.version, installed) }?.let { available = it }
            return
        }
        check()
    }

    fun check() {
        if (state == State.Checking || state == State.Downloading) return
        state = State.Checking
        io.execute {
            val prefs = app.getSharedPreferences("dungaw", Context.MODE_PRIVATE)
            val found = runCatching { latest() }
            prefs.edit().putLong("updateCheck", System.currentTimeMillis()).apply()
            found.onSuccess { r ->
                val offer = r?.takeIf { newer(it.version, installed) }
                prefs.edit().putString("updateFound", offer?.let(::encode)).apply()
                log(if (offer != null) "Found ${offer.version} (this is $installed)" else "Up to date ($installed)")
                main.post {
                    available = offer
                    state = State.Idle
                }
            }.onFailure { e ->
                log("Couldn’t check: ${e.message}")
                main.post { state = State.Idle }
            }
        }
    }

    /** Downloads the new APK and hands it to Android's installer, which asks before installing. */
    fun install(activity: Activity) {
        val r = available ?: return
        if (state == State.Downloading) return
        state = State.Downloading
        progress = 0f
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
                    log("Couldn’t download ${r.version}: ${ok.exceptionOrNull()?.message}")
                    apk.delete()
                    state = State.Failed
                    return@post
                }
                log("Downloaded ${r.version}, opening the installer")
                state = State.Idle
                val uri = FileProvider.getUriForFile(activity, "${activity.packageName}.files", apk)
                val install = Intent(Intent.ACTION_VIEW)
                    .setDataAndType(uri, "application/vnd.android.package-archive")
                    .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                runCatching { activity.startActivity(install) }.onFailure { state = State.Failed }
            }
        }
    }

    private fun fetch(r: Release, to: File) {
        val conn = URL(r.apk).openConnection() as HttpURLConnection
        conn.setRequestProperty("User-Agent", "Dungaw-Android")
        conn.connectTimeout = 15_000
        conn.readTimeout = 30_000
        try {
            if (conn.responseCode != 200) throw IllegalStateException("HTTP ${conn.responseCode}")
            val total = conn.contentLengthLong.takeIf { it > 0 } ?: r.size
            val tmp = File(to.parentFile, to.name + ".part")
            conn.inputStream.use { input ->
                tmp.outputStream().use { out ->
                    val buf = ByteArray(64 * 1024)
                    var done = 0L
                    while (true) {
                        val n = input.read(buf)
                        if (n < 0) break
                        out.write(buf, 0, n)
                        done += n
                        if (total > 0) {
                            val p = done.toFloat() / total
                            main.post { progress = p }
                        }
                    }
                }
            }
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
                    val r = Release(version, a.getString("browser_download_url"), a.optLong("size"))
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

    private fun encode(r: Release) = "${r.version}\n${r.apk}\n${r.size}"
    private fun decode(s: String): Release? = s.split('\n').takeIf { it.size == 3 }?.let { Release(it[0], it[1], it[2].toLongOrNull() ?: 0) }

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
