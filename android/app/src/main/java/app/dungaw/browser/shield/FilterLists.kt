package app.dungaw.browser.shield

import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URI
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.security.MessageDigest
import java.util.Locale
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

data class FilterListInfo(
    val id: String, val name: String, val url: String, val onByDefault: Boolean,
    /** A second file kept as part of this list. */
    val alsoUrl: String? = null,
    /** How old the copy on disk may get before it's downloaded again, in hours. */
    val refreshAfterHours: Int = 24,
)

/**
 * The filter lists the blocker can use, and the copies of them kept on disk.
 *
 * Lists are downloaded, never bundled: they are other people's work under their
 * own licences (EasyList is GPLv3 / CC BY-SA, uBlock's lists GPLv3), and a copy a
 * day old is better than one from the day the app was built. A downloaded list
 * is refreshed once a day (uBlock's main one more often), in the background; until the first download
 * finishes, a short built-in list of the largest ad and tracker hosts is used.
 *
 * Everything here blocks: call it off the main thread.
 */
class FilterLists(private val folder: File, private val userAgent: String = "Dungaw") {
    init {
        folder.mkdirs()
    }

    private fun pathOf(list: FilterListInfo) = File(folder, list.id + ".txt")

    /** The copy on disk, or null when it was never downloaded. */
    fun cached(list: FilterListInfo): String? {
        val path = pathOf(list)
        return try {
            if (path.isFile) path.readText(Charsets.UTF_8) else null
        } catch (e: IOException) {
            null
        }
    }

    /** When the copy on disk was written, in milliseconds since 1970; null when there is none. */
    fun lastUpdated(list: FilterListInfo): Long? {
        val path = pathOf(list)
        return if (path.isFile) path.lastModified() else null
    }

    fun needsRefresh(list: FilterListInfo, nowMillis: Long = System.currentTimeMillis()): Boolean {
        val updated = lastUpdated(list) ?: return true
        return nowMillis - updated > list.refreshAfterHours * HourMillis || !resolved(list)
    }

    private fun resolved(list: FilterListInfo): Boolean = try {
        pathOf(list).bufferedReader(Charsets.UTF_8).use { it.readLine() } == ResolvedMark
    } catch (e: IOException) {
        false
    }

    /**
     * Downloads a list and replaces the copy on disk. Returns false and keeps the
     * old copy when the download fails or doesn't look like a filter list.
     */
    fun download(list: FilterListInfo): Boolean {
        return try {
            val source = URI(list.url)
            var text = fetch(source) ?: return false
            if (!looksLikeFilterList(text)) return false
            // uBlock's lists are mostly "!#include" lines now: their filters are in the files they name.
            val part = { uri: URI ->
                try {
                    fetch(uri)?.takeIf { looksLikeFilterList(it) }
                } catch (e: IOException) {
                    null
                }
            }
            text = preprocess(text, source, part)
            val also = list.alsoUrl?.let { URI(it) }
            val more = also?.let(part)
            if (also != null && more != null) text += "\n" + preprocess(more, also, part)
            text = ResolvedMark + "\n" + text
            writeAtomic(pathOf(list), text)
            true
        } catch (e: IOException) {
            false
        } catch (e: IllegalArgumentException) {
            false
        } catch (e: java.net.URISyntaxException) {
            false
        }
    }

    /**
     * Downloads the lists that are due (all of them, with force), a few at a
     * time. True when any was replaced: build the rules again then (build).
     */
    fun refresh(lists: List<FilterListInfo>, force: Boolean = false, nowMillis: Long = System.currentTimeMillis()): Boolean {
        val due = lists.filter { force || needsRefresh(it, nowMillis) }
        if (due.isEmpty()) return false
        val pool = Executors.newFixedThreadPool(minOf(due.size, 4))
        try {
            val results = due.map { list -> pool.submit<Boolean> { download(list) } }
            return results.map { it.get() }.any { it }
        } finally {
            pool.shutdown()
            pool.awaitTermination(1, TimeUnit.MINUTES)
        }
    }

