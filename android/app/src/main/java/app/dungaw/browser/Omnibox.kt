package app.dungaw.browser

import app.dungaw.browser.shield.Domains
import app.dungaw.browser.shield.Request
import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.CodingErrorAction
import java.util.Locale

data class SearchEngine(val id: String, val name: String, val template: String) {
    fun urlFor(words: String): String = template.replace("%s", Omnibox.escapeDataString(words))
}

/** The one field's decision: is what was typed an address, or words to search for? */
object Omnibox {
    @JvmField
    val Engines: List<SearchEngine> = listOf(
        SearchEngine("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q=%s"),
        SearchEngine("google", "Google", "https://www.google.com/search?q=%s"),
        SearchEngine("bing", "Bing", "https://www.bing.com/search?q=%s"),
        SearchEngine("startpage", "Startpage", "https://www.startpage.com/do/search?q=%s"),
        SearchEngine("brave", "Brave Search", "https://search.brave.com/search?q=%s"),
        SearchEngine("ecosia", "Ecosia", "https://www.ecosia.org/search?q=%s"),
        SearchEngine("kagi", "Kagi", "https://kagi.com/search?q=%s"),
    )

    @JvmStatic
    fun engineById(id: String?): SearchEngine = Engines.firstOrNull { it.id == id } ?: Engines[0]

    private val PassThroughSchemes =
        listOf("http:", "https:", "file:", "about:", "view-source:", "data:", "mailto:", "edge:", "blob:")

    /**
     * File extensions that look like two-letter country domains ("readme.md",
     * "app.js"); typed alone, they are more likely a search.
     */
    private val NotTopLevelDomains =
        hashSetOf("js", "py", "rb", "cs", "ts", "md", "gz", "db", "pl", "sh", "rs", "go", "kt")

    private val HostName = Regex(
        """^(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+(?:[a-z]{2,63}|xn--[a-z0-9-]{2,59})$""",
        RegexOption.IGNORE_CASE,
    )

    /** The URL to open for what was typed; null when it's empty. */
    @JvmStatic
    fun resolve(input: String, engine: SearchEngine): String? {
        val text = input.trim()
        if (text.isEmpty()) return null
        return asAddress(text) ?: engine.urlFor(text)
    }

    /** The URL text stands for when it's an address, else null. */
    @JvmStatic
    fun asAddress(text: String): String? {
        // A full web address with spaces in it is one the field showed decoded
        // (or one pasted that way): it's still that address.
        if (Domains.isWeb(text)) return text.replace(" ", "%20")
        if (text.any { it.isWhitespace() }) return null

        for (scheme in PassThroughSchemes)
            if (text.startsWith(scheme, ignoreCase = true)) return text

        // Split off "host[:port]" from "/path?query#fragment".
        val pathStart = text.indexOfAny(charArrayOf('/', '?', '#'))
        val authority = if (pathStart < 0) text else text.substring(0, pathStart)
        val hasPath = pathStart >= 0
        if (authority.contains('@')) return null // user@host typed alone is likelier an email search

        var host = authority
        var colon = authority.lastIndexOf(':')
        if (authority.startsWith("[")) {
            val close = authority.indexOf(']')
            if (close < 0) return null
            host = authority.substring(0, close + 1)
            colon = authority.indexOf(':', close)
            if (colon > 0 && !authority.substring(colon + 1).all { it in '0'..'9' }) return null
        } else if (colon > 0) {
            val port = authority.substring(colon + 1)
            if (port.isEmpty() || !port.all { it in '0'..'9' }) return null
            host = authority.substring(0, colon)
        }
        if (host.isEmpty()) return null

        if (host.equals("localhost", ignoreCase = true) || host.endsWith(".localhost", ignoreCase = true))
            return "http://$text"

        val ip = parseIp(host.trim('[', ']'))
        if (ip != null && (host.count { it == '.' } == 3 || host.startsWith("[")))
            return (if (isLocal(ip)) "http://" else "https://") + text

        if (!HostName.matches(host)) return null
        val tld = host.substring(host.lastIndexOf('.') + 1).lowercase(Locale.ROOT)
        if (!hasPath && colon <= 0 && tld in NotTopLevelDomains) return null
        return "https://$text"
    }

    private fun parseIp(text: String): ByteArray? = app.dungaw.browser.shield.IpAddress.parse(text)

    private fun isLocal(b: ByteArray): Boolean {
        if (b.size == 4) {
            val b0 = b[0].toInt() and 0xFF
            val b1 = b[1].toInt() and 0xFF
            return b0 == 127 || b0 == 10 || (b0 == 192 && b1 == 168) || (b0 == 172 && b1 in 16..31)
        }
        // ::1
        return b.take(15).all { it.toInt() == 0 } && b[15].toInt() == 1
    }

