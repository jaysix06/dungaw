package app.dungaw.browser.shield

import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.CodingErrorAction

/**
 * $removeparam: takes tracking parameters (utm_source, fbclid, ...) out of a
 * page's address before it is loaded, so the site never sees them and they
 * stay out of history and the address bar.
 *
 * Only the address of a page itself is cleaned, not the requests it makes:
 * those rules are skipped by the parser. A parameter is named exactly, or
 * matched as "name=value" by a /regex/; an empty $removeparam takes them all.
 * @@ exceptions keep a parameter (or, empty, every one) on the pages they match.
 */
class QueryCleaner private constructor(
    private val rules: List<Pair<NetworkRule, TimedRegex?>>,
    private val exceptions: List<NetworkRule>,
) {
    val count: Int get() = rules.size

    /**
     * The address without the parameters the rules take out, or null when
     * none of them is there.
     */
    fun clean(url: String): String? {
        if (rules.isEmpty() || !Domains.isWeb(url)) return null
        val q = url.indexOf('?')
        if (q < 0) return null
        val hash = url.indexOf('#', q)
        val end = if (hash < 0) url.length else hash
        if (end == q + 1) return null

        val request = Request.create(url, url, ResourceType.Document)
        val applicable = rules.filterTo(ArrayList()) { it.first.appliesTo(request) }
        if (applicable.isEmpty()) return null

        for (exception in exceptions) {
            if (!exception.appliesTo(request)) continue
            if (exception.removeParam!!.isEmpty()) return null
            applicable.removeAll { it.first.removeParam == exception.removeParam }
        }
        if (applicable.isEmpty()) return null

        val parts = url.substring(q + 1, end).split('&')
        val kept = parts.filter { p -> p.isNotEmpty() && applicable.none { removes(it.first, it.second, p) } }
        if (kept.size == parts.count { it.isNotEmpty() }) return null
        return url.substring(0, q) + (if (kept.isNotEmpty()) "?" + kept.joinToString("&") else "") +
            (if (hash < 0) "" else url.substring(hash))
    }

    class Builder {
        private val rules = ArrayList<Pair<NetworkRule, TimedRegex?>>()
        private val exceptions = ArrayList<NetworkRule>()

        /** False when the rule's /regex/ doesn't compile. */
        fun add(rule: NetworkRule): Boolean {
            if (rule.isException) { exceptions.add(rule); return true }
            var pattern: TimedRegex? = null
            val param = rule.removeParam!!
            if (param.length > 2 && param[0] == '/' && param.lastIndexOf('/') > 0) {
                val close = param.lastIndexOf('/')
                val flags = param.substring(close + 1)
                pattern = TimedRegex.compile(param.substring(1, close), ignoreCase = 'i' in flags, timeoutMillis = 50)
                    ?: return false
            }
            rules.add(rule to pattern)
            return true
        }

        fun build() = QueryCleaner(rules, exceptions)
    }

    private companion object {
        fun removes(rule: NetworkRule, pattern: TimedRegex?, part: String): Boolean {
            val param = rule.removeParam!!
            if (param.isEmpty()) return true
            val decoded = decode(part)
            if (pattern != null) {
                return try {
                    pattern.containsMatchIn(decoded)
                } catch (e: TimedRegex.Timeout) {
                    false
                } catch (e: StackOverflowError) {
                    false
                }
            }
            val eq = decoded.indexOf('=')
            return (if (eq < 0) decoded else decoded.substring(0, eq)) == param
        }

        /** part with + as a space and its %XX escapes decoded; an escape that isn't UTF-8 is kept. */
        fun decode(part: String): String = unescape(part.replace('+', ' '))

        /** As .NET's Uri.UnescapeDataString: valid UTF-8 escapes decoded, the rest left as they are. */
        fun unescape(s: String): String {
            if (s.indexOf('%') < 0) return s
            val sb = StringBuilder(s.length)
            var i = 0
            while (i < s.length) {
                if (s[i] != '%' || !isEscape(s, i)) { sb.append(s[i++]); continue }
                val start = i
                val bytes = java.io.ByteArrayOutputStream()
                while (i < s.length && s[i] == '%' && isEscape(s, i)) {
                    bytes.write(s.substring(i + 1, i + 3).toInt(16))
                    i += 3
                }
                val decoder = Charsets.UTF_8.newDecoder()
                    .onMalformedInput(CodingErrorAction.REPORT)
                    .onUnmappableCharacter(CodingErrorAction.REPORT)
                try {
                    sb.append(decoder.decode(ByteBuffer.wrap(bytes.toByteArray())))
                } catch (e: CharacterCodingException) {
                    sb.append(s, start, i)
                }
            }
            return sb.toString()
        }

        fun isEscape(s: String, i: Int) = i + 2 < s.length && isHex(s[i + 1]) && isHex(s[i + 2])

        fun isHex(c: Char) = c in '0'..'9' || c in 'a'..'f' || c in 'A'..'F'
    }
}
