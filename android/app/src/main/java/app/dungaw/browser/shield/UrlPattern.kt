package app.dungaw.browser.shield

/**
 * The address part of a network filter, in Adblock Plus / uBlock syntax:
 *   ||host   at the start of the host or of one of its subdomains
 *   |        at the very start (or, at the end, the very end) of the URL
 *   *        anything
 *   ^        a separator: anything but a letter, digit or _ - . %, or the end
 *   /re/     a regular expression
 * Matching is on the lower-case URL, without building a regex for the common case.
 */
class UrlPattern private constructor(
    val left: Anchor,
    val right: Boolean,
    val body: String,
    private val regexSource: String?,
) {
    enum class Anchor { None, Start, Domain }

    private val segments: List<String> =
        if (regexSource == null) body.split('*').filter { it.isNotEmpty() } else emptyList()

    /**
     * Text every URL the regex matches must contain, looked for before the regex
     * is run: most /regex/ rules have no token to file them under, so every
     * request meets them, and looking for a word is far quicker than running one.
     */
    private val regexText: String? = regexSource?.let { requiredText(it) }

    @Volatile private var regex: TimedRegex? = null
    @Volatile private var regexFailed = false

    val isRegex: Boolean get() = regexSource != null

    fun matches(request: Request): Boolean = matches(request.url, request.hostStart, request.hostEnd)

    fun matches(url: String, hostStart: Int, hostEnd: Int): Boolean {
        if (regexSource != null) return matchesRegex(url)
        if (segments.isEmpty()) return true

        return when (left) {
            Anchor.Start -> matchFrom(url, 0)
            Anchor.Domain -> {
                if (hostEnd <= hostStart) return false
                if (matchFrom(url, hostStart)) return true
                for (i in hostStart + 1 until hostEnd)
                    if (url[i - 1] == '.' && matchFrom(url, i)) return true
                false
            }
            Anchor.None -> matchRest(url, 0, 0)
        }
    }

    /** The first segment must start exactly at start. */
    private fun matchFrom(url: String, start: Int): Boolean {
        val end = segmentAt(url, start, segments[0])
        if (end < 0) return false
        if (segments.size == 1) return !right || end == url.length
        return matchRest(url, end, 1)
    }

    /**
     * Segments from index on may start anywhere at or after from. Taking the
     * leftmost match of each is always right for '*'-separated globs.
     */
    private fun matchRest(url: String, fromStart: Int, indexStart: Int): Boolean {
        var from = fromStart
        var index = indexStart
        while (index < segments.size - 1) {
            val end = find(url, from, segments[index])
            if (end < 0) return false
            from = end
            index++
        }
        val last = segments[segments.size - 1]
        if (!right) return find(url, from, last) >= 0
        for (p in maxOf(from, url.length - last.length)..url.length)
            if (segmentAt(url, p, last) == url.length) return true
        return false
    }

    private fun matchesRegex(url: String): Boolean {
        if (regexFailed) return false
        if (regexText != null && !url.contains(regexText)) return false
        val re = regex ?: TimedRegex.compile(regexSource!!, ignoreCase = true, timeoutMillis = 5).also {
            if (it == null) regexFailed = true else regex = it
        } ?: return false
        return try {
            re.containsMatchIn(url)
        } catch (e: TimedRegex.Timeout) {
            false
        } catch (e: StackOverflowError) {
            false
        }
    }

    /**
     * The token this pattern is filed under: a run of letters, digits and %
     * that every URL it matches must contain whole. Null when there is none
     * (the rule is then checked against every request, so this matters).
     */
    fun bestToken(): String? {
        if (regexSource != null) return null
        var best: String? = null
        var bestCommon = true
        var i = 0
        while (i < body.length) {
            if (!isTokenChar(body[i])) { i++; continue }
            val start = i
            while (i < body.length && isTokenChar(body[i])) i++
            val end = i
            val leftBound = if (start > 0) body[start - 1] != '*' else left != Anchor.None
            val rightBound = if (end < body.length) body[end] != '*' else right
            if (!leftBound || !rightBound || end - start < 2) continue
            val token = body.substring(start, end)
            val common = token in CommonTokens
            if (best == null || (bestCommon && !common) || (bestCommon == common && token.length > best.length)) {
                best = token
                bestCommon = common
            }
        }
        return best
    }

    companion object {
        private val CommonTokens = hashSetOf("http", "https", "www", "com", "net", "org", "js", "html", "php")

        /** pattern must already be lower case and have its $options removed. */
        @JvmStatic
        fun parse(pattern: String): UrlPattern {
            if (pattern.length > 2 && pattern[0] == '/' && pattern[pattern.length - 1] == '/')
                return UrlPattern(Anchor.None, false, pattern, pattern.substring(1, pattern.length - 1))

            var left = Anchor.None
            var start = 0
            if (pattern.startsWith("||")) { left = Anchor.Domain; start = 2 }
            else if (pattern.startsWith("|")) { left = Anchor.Start; start = 1 }

            var right = false
            var end = pattern.length
            if (end > start && pattern[end - 1] == '|') { right = true; end-- }

            var body = pattern.substring(start, end)
            // A wildcard at either end undoes the anchor on that side.
            if (body.startsWith("*")) {
                body = body.trimStart('*')
                if (left == Anchor.Start) left = Anchor.None
            }
            if (body.endsWith("*")) {
                body = body.trimEnd('*')
                right = false
            }
            return UrlPattern(left, right, body, null)
        }

        /**
         * The longest run of plain characters (at least 3) that the regex needs
         * wherever it matches: outside any group or [class], with no | at the top
         * level, a character followed by ?, * or {..} left out. Null when it has none,
         * or when it can't be sure (the regex is then always run).
         */
        internal fun requiredText(regex: String): String? {
            var best: String? = null
            val run = StringBuilder()
            fun end() {
                if (run.length >= 3 && (best == null || run.length > best!!.length)) best = run.toString()
                run.setLength(0)
            }
            // c is a plain character in the run, unless what follows makes it optional
            // or repeatable, which ends the run (with c, if it is still required once).
            fun addPlain(c: Char, i: Int) {
                val next = if (i + 1 < regex.length) regex[i + 1] else '\u0000'
                if (next == '?' || next == '*' || next == '{') { end(); return }
                run.append(c)
                if (next == '+') end()
            }
            var depth = 0
            var i = 0
            while (i < regex.length) {
                val c = regex[i]
                if (c == '[') {
                    end()
                    // Skip the class: to its ], past escapes (and a ] straight after [ or [^).
                    var j = i + 1
                    if (j < regex.length && regex[j] == '^') j++
                    if (j < regex.length && regex[j] == ']') j++
                    while (j < regex.length && regex[j] != ']') j += if (regex[j] == '\\') 2 else 1
                    if (j >= regex.length) return null
                    i = j + 1
                    continue
                }
                if (c == '(') { end(); depth++; i++; continue }
                if (c == ')') { end(); if (--depth < 0) return null; i++; continue }
                if (c == '\\') {
                    if (i + 1 >= regex.length) return null
                    val e = regex[++i]
                    // An escaped punctuation mark is itself; \d, \w, \b, \x.. and the like aren't plain text.
                    if (depth == 0 && !isAsciiLetterOrDigit(e)) { addPlain(e, i); i++; continue }
                    end()
                    i++
                    continue
                }
                if (c == '|') {
                    if (depth == 0) return null // either side may match: nothing is required
                    i++
                    continue
                }
                if (depth > 0) { i++; continue }
                if (c == '.' || c == '^' || c == '$' || c == '*' || c == '+' || c == '?' || c == '{' || c == '}') {
                    end(); i++; continue
                }
                addPlain(c, i)
                i++
            }
            end()
            return if (depth == 0) best else null
        }

        private fun isAsciiLetterOrDigit(c: Char) = c in 'a'..'z' || c in 'A'..'Z' || c in '0'..'9'

        /** The end of the match of the first occurrence of segment at or after from; -1 if none. */
        private fun find(url: String, from: Int, segment: String): Int {
            val caret = segment.indexOf('^')
            if (caret < 0) {
                val at = url.indexOf(segment, from)
                return if (at < 0) -1 else at + segment.length
            }
            if (caret == 0) {
                for (p in from..url.length) {
                    val end = segmentAt(url, p, segment)
                    if (end >= 0) return end
                }
                return -1
            }
            val literal = segment.substring(0, caret)
            var pos = from
            while (pos <= url.length) {
                val at = url.indexOf(literal, pos)
                if (at < 0) return -1
                val end = segmentAt(url, at, segment)
                if (end >= 0) return end
                pos = at + 1
            }
            return -1
        }

        /** The end of segment matched at position p; -1 if it doesn't match there. */
        private fun segmentAt(url: String, p: Int, segment: String): Int {
            var i = p
            for (c in segment) {
                if (i >= url.length) {
                    if (c == '^') continue // a separator also matches the end of the URL
                    return -1
                }
                if (c == '^') {
                    if (!isSeparator(url[i])) return -1
                    i++
                } else {
                    if (url[i] != c) return -1
                    i++
                }
            }
            return i
        }

        @JvmStatic
        fun isSeparator(c: Char): Boolean =
            !(c in 'a'..'z' || c in 'A'..'Z' || c in '0'..'9' || c == '_' || c == '-' || c == '.' || c == '%') &&
                c.code < 0x80

        @JvmStatic
        fun isTokenChar(c: Char): Boolean = c in 'a'..'z' || c in '0'..'9' || c == '%'
    }
}