    /**
     * The field at rest, with Settings' minimal address: only the site, as
     * "github.com" for "https://www.github.com/a/b?c" (with its port, if it isn't
     * the scheme's own). Anything but a web address is shown whole, as display has it.
     */
    @JvmStatic
    fun minimal(url: String): String {
        if (!Domains.isWeb(url)) return display(url)
        val (start, end) = Request.hostRange(url)
        if (end <= start) return display(url)
        var authorityEnd = end
        while (authorityEnd < url.length && url[authorityEnd] != '/' && url[authorityEnd] != '?' && url[authorityEnd] != '#')
            authorityEnd++
        var port: Int? = null
        if (end < authorityEnd) {
            // What follows the host is ":port".
            val digits = url.substring(end + 1, authorityEnd)
            if (url[end] != ':') return display(url)
            if (digits.isNotEmpty()) port = digits.toIntOrNull()?.takeIf { it <= 65535 } ?: return display(url)
        }
        val host = Domains.withoutWww(Domains.asciiHost(url.substring(start, end)))
        val defaultPort = if (Domains.isHttps(url)) 443 else 80
        return if (port == null || port == defaultPort) host else "$host:$port"
    }

    /**
     * What the field shows for a page's address: readable (spaces and accented
     * letters decoded, a bare trailing slash dropped), but with every escape that
     * changes what the address means — &amp;, =, /, ?, #, % and the like — left alone.
     */
    @JvmStatic
    fun display(input: String): String {
        var url = input
        if (url.endsWith("/") && url.count { it == '/' } == 3) url = url.substring(0, url.length - 1)
        if (!url.contains('%')) return url

        val sb = StringBuilder(url.length)
        var i = 0
        while (i < url.length) {
            if (url[i] != '%' || !isEscape(url, i)) { sb.append(url[i++]); continue }
            // A run of escapes may be one UTF-8 character, or several.
            val start = i
            val bytes = ByteArrayOutputStream()
            while (i < url.length && url[i] == '%' && isEscape(url, i)) {
                bytes.write(url.substring(i + 1, i + 3).toInt(16))
                i += 3
            }
            sb.append(readableOrOriginal(bytes.toByteArray(), url.substring(start, i)))
        }
        return sb.toString()
    }

    private fun isEscape(s: String, i: Int) = i + 2 < s.length && isHex(s[i + 1]) && isHex(s[i + 2])

    private fun isHex(c: Char) = c in '0'..'9' || c in 'a'..'f' || c in 'A'..'F'

    private const val KeepEscaped = "%/?#&=+;:@$,[]!'()*\"<>\\^`{|}"

    private val Hidden = setOf(
        Character.CONTROL, Character.FORMAT, Character.SPACE_SEPARATOR, Character.LINE_SEPARATOR,
        Character.PARAGRAPH_SEPARATOR, Character.PRIVATE_USE, Character.UNASSIGNED, Character.SURROGATE,
    ).map { it.toInt() }.toSet()

    /**
     * Decodes bytes where each resulting character is safe to show; any
     * character that isn't keeps its original escape.
     */
    private fun readableOrOriginal(bytes: ByteArray, original: String): String {
        val text = try {
            Charsets.UTF_8.newDecoder()
                .onMalformedInput(CodingErrorAction.REPORT)
                .onUnmappableCharacter(CodingErrorAction.REPORT)
                .decode(ByteBuffer.wrap(bytes)).toString()
        } catch (e: CharacterCodingException) {
            return original
        }

        val sb = StringBuilder()
        var byteIndex = 0
        var i = 0
        while (i < text.length) {
            val cp = text.codePointAt(i)
            val length = when {
                cp < 0x80 -> 1
                cp < 0x800 -> 2
                cp < 0x10000 -> 3
                else -> 4
            }
            val show = cp == ' '.code ||
                (!(cp < 0x80 && KeepEscaped.indexOf(cp.toChar()) >= 0) && Character.getType(cp) !in Hidden)
            if (show) sb.appendCodePoint(cp) else sb.append(original, byteIndex * 3, (byteIndex + length) * 3)
            byteIndex += length
            i += Character.charCount(cp)
        }
        return sb.toString()
    }

    /** As .NET's Uri.EscapeDataString: everything but A-Z a-z 0-9 - _ . ~ as UTF-8 %XX escapes. */
    @JvmStatic
    fun escapeDataString(text: String): String {
        val sb = StringBuilder(text.length)
        for (b in text.toByteArray(Charsets.UTF_8)) {
            val c = b.toInt() and 0xFF
            if (c in 'A'.code..'Z'.code || c in 'a'.code..'z'.code || c in '0'.code..'9'.code ||
                c == '-'.code || c == '_'.code || c == '.'.code || c == '~'.code
            ) sb.append(c.toChar())
            else sb.append('%').append(HexDigits[c shr 4]).append(HexDigits[c and 0xF])
        }
        return sb.toString()
    }

    private const val HexDigits = "0123456789ABCDEF"
}
