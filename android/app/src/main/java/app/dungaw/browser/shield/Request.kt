package app.dungaw.browser.shield

import java.util.Locale

/**
 * What kind of thing a page is loading. The app maps the WebView's requests
 * onto these; filter-list options ($script, $image, ...) name them. Flags: a
 * rule's types are several of these joined with [or].
 */
@JvmInline
value class ResourceType(val bits: Int) {
    infix fun or(other: ResourceType) = ResourceType(bits or other.bits)
    infix fun and(other: ResourceType) = ResourceType(bits and other.bits)
    operator fun not() = ResourceType(bits.inv())
    /** Whether any of other's kinds are among these. */
    fun overlaps(other: ResourceType) = (bits and other.bits) != 0

    companion object {
        val None = ResourceType(0)
        val Document = ResourceType(1 shl 0)
        val Subdocument = ResourceType(1 shl 1)
        val Stylesheet = ResourceType(1 shl 2)
        val Script = ResourceType(1 shl 3)
        val Image = ResourceType(1 shl 4)
        val Font = ResourceType(1 shl 5)
        val Media = ResourceType(1 shl 6)
        val XmlHttpRequest = ResourceType(1 shl 7)
        val WebSocket = ResourceType(1 shl 8)
        val Ping = ResourceType(1 shl 9)
        val Object = ResourceType(1 shl 10)
        val Other = ResourceType(1 shl 11)

        /** What a rule with no type option applies to: everything but the page itself. */
        val AllSubresources = ResourceType(
            Subdocument.bits or Stylesheet.bits or Script.bits or Image.bits or Font.bits or Media.bits or
                XmlHttpRequest.bits or WebSocket.bits or Ping.bits or Object.bits or Other.bits
        )
    }
}

/**
 * One request, prepared once for matching against every rule: the URL in lower
 * case, where its host sits in it, and how it relates to the page making it.
 */
class Request private constructor(
    val url: String,
    val hostStart: Int,
    val hostEnd: Int,
    val pageHost: String,
    val type: ResourceType,
) {
    val host: String = url.substring(hostStart, hostEnd)
    val thirdParty: Boolean = Domains.isThirdParty(host, pageHost)
    /** The host is an IP address, which has no parent domains to look rules up by. */
    internal val hostIsIp: Boolean = Domains.isIpAddress(host)

    companion object {
        /** pageUrl is the address of the tab's page; null or empty for the page itself. */
        @JvmStatic
        fun create(url: String, pageUrl: String?, type: ResourceType): Request {
            val lower = url.lowercase(Locale.ROOT)
            val (start, end) = hostRange(lower)
            return Request(lower, start, end, pageHostOf(pageUrl), type)
        }

        /**
         * The page's host in lower case. Only the host is lowered (hostRange finds it
         * the same in any case), not the whole address, for every request the page makes.
         */
        private fun pageHostOf(pageUrl: String?): String {
            if (pageUrl.isNullOrEmpty()) return ""
            val (start, end) = hostRange(pageUrl)
            return pageUrl.substring(start, end).lowercase(Locale.ROOT)
        }

        /**
         * Where the host is in a lower-case URL: after "scheme://" and any "user@",
         * up to the port, path, query or fragment.
         */
        internal fun hostRange(url: String): Pair<Int, Int> {
            val scheme = url.indexOf("://")
            if (scheme < 0) return 0 to 0
            var start = scheme + 3
            var end = start
            while (end < url.length && url[end] != '/' && url[end] != '?' && url[end] != '#') end++
            var at = -1
            for (i in end - 1 downTo start) if (url[i] == '@') { at = i; break }
            if (at >= 0) start = at + 1
            var hostEnd = start
            if (hostEnd < end && url[hostEnd] == '[') {
                var close = -1
                for (i in hostEnd until end) if (url[i] == ']') { close = i; break }
                hostEnd = if (close < 0) end else close + 1
            } else {
                while (hostEnd < end && url[hostEnd] != ':') hostEnd++
            }
            return start to hostEnd
        }
    }
}
