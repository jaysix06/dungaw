package app.dungaw.browser.shield

import java.net.IDN

/**
 * Hosts and the "site" they belong to, which decides first- versus third-party.
 *
 * This is a heuristic, not the full Public Suffix List: a site is the last two
 * labels of a host, or three when the last two are a known shared suffix such as
 * co.uk or github.io. It covers the hosts that matter for blocking; a wrong answer
 * only means a rule's $third-party option is judged on the wrong side.
 */
object Domains {
    private val MultiLabelSuffixes = hashSetOf(
        "co.uk", "org.uk", "ac.uk", "gov.uk", "me.uk", "ltd.uk", "plc.uk", "net.uk", "sch.uk",
        "com.au", "net.au", "org.au", "edu.au", "gov.au", "asn.au", "id.au",
        "co.nz", "org.nz", "net.nz", "govt.nz", "ac.nz",
        "co.jp", "ne.jp", "or.jp", "ac.jp", "go.jp", "gr.jp",
        "com.br", "net.br", "org.br", "gov.br", "edu.br",
        "com.cn", "net.cn", "org.cn", "gov.cn", "edu.cn",
        "com.mx", "org.mx", "gob.mx", "com.tr", "org.tr", "gov.tr", "com.tw", "org.tw", "idv.tw",
        "co.kr", "or.kr", "go.kr", "co.in", "net.in", "org.in", "firm.in", "gen.in", "ind.in", "gov.in",
        "co.za", "org.za", "gov.za", "com.sg", "edu.sg", "gov.sg", "com.my", "com.hk", "org.hk",
        "com.ph", "com.ar", "com.co", "com.pe", "com.ve", "com.ua", "co.il", "org.il",
        "co.id", "or.id", "ac.id", "com.vn", "com.pk", "com.ng", "com.eg", "com.sa", "co.th", "in.th",
        "com.pl", "net.pl", "org.pl", "co.at", "or.at", "com.es", "org.es", "com.pt", "com.gr",
        "com.ru", "org.ru", "com.bd", "com.np", "com.lk", "co.ke", "co.tz", "co.ug",
        // Shared hosting, where every subdomain is somebody else's site.
        "github.io", "gitlab.io", "blogspot.com", "herokuapp.com", "appspot.com", "netlify.app",
        "vercel.app", "pages.dev", "workers.dev", "web.app", "firebaseapp.com", "azurewebsites.net",
        "cloudfront.net", "s3.amazonaws.com", "fly.dev", "onrender.com", "glitch.me", "neocities.org",
    )

    /** The lower-case host of a URL, "www." and all; "" when it has none. */
    fun hostOf(url: String): String {
        if (url.indexOf("://") < 0) return ""
        val (start, end) = Request.hostRange(url)
        return asciiHost(url.substring(start, end))
    }

    /** A host as the network sees it: lower case, and international names in their xn-- form. */
    internal fun asciiHost(host: String): String {
        val lower = host.lowercase(java.util.Locale.ROOT)
        if (lower.all { it.code < 0x80 }) return lower
        return try {
            IDN.toASCII(lower, IDN.ALLOW_UNASSIGNED).lowercase(java.util.Locale.ROOT)
        } catch (e: IllegalArgumentException) {
            lower
        }
    }

    /**
     * A host (or an address without its scheme) without a leading "www.", the way
     * people say and type it: "www.example.com" is shown as example.com.
     */
    fun withoutWww(host: String): String =
        if (host.length > 4 && host.startsWith("www.", ignoreCase = true)) host.substring(4) else host

    /** Whether an address is a web page's (http or https), not a file, data or the browser's own. */
    fun isWeb(url: String): Boolean =
        url.startsWith("https://", ignoreCase = true) || url.startsWith("http://", ignoreCase = true)

    fun isHttps(url: String): Boolean = url.startsWith("https://", ignoreCase = true)

    fun isIpAddress(host: String): Boolean =
        host.isNotEmpty() && (host[0] == '[' || IpAddress.parse(host) != null)

