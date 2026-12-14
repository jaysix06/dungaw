package app.dungaw.browser.downloads

import android.Manifest
import android.app.Activity
import android.content.ActivityNotFoundException
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.provider.MediaStore
import android.util.Base64
import android.webkit.MimeTypeMap
import android.webkit.URLUtil
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import app.dungaw.browser.Files
import app.dungaw.browser.WebHost
import app.dungaw.browser.Web
import java.io.FileOutputStream
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLDecoder
import java.util.concurrent.Executors
import org.json.JSONArray
import org.json.JSONObject

enum class DownloadState { Running, Paused, Done, Failed }

/** One file being saved, or saved, to the phone's Downloads folder. */
class Download(
    val id: Long,
    val url: String,
    name: String,
    val mime: String,
    val referer: String?,
    val userAgent: String?,
    val private: Boolean,
    val started: Long,
) {
    var name by mutableStateOf(name)
    var state by mutableStateOf(DownloadState.Running)
    var total by mutableLongStateOf(-1L)
    var received by mutableLongStateOf(0L)
    /** Bytes a second, while running. */
    var speed by mutableLongStateOf(0L)

    /** Where the file is in the Downloads folder (a MediaStore entry), once begun. */
    @Volatile var uri: Uri? = null
    /** What the server said identifies this version of the file, to resume only the same one. */
    @Volatile var validator: String? = null
    @Volatile var stop = false
    @Volatile var discard = false
    /** Which start this is, so a paused worker that hasn't noticed yet never writes over a resumed one. */
    @Volatile var run = 0

    val host: String get() = runCatching { Uri.parse(url).host?.removePrefix("www.") }.getOrNull().orEmpty()
}

/**
 * Dungaw's own downloads: one connection each, resumed where they stopped when the server
 * allows it, written straight into the phone's Downloads folder (so no storage permission is
 * needed), and kept going by a foreground service while the app is in the background.
 */
object Downloads {
    val items = mutableStateListOf<Download>()

    /** A line to show in the app: a download started, finished, or couldn't be done. */
    var notice by mutableStateOf<String?>(null)

    private lateinit var app: Context
    private lateinit var files: Files
    private val main = Handler(Looper.getMainLooper())
    private val pool = Executors.newCachedThreadPool { Thread(it, "dungaw-download").apply { isDaemon = true } }
    private var nextId = 1L

    val running: List<Download> get() = items.filter { it.state == DownloadState.Running }

    fun init(context: Context, files: Files) {
        if (::app.isInitialized) return
        app = context.applicationContext
        this.files = files
        load()
    }

    /** A page asked to download [url]. */
    fun fromPage(activity: Activity, url: String, userAgent: String?, disposition: String?, mime: String?, length: Long, referer: String?, private: Boolean) {
        if (url.startsWith("blob:")) {
            notice = "Dungaw can’t save files a page makes itself yet."
            return
        }
        askForNotificationsOnce(activity)
        val type = cleanMime(mime, url)
        val name = URLUtil.guessFileName(url, disposition, type).ifBlank { "download" }
        val d = Download(nextId++, url, name, type, referer, userAgent, private, System.currentTimeMillis())
        if (length > 0) d.total = length
        items.add(0, d)
        notice = "Downloading ${d.name}"
        start(d)
    }

    /** Saves an image or link the long-press menu was opened on. */
    fun fromLink(activity: Activity, url: String, referer: String?, private: Boolean) =
        fromPage(activity, url, null, null, null, -1, referer, private)

    fun pause(d: Download) {
        if (d.state != DownloadState.Running) return
        d.stop = true
        d.state = DownloadState.Paused
        d.speed = 0
        changed()
    }

    fun resume(d: Download) {
        if (d.state == DownloadState.Running || d.state == DownloadState.Done) return
        if (d.state == DownloadState.Failed && d.uri == null) d.received = 0
        start(d)
    }

    /** Stops [d] if it's running and takes it off the list. A finished file stays in Downloads. */
    fun remove(d: Download) {
        val unfinished = d.state != DownloadState.Done
        d.stop = true
        d.discard = unfinished
        items.remove(d)
        if (unfinished) d.uri?.let { uri -> pool.execute { runCatching { app.contentResolver.delete(uri, null, null) } } }
        changed()
    }

