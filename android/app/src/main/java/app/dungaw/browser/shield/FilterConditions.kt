package app.dungaw.browser.shield

/**
 * uBlock's "!#if" conditions, read as uBlock Origin on Edge would, so lists give
 * their Chromium flavour: a condition of these names, "!", "&&", "||" and
 * brackets. Anything else is no. Used when a list is downloaded (FilterLists)
 * and again when it is read (FilterParser).
 */
object FilterConditions {
    private val TrueTokens = hashSetOf("env_chromium", "env_edge", "ext_ublock", "cap_user_stylesheet")

    private class Malformed : Exception()

    /** Whether the condition after "!#if " is true; a malformed one is false. */
    fun holds(expression: String): Boolean = try {
        val tokens = tokenize(expression)
        val p = intArrayOf(0)
        or(tokens, p)
    } catch (e: Malformed) {
        false
    }

    private fun tokenize(s: String): List<String> {
        val tokens = ArrayList<String>()
        var i = 0
        while (i < s.length) {
            val c = s[i]
            if (c.isWhitespace()) { i++; continue }
            if (c == '(' || c == ')' || c == '!') { tokens.add(c.toString()); i++; continue }
            if (i + 1 < s.length && (s.startsWith("&&", i) || s.startsWith("||", i))) {
                tokens.add(s.substring(i, i + 2)); i += 2; continue
            }
            val start = i
            while (i < s.length && (s[i].isLetterOrDigit() || s[i] == '_')) i++
            if (i == start) throw Malformed()
            tokens.add(s.substring(start, i))
        }
        return tokens
    }

    private fun or(t: List<String>, p: IntArray): Boolean {
        var value = and(t, p)
        while (p[0] < t.size && t[p[0]] == "||") { p[0]++; value = and(t, p) or value }
        return value
    }

    private fun and(t: List<String>, p: IntArray): Boolean {
        var value = unary(t, p)
        while (p[0] < t.size && t[p[0]] == "&&") { p[0]++; value = unary(t, p) and value }
        return value
    }

    private fun unary(t: List<String>, p: IntArray): Boolean {
        if (p[0] >= t.size) throw Malformed()
        val token = t[p[0]++]
        if (token == "!") return !unary(t, p)
        if (token == "(") {
            val value = or(t, p)
            if (p[0] >= t.size || t[p[0]] != ")") throw Malformed()
            p[0]++
            return value
        }
        return token in TrueTokens
    }
}
