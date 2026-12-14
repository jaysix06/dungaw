package app.dungaw.browser.shield

import java.util.regex.Pattern
import java.util.regex.PatternSyntaxException

/**
 * A regular expression that gives up after a time, as .NET's Regex with a
 * timeout does (Java's has none): a list's /regex/ that backtracks badly on
 * one URL must not hold up the page. The text is read through a CharSequence
 * that checks the clock every so often; running out of time counts as no match.
 */
internal class TimedRegex private constructor(private val pattern: Pattern, private val timeoutNanos: Long) {
    class Timeout : RuntimeException(null, null, false, false)

    /** Whether the regex finds a match anywhere in text; throws [Timeout] when it takes too long. */
    fun containsMatchIn(text: String): Boolean =
        pattern.matcher(Deadline(text, System.nanoTime() + timeoutNanos)).find()

    private class Deadline(private val text: CharSequence, private val deadline: Long) : CharSequence {
        private var reads = 0
        override val length get() = text.length
        override fun get(index: Int): Char {
            if (++reads and 0x3FF == 0 && System.nanoTime() > deadline) throw Timeout()
            return text[index]
        }
        override fun subSequence(startIndex: Int, endIndex: Int): CharSequence =
            Deadline(text.subSequence(startIndex, endIndex), deadline)
        override fun toString() = text.toString()
    }

    companion object {
        /** The regex, or null when it doesn't compile. */
        fun compile(source: String, ignoreCase: Boolean, timeoutMillis: Long): TimedRegex? = try {
            val flags = if (ignoreCase) Pattern.CASE_INSENSITIVE or Pattern.UNICODE_CASE else 0
            TimedRegex(Pattern.compile(source, flags), timeoutMillis * 1_000_000)
        } catch (e: PatternSyntaxException) {
            null
        } catch (e: IllegalArgumentException) {
            null
        }
    }
}