    /** Opens a finished file in the app that handles it; false if none does. */
    fun open(context: Context, d: Download): Boolean {
        val uri = d.uri ?: return false
        val view = Intent(Intent.ACTION_VIEW).setDataAndType(uri, d.mime).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        return try {
            context.startActivity(view)
            true
        } catch (_: ActivityNotFoundException) {
            false
        }
    }

    private fun start(d: Download) {
        d.stop = false
        d.state = DownloadState.Running
        changed()
        val gen = ++d.run
        pool.execute { run(d, gen) }
    }

    private fun run(d: Download, gen: Int) {
        try {
            if (d.url.startsWith("data:")) saveData(d) else fetch(d, gen)
            if (d.stop || d.run != gen) return
            finish(d)
        } catch (e: Throwable) {
            if (d.stop || d.run != gen) return
            main.post {
                if (d.state == DownloadState.Running) {
                    d.state = DownloadState.Failed
                    d.speed = 0
                    changed()
                }
            }
        }
    }

    private fun fetch(d: Download, gen: Int) {
        val from = if (d.uri != null) d.received else 0L
        val conn = URL(d.url).openConnection() as HttpURLConnection
        try {
            conn.instanceFollowRedirects = true
            conn.connectTimeout = 15_000
            conn.readTimeout = 30_000
            d.userAgent?.let { conn.setRequestProperty("User-Agent", it) }
            if (!d.private) d.referer?.takeIf { it.startsWith("http") }?.let { conn.setRequestProperty("Referer", it) }
            Web.cookiesFor(d.private, d.url)?.let { conn.setRequestProperty("Cookie", it) }
            conn.setRequestProperty("Accept-Encoding", "identity")
            if (from > 0) {
                conn.setRequestProperty("Range", "bytes=$from-")
                d.validator?.let { conn.setRequestProperty("If-Range", it) }
            }
            val code = conn.responseCode
            if (code !in 200..299) throw IOException("HTTP $code")
            val resumed = code == 206 && from > 0
            val length = conn.contentLengthLong
            val total = when {
                length < 0 -> -1L
                resumed -> from + length
                else -> length
            }
            d.validator = conn.getHeaderField("ETag")?.takeIf { !it.startsWith("W/") } ?: conn.getHeaderField("Last-Modified")
            val uri = d.uri ?: create(d)
            main.post {
                d.total = total
                if (!resumed) d.received = 0
            }
            app.contentResolver.openFileDescriptor(uri, "rw")!!.use { pfd ->
                FileOutputStream(pfd.fileDescriptor).use { out ->
                    val channel = out.channel
                    if (resumed) channel.position(from) else channel.truncate(0)
                    conn.inputStream.use { input -> copy(d, gen, input, out, if (resumed) from else 0L) }
                }
            }
        } finally {
            conn.disconnect()
        }
    }

    private fun copy(d: Download, gen: Int, input: java.io.InputStream, out: FileOutputStream, startAt: Long) {
        val buffer = ByteArray(64 * 1024)
        var bytes = startAt
        var lastPost = 0L
        var speedAt = SystemClock.elapsedRealtime()
        var speedBytes = bytes
        while (!d.stop && d.run == gen) {
            val n = input.read(buffer)
            if (n < 0) break
            out.write(buffer, 0, n)
            bytes += n
            val now = SystemClock.elapsedRealtime()
            if (now - lastPost >= 200) {
                lastPost = now
                val b = bytes
                val speed = if (now - speedAt >= 1000) {
                    val s = (b - speedBytes) * 1000 / (now - speedAt)
                    speedAt = now
                    speedBytes = b
                    s
                } else {
                    -1L
                }
                main.post {
                    d.received = b
                    if (speed >= 0) d.speed = speed
                    DownloadService.refresh(app)
                }
            }
        }
        val b = bytes
        main.post { d.received = b }
    }

    private fun saveData(d: Download) {
        val body = d.url.substringAfter(',', "")
        val meta = d.url.substringBefore(',')
        val bytes = if (meta.endsWith(";base64")) Base64.decode(body, Base64.DEFAULT) else URLDecoder.decode(body, "UTF-8").toByteArray()
        val uri = d.uri ?: create(d)
        app.contentResolver.openOutputStream(uri, "wt")!!.use { it.write(bytes) }
        main.post {
            d.total = bytes.size.toLong()
            d.received = bytes.size.toLong()
        }
    }