    /** The public suffix of a host: "co.uk" for "news.bbc.co.uk", "com" for "example.com". */
    fun publicSuffix(host: String): String = suffixOf(host)

    /** The site a host belongs to: "bbc.co.uk" for "news.bbc.co.uk". */
    fun site(host: String): String = siteOf(host)

    /** Whether the two hosts are on different sites. */
    fun isThirdParty(requestHost: String, pageHost: String): Boolean {
        if (requestHost.isEmpty() || pageHost.isEmpty()) return false
        return siteOf(requestHost) != siteOf(pageHost)
    }

    private fun suffixOf(host: String): String {
        if (host.isEmpty() || isIpAddress(host)) return ""
        val last = host.lastIndexOf('.')
        if (last <= 0) return host
        val secondLast = host.lastIndexOf('.', last - 1)
        val lastTwo = if (secondLast < 0) host else host.substring(secondLast + 1)
        if (lastTwo in MultiLabelSuffixes) return lastTwo
        return host.substring(last + 1)
    }

    private fun siteOf(host: String): String {
        if (host.isEmpty() || isIpAddress(host)) return host
        val suffix = suffixOf(host)
        if (suffix.length >= host.length) return host
        // host = ...label.suffix — keep one label before the suffix.
        val beforeSuffix = host.length - suffix.length - 1
        if (beforeSuffix <= 0) return host
        val start = host.lastIndexOf('.', beforeSuffix - 1)
        return if (start < 0) host else host.substring(start + 1)
    }

    /**
     * Whether host is domain or one of its subdomains. A domain ending in ".*"
     * is an "entity" (uBlock syntax): "example.*" matches example.com, example.co.uk
     * and their subdomains.
     */
    fun matches(host: String, domain: String): Boolean {
        if (host.isEmpty() || domain.isEmpty()) return false
        if (domain.endsWith(".*")) {
            val name = domain.substring(0, domain.length - 2)
            val suffix = publicSuffix(host)
            if (suffix.isEmpty() || suffix.length >= host.length) return false
            val withoutSuffix = host.substring(0, host.length - suffix.length - 1)
            return withoutSuffix == name || withoutSuffix.endsWith(".$name")
        }
        return host == domain ||
            (host.length > domain.length && host.endsWith(domain) && host[host.length - domain.length - 1] == '.')
    }

    /**
     * Chat and mail that keep a live connection open for new messages. Freezing
     * their tabs drops it, and they don't always pick it up again when shown.
     */
    private val LiveSites = listOf(
        "facebook.com", "messenger.com", "web.whatsapp.com", "discord.com", "app.slack.com",
        "teams.microsoft.com", "teams.live.com", "web.telegram.org", "mail.google.com",
        "chat.google.com", "outlook.live.com", "outlook.office.com", "instagram.com",
    )

    /** Whether host is a chat or mail site that must keep its live connection (never frozen). */
    fun isLiveSite(host: String): Boolean {
        val h = host.trim().lowercase(java.util.Locale.ROOT)
        return LiveSites.any { matches(h, it) }
    }

    /** The host and each of its parents: a.b.example.com, b.example.com, example.com, com. */
    fun selfAndParents(host: String): List<String> {
        if (host.isEmpty()) return emptyList()
        if (isIpAddress(host)) return listOf(host)
        val out = ArrayList<String>(4)
        var current = host
        while (true) {
            out.add(current)
            val dot = current.indexOf('.')
            if (dot < 0 || dot == current.length - 1) return out
            current = current.substring(dot + 1)
        }
    }

    /**
     * The entity key of a host for uBlock's "example.*" syntax: "example.*" for
     * www.example.co.uk; null for hosts without a suffix.
     */
    fun entityOf(host: String): String? {
        val site = site(host)
        val suffix = publicSuffix(host)
        if (suffix.isEmpty() || site.length <= suffix.length) return null
        return site.substring(0, site.length - suffix.length - 1) + ".*"
    }
}

/**
 * IP address text, read as .NET's IPAddress.TryParse reads it, which the desktop
 * blocker was written against: IPv4 in one to four parts (decimal, 0x hex or
 * leading-0 octal), or IPv6 with or without brackets and a %zone.
 */