    /** The rules from the copies on disk of lists, or from the built-in list when none is there yet. */
    fun build(lists: List<FilterListInfo>): FilterSet {
        val texts = lists.mapNotNull { cached(it) }.toMutableList()
        if (texts.isEmpty()) texts.add(BuiltinFilters.Text)
        return FilterSet.fromLists(texts)
    }

    /** The body of a GET, as text; null for an answer other than 200. */
    private fun fetch(uri: URI): String? {
        val connection = uri.toURL().openConnection() as HttpURLConnection
        try {
            connection.connectTimeout = TimeoutMillis
            connection.readTimeout = TimeoutMillis
            connection.instanceFollowRedirects = true
            connection.setRequestProperty("User-Agent", userAgent)
            if (connection.responseCode != HttpURLConnection.HTTP_OK) return null
            val charset = charsetOf(connection.contentType) ?: Charsets.UTF_8
            return connection.inputStream.use { it.readBytes().toString(charset) }
        } finally {
            connection.disconnect()
        }
    }

    companion object {
        @JvmField
        val Known: List<FilterListInfo> = listOf(
            FilterListInfo("easylist", "EasyList", "https://easylist.to/easylist/easylist.txt", true),
            FilterListInfo("easyprivacy", "EasyPrivacy", "https://easylist.to/easylist/easyprivacy.txt", true),
            // With uBlock's quick fixes, which answer what sites change from one day to the
            // next (YouTube's ad-blocker wall above all) and ask to be fetched every 8
            // hours. Part of this list, not one of its own, so a hand-picked set has them too.
            FilterListInfo(
                "ublock", "uBlock filters", "https://ublockorigin.github.io/uAssets/filters/filters.txt", true,
                alsoUrl = "https://ublockorigin.github.io/uAssets/filters/quick-fixes.txt", refreshAfterHours = 8,
            ),
            FilterListInfo("ublock-privacy", "uBlock filters – Privacy", "https://ublockorigin.github.io/uAssets/filters/privacy.txt", true),
            FilterListInfo(
                "peter-lowe", "Peter Lowe's ad and tracking server list",
                "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=0&mimetype=plaintext", true,
            ),
            FilterListInfo("ublock-annoyances", "uBlock filters – Annoyances", "https://ublockorigin.github.io/uAssets/filters/annoyances.txt", false),
            FilterListInfo("easylist-cookie", "EasyList Cookie List", "https://secure.fanboy.co.nz/fanboy-cookiemonster.txt", false),
        )

        private const val HourMillis: Long = 60L * 60 * 1000

        private const val TimeoutMillis = 30_000

        /** A list added in Settings by its address. */
        @JvmStatic
        fun custom(url: String): FilterListInfo {
            val digest = MessageDigest.getInstance("SHA-256").digest(url.toByteArray(Charsets.UTF_8))
            val hash = digest.joinToString("") { "%02x".format(Locale.ROOT, it) }.substring(0, 12)
            return FilterListInfo("custom-$hash", url, url, true)
        }

        /**
         * The lists that are on: the known ones that enabledIds names (each one's
         * default when it is null), then the custom ones.
         */
        @JvmStatic
        fun enabled(enabledIds: List<String>?, customUrls: List<String> = emptyList()): List<FilterListInfo> =
            Known.filter { enabledIds?.contains(it.id) ?: it.onByDefault } + customUrls.map { custom(it) }

        /**
         * The first line of a list saved with its includes and conditions read
         * (preprocess) and its second file added: one saved before that is
         * downloaded again at once.
         */
        const val ResolvedMark = "! Dungaw: includes, conditions and quick fixes read"

        /**
         * The list as uBlock Origin on a Chromium browser reads it: each "!#include
         * file" replaced by that file (from the same place as the list, three deep
         * at most), and "!#if condition" ... "!#else" ... "!#endif" blocks kept or
         * dropped by their condition (FilterConditions).
         */
        @JvmStatic
        fun preprocess(text: String, source: URI, fetch: (URI) -> String?, depth: Int = 0): String {
            val output = StringBuilder(text.length)
            // One entry per open !#if: whether its lines are kept, and whether the block around it is.
            val open = ArrayDeque<Pair<Boolean, Boolean>>()
            var keeping = true
            for (raw in text.split('\n')) {
                val line = raw.trimEnd('\r')
                if (line.startsWith("!#if ")) {
                    val outer = keeping
                    keeping = outer && FilterConditions.holds(line.substring(5))
                    open.addLast(keeping to outer)
                    continue
                }
                if (line.startsWith("!#else") && open.isNotEmpty()) {
                    val (keep, outer) = open.removeLast()
                    keeping = outer && !keep
                    open.addLast(keeping to outer)
                    continue
                }
                if (line.startsWith("!#endif")) {
                    if (open.isNotEmpty()) keeping = open.removeLast().second
                    continue
                }
                if (!keeping) continue
                if (line.startsWith("!#include ")) {
                    val name = line.substring(10).trim()
                    // Only beside the list itself: a file of the same site and folder, not anywhere.
                    val part = resolve(source, name)
                    if (depth < 3 && part != null && part.scheme == source.scheme && part.host == source.host) {
                        val included = fetch(part)
                        if (included != null) output.append(preprocess(included, part, fetch, depth + 1)).append('\n')
                    }
                    continue
                }
                output.append(line).append('\n')
            }
            return output.toString()
        }

        private fun resolve(source: URI, name: String): URI? = try {
            source.resolve(URI(name)).takeIf { it.isAbsolute }
        } catch (e: java.net.URISyntaxException) {
            null
        } catch (e: IllegalArgumentException) {
            null
        }

        /** Guards against saving an error page in place of a list. */
        private fun looksLikeFilterList(text: String): Boolean {
            if (text.length < 64) return false
            val start = text.substring(0, minOf(text.length, 512)).trimStart()
            return !(start.startsWith("<!doctype", ignoreCase = true) || start.startsWith("<html", ignoreCase = true))
        }

        private fun charsetOf(contentType: String?): java.nio.charset.Charset? {
            val name = contentType?.split(';')?.map { it.trim() }
                ?.firstOrNull { it.startsWith("charset=", ignoreCase = true) }
                ?.substring(8)?.trim('"', ' ') ?: return null
            return try {
                java.nio.charset.Charset.forName(name)
            } catch (e: IllegalArgumentException) {
                null
            }
        }

        /** Writes text in full beside path, then puts it in path's place, so a list is never half written. */
        private fun writeAtomic(path: File, text: String) {
            val temp = File(path.parentFile, path.name + ".tmp")
            temp.writeText(text, Charsets.UTF_8)
            try {
                Files.move(temp.toPath(), path.toPath(), StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE)
            } catch (e: java.nio.file.AtomicMoveNotSupportedException) {
                Files.move(temp.toPath(), path.toPath(), StandardCopyOption.REPLACE_EXISTING)
            }
        }
    }
}

/**
 * Used until the real lists have been downloaded once: the hosts behind most
 * ads and tracking on the web.
 */
object BuiltinFilters {
    @JvmField
    val Text = """! Built-in fallback, replaced as soon as the downloaded lists are ready.
||doubleclick.net^
||googlesyndication.com^
||googleadservices.com^
||googletagservices.com^
||google-analytics.com^
||adservice.google.com^
||pagead2.googlesyndication.com^
||amazon-adsystem.com^
||adnxs.com^
||adsrvr.org^
||criteo.com^
||criteo.net^
||taboola.com^
||outbrain.com^
||scorecardresearch.com^
||quantserve.com^
||moatads.com^
||pubmatic.com^
||rubiconproject.com^
||openx.net^
||casalemedia.com^
||3lift.com^
||sharethrough.com^
||teads.tv^
||yieldmo.com^
||bidswitch.net^
||adform.net^
||smartadserver.com^
||media.net^
||hotjar.com^
||mouseflow.com^
||fullstory.com^
||chartbeat.com^
||chartbeat.net^
||connect.facebook.net^${'$'}third-party
||ads-twitter.com^
||ads.linkedin.com^
||bat.bing.com^
||zedo.com^
||popads.net^
||propellerads.com^"""
}