    /** A new, still hidden, file in Downloads; Android gives it a free name if this one's taken. */
    private fun create(d: Download): Uri {
        val values = ContentValues().apply {
            put(MediaStore.MediaColumns.DISPLAY_NAME, d.name)
            put(MediaStore.MediaColumns.MIME_TYPE, d.mime)
            put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS)
            put(MediaStore.MediaColumns.IS_PENDING, 1)
        }
        val uri = app.contentResolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values) ?: throw IOException("No room in Downloads")
        d.uri = uri
        app.contentResolver.query(uri, arrayOf(MediaStore.MediaColumns.DISPLAY_NAME), null, null, null)?.use {
            if (it.moveToFirst()) {
                val given = it.getString(0)
                if (!given.isNullOrBlank()) main.post { d.name = given }
            }
        }
        main.post { save() }
        return uri
    }

    private fun finish(d: Download) {
        d.uri?.let { uri ->
            val values = ContentValues().apply { put(MediaStore.MediaColumns.IS_PENDING, 0) }
            runCatching { app.contentResolver.update(uri, values, null, null) }
        }
        main.post {
            if (d.discard) return@post
            d.state = DownloadState.Done
            d.speed = 0
            if (d.total < 0) d.total = d.received
            notice = "Downloaded ${d.name}"
            DownloadService.finished(app, d)
            changed()
        }
    }

    private fun changed() {
        save()
        DownloadService.refresh(app)
    }

    private fun askForNotificationsOnce(activity: Activity) {
        if (Build.VERSION.SDK_INT < 33) return
        if (ContextCompat.checkSelfPermission(activity, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED) return
        val prefs = activity.getSharedPreferences("dungaw", Context.MODE_PRIVATE)
        if (prefs.getBoolean("askedNotifications", false)) return
        prefs.edit().putBoolean("askedNotifications", true).apply()
        (activity as? WebHost)?.askAndroid(arrayOf(Manifest.permission.POST_NOTIFICATIONS)) {}
    }

    private fun cleanMime(mime: String?, url: String): String {
        val m = mime?.substringBefore(';')?.trim()?.lowercase()
        if (!m.isNullOrEmpty() && m != "application/octet-stream" && m != "binary/octet-stream") return m
        val ext = MimeTypeMap.getFileExtensionFromUrl(url)
        return MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext) ?: m.takeUnless { it.isNullOrEmpty() } ?: "application/octet-stream"
    }

    // The list is kept between launches; private tabs' downloads aren't listed after Dungaw closes.

    private fun save() {
        val a = JSONArray()
        items.filter { !it.private }.forEach { d ->
            a.put(
                JSONObject()
                    .put("id", d.id).put("url", d.url).put("name", d.name).put("mime", d.mime)
                    .put("referer", d.referer).put("agent", d.userAgent).put("started", d.started)
                    .put("state", d.state.name).put("total", d.total).put("received", d.received)
                    .put("uri", d.uri?.toString()).put("validator", d.validator),
            )
        }
        files.write("downloads.json", a.toString())
    }

    private fun load() {
        runCatching {
            val a = JSONArray(files.read("downloads.json") ?: return)
            for (i in 0 until a.length()) {
                val o = a.getJSONObject(i)
                val d = Download(
                    o.getLong("id"), o.getString("url"), o.getString("name"), o.getString("mime"),
                    o.optString("referer").ifEmpty { null }, o.optString("agent").ifEmpty { null }, false, o.getLong("started"),
                )
                d.total = o.optLong("total", -1)
                d.received = o.optLong("received")
                d.uri = o.optString("uri").ifEmpty { null }?.let(Uri::parse)
                d.validator = o.optString("validator").ifEmpty { null }
                // One that was running when Dungaw last closed waits to be resumed.
                d.state = when (val s = DownloadState.valueOf(o.getString("state"))) {
                    DownloadState.Running -> DownloadState.Paused
                    else -> s
                }
                items.add(d)
            }
            nextId = (items.maxOfOrNull { it.id } ?: 0L) + 1
        }
    }
}

/** "4.2 MB", "820 KB": sizes as people read them. */
fun sizeLabel(bytes: Long): String = when {
    bytes < 0 -> ""
    bytes < 1000 -> "$bytes B"
    bytes < 1_000_000 -> "${(bytes / 1000.0).let { if (it < 10) "%.1f".format(it) else "%.0f".format(it) }} KB"
    bytes < 1_000_000_000 -> "${(bytes / 1_000_000.0).let { if (it < 10) "%.1f".format(it) else "%.0f".format(it) }} MB"
    else -> "%.2f GB".format(bytes / 1_000_000_000.0)
}