internal object IpAddress {
    /** The address's bytes (4 or 16), or null when text isn't one. */
    fun parse(text: String): ByteArray? {
        if (text.isEmpty()) return null
        var s = text
        if (s.startsWith("[")) {
            val close = s.indexOf(']')
            if (close < 0) return null
            val after = s.substring(close + 1)
            if (after.isNotEmpty() && !(after.startsWith(":") && after.length > 1 && after.drop(1).all { it in '0'..'9' }))
                return null
            s = s.substring(1, close)
            return parseV6(s)
        }
        if (s.indexOf(':') >= 0) return parseV6(s)
        return parseV4(s)
    }

    private fun parseV4(s: String): ByteArray? {
        val parts = s.split('.')
        if (parts.isEmpty() || parts.size > 4) return null
        val values = LongArray(parts.size)
        for ((i, p) in parts.withIndex()) values[i] = number(p) ?: return null
        // The last part fills the bytes the others didn't name.
        for (i in 0 until values.size - 1) if (values[i] > 255) return null
        val lastBytes = 4 - (values.size - 1)
        if (values.last() >= (1L shl (8 * lastBytes))) return null
        val out = ByteArray(4)
        for (i in 0 until values.size - 1) out[i] = values[i].toByte()
        var last = values.last()
        for (i in 3 downTo values.size - 1) {
            out[i] = (last and 0xFF).toByte()
            last = last shr 8
        }
        return out
    }

    private fun number(p: String): Long? {
        if (p.isEmpty()) return null
        val (digits, radix) = when {
            p.length > 2 && (p.startsWith("0x") || p.startsWith("0X")) -> p.substring(2) to 16
            p.length > 1 && p[0] == '0' -> p.substring(1) to 8
            else -> p to 10
        }
        if (digits.isEmpty() || digits.length > 10) return null
        return digits.toLongOrNull(radix)?.takeIf { it >= 0 && it <= 0xFFFFFFFFL }
    }

    private fun parseV6(text: String): ByteArray? {
        var s = text
        val zone = s.indexOf('%')
        if (zone >= 0) s = s.substring(0, zone)
        if (s.isEmpty()) return null
        val out = ByteArray(16)
        val gap = s.indexOf("::")
        if (gap >= 0 && s.indexOf("::", gap + 1) >= 0) return null
        val head = if (gap >= 0) s.substring(0, gap) else s
        val tail = if (gap >= 0) s.substring(gap + 2) else ""
        val headWords = groups(head, allowV4 = gap < 0) ?: return null
        val tailWords = groups(tail, allowV4 = true) ?: return null
        val total = headWords.size + tailWords.size
        if (gap < 0 && total != 8) return null
        if (gap >= 0 && total > 7) return null
        for ((i, w) in headWords.withIndex()) {
            out[i * 2] = (w shr 8).toByte(); out[i * 2 + 1] = w.toByte()
        }
        val offset = 8 - tailWords.size
        for ((i, w) in tailWords.withIndex()) {
            out[(offset + i) * 2] = (w shr 8).toByte(); out[(offset + i) * 2 + 1] = w.toByte()
        }
        return out
    }

    /** The 16-bit groups of one side of "::"; an IPv4 tail counts as two. */
    private fun groups(s: String, allowV4: Boolean): List<Int>? {
        if (s.isEmpty()) return emptyList()
        val parts = s.split(':')
        val words = ArrayList<Int>()
        for ((i, p) in parts.withIndex()) {
            if (i == parts.size - 1 && allowV4 && p.indexOf('.') >= 0) {
                val v4 = p.split('.')
                if (v4.size != 4 || v4.any { it.isEmpty() || it.length > 3 || !it.all { c -> c in '0'..'9' } || it.toInt() > 255 })
                    return null
                val b = v4.map { it.toInt() }
                words.add((b[0] shl 8) or b[1]); words.add((b[2] shl 8) or b[3])
                continue
            }
            if (p.isEmpty() || p.length > 4) return null
            words.add(p.toIntOrNull(16) ?: return null)
        }
        return words
    }
}
