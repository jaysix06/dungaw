package app.dungaw.browser.shield

import java.util.Locale

/** One element-hiding filter: example.com##.ad, ##.banner, ~example.com##.x, #@#.y */
data class CosmeticRule(
    val selector: String,
    val includeDomains: List<String>?,
    val excludeDomains: List<String>?,
    val isException: Boolean,
)

/**
 * Reads filter lists in Adblock Plus / uBlock Origin syntax (EasyList, EasyPrivacy,
 * uBlock filters, Peter Lowe's list, hosts files) into rules.
 *
 * What it understands: network filters with anchors, wildcards and separators,
 * regex filters, @@ exceptions, the options $third-party/$1p/$3p, resource types,
 * $domain=/$from=, $important, $badfilter, page exceptions ($document,
 * $elemhide, $generichide, $specifichide), element hiding (##, #@#, ~domain,
 * entity domains like example.*), hosts-file lines and !#if/!#else/!#endif.
 *
 * Scriptlets (example.com##+js(...)) are read too, for the ones Dungaw's
 * library has (ScriptletFilters), and $removeparam, for the page's own address
 * (QueryCleaner).
 *
 * What it skips, counted as unsupported, so nothing it can't do half-does
 * something: other scriptlets, HTML filters (##^, $$), procedural cosmetic
 * filters (:has-text and friends), :style(), $removeparam on anything but
 * pages, and options that rewrite rather than block ($redirect, $csp,
 * $popup, ...).
 */
object FilterParser {
    enum class LineKind { Ignored, Network, Cosmetic, Scriptlet, Unsupported }

    data class Line(
        val kind: LineKind,
        val network: NetworkRule? = null,
        val cosmetic: CosmeticRule? = null,
        val badfilterTarget: String? = null,
        val scriptlet: ScriptletRule? = null,
    )

    private val IgnoredLine = Line(LineKind.Ignored)
    private val UnsupportedLine = Line(LineKind.Unsupported)

    /** Parses a whole list, honouring !#if blocks, into builder. */
    @JvmStatic
    fun parseList(text: String, builder: FilterSetBuilder) {
        val conditions = ArrayDeque<Boolean>()
        var active = true
        for (rawLine in text.lineSequence()) {
            val line = rawLine.trim()
            if (line.isEmpty()) continue

            if (line.startsWith("!#")) {
                if (line.startsWith("!#if ")) {
                    conditions.addLast(FilterConditions.holds(line.substring(5)))
                    active = false !in conditions
                } else if (line.startsWith("!#else") && conditions.isNotEmpty()) {
                    conditions.addLast(!conditions.removeLast())
                    active = false !in conditions
                } else if (line.startsWith("!#endif") && conditions.isNotEmpty()) {
                    conditions.removeLast()
                    active = false !in conditions
                }
                continue
            }
            if (!active) continue

            builder.add(parseLine(line))
        }
    }

    @JvmStatic
    fun parseLine(input: String): Line {
        val line = input.trim()
        if (line.isEmpty() || line[0] == '!' || line[0] == '[') return IgnoredLine
        if (line[0] == '#' && !line.startsWith("##") && !line.startsWith("#@#")) {
            // "# comment" in hosts files; "#?#", "#$#" and the like are unsupported filters.
            return if (line.length > 1 && line[1] in "?$%@") UnsupportedLine else IgnoredLine
        }

        hostsLine(line)?.let { return it }

        if (line.contains("$$") || line.contains("\$@\$")) return UnsupportedLine

        val cosmetic = findCosmeticMarker(line)
        if (cosmetic.index >= 0) {
            if (!cosmetic.supported) return UnsupportedLine
            return parseCosmetic(line, cosmetic.index, cosmetic.length, cosmetic.exception)
        }
        return parseNetwork(line)
    }

    // ---------------------------------------------------------------- hosts files

    private val HostsPattern = Regex("""^(?:0\.0\.0\.0|127\.0\.0\.1|::1?|::)\s+([^\s#]+)""")

    private val LocalHostNames = hashSetOf(
        "localhost", "localhost.localdomain", "local", "broadcasthost", "0.0.0.0",
        "ip6-localhost", "ip6-loopback", "ip6-localnet", "ip6-mcastprefix", "ip6-allnodes",
        "ip6-allrouters", "ip6-allhosts",
    )

    private fun hostsLine(line: String): Line? {
        val m = HostsPattern.find(line) ?: return null
        val host = m.groupValues[1].lowercase(Locale.ROOT)
        if (host in LocalHostNames) return IgnoredLine
        val text = "||$host^"
        return Line(LineKind.Network, NetworkRule(text = text, pattern = UrlPattern.parse(text), hostKey = host))
    }

    // ---------------------------------------------------------------- cosmetic

    private val ProceduralMarkers = listOf(
        ":has-text(", ":-abp-", ":contains(", ":matches-css", ":matches-attr(", ":matches-path(",
        ":matches-prop(", ":matches-media(", ":min-text-length(", ":nth-ancestor(", ":upward(",
        ":xpath(", ":remove(", ":remove-attr(", ":remove-class(", ":style(", ":watch-attr(",
        ":others(", ":if(", ":if-not(", ":shadow(", ":spath(",
    )

    private class Marker(val index: Int, val length: Int, val exception: Boolean, val supported: Boolean)

    private val UnsupportedMarkers = listOf("#?#", "#$#", "#%#", "#@?#", "#@$#", "#@%#", "#$?#", "#@$?#")

    /** Where "##" / "#@#" (or an unsupported cousin like "#?#") splits domains from selector. */
    private fun findCosmeticMarker(line: String): Marker {
        var i = line.indexOf('#')
        while (i >= 0 && i < line.length - 1) {
            if (line.startsWith("##", i)) return Marker(i, 2, false, true)
            if (line.startsWith("#@#", i)) return Marker(i, 3, true, true)
            if (UnsupportedMarkers.any { line.startsWith(it, i) }) return Marker(i, 0, false, false)
            i = line.indexOf('#', i + 1)
        }
        return Marker(-1, 0, false, false)
    }

    private fun parseCosmetic(line: String, markerIndex: Int, markerLength: Int, exception: Boolean): Line {
        val selector = line.substring(markerIndex + markerLength).trim()
        if (selector.isEmpty()) return IgnoredLine
        if (selector.startsWith("+js(")) return parseScriptlet(line, markerIndex, selector, exception)
        if (selector[0] == '^') return UnsupportedLine
        if (selector.contains('{') || selector.contains('}')) return UnsupportedLine
        for (marker in ProceduralMarkers) if (selector.contains(marker)) return UnsupportedLine

        var include: List<String>? = null
        var exclude: List<String>? = null
        if (markerIndex > 0) {
            val domains = parseDomainList(line.substring(0, markerIndex), ',') ?: return UnsupportedLine
            include = domains.first
            exclude = domains.second
        }
        return Line(LineKind.Cosmetic, cosmetic = CosmeticRule(selector, include, exclude, exception))
    }

    /**
     * example.com##+js(name, args...). Each needs a site: uBlock doesn't run a
     * scriptlet everywhere, and neither does Dungaw. An exception for a
     * scriptlet the library hasn't got has nothing to turn off.
     */
    private fun parseScriptlet(line: String, markerIndex: Int, selector: String, exception: Boolean): Line {
        val parsed = ScriptletFilters.tryParse(selector) ?: return UnsupportedLine
        val (name, args) = parsed
        var canonical = ""
        if (name.isNotEmpty()) {
            canonical = ScriptletFilters.canonical(name)
                ?: return if (exception) IgnoredLine else UnsupportedLine
        } else if (!exception) return UnsupportedLine

        var include: List<String>? = null
        var exclude: List<String>? = null
        if (markerIndex > 0) {
            val domains = parseDomainList(line.substring(0, markerIndex), ',') ?: return UnsupportedLine
            include = domains.first
            exclude = domains.second
        }
        if (include == null && !exception) return UnsupportedLine
        return Line(LineKind.Scriptlet, scriptlet = ScriptletRule(canonical, args, include, exclude, exception))
    }

    // ---------------------------------------------------------------- network

    /**
     * Where a filter's options start (its "$"); -1 when it has none. A filter that
     * starts with "/" may be a regex, with a "$" of its own, or have options that
     * end in one (replace=/a/b/, header=etag:/x$/): there it's the first "$"
     * with an option's name after it. Taken as one long regex instead, such a
     * filter was tried against every request, matched the wrong ones or timed out.
     */
    private fun optionsStart(filter: String): Int {
        val last = filter.lastIndexOf('$')
        if (last < 0 || filter[0] != '/') return last
        var at = filter.indexOf('$')
        while (at >= 0) {
            var start = at + 1
            if (start < filter.length && filter[start] == '~') start++
            var end = start
            while (end < filter.length && (filter[end] in 'a'..'z' || filter[end] in 'A'..'Z' || filter[end] in '0'..'9' || filter[end] == '-')) end++
            if ((end == filter.length || filter[end] == ',' || filter[end] == '=')
                && filter.substring(start, end).lowercase(Locale.ROOT) in OptionNames) return at
            at = filter.indexOf('$', at + 1)
        }
        return if (filter.lastIndexOf('/') > last) -1 else last
    }

    /** Every option the lists use, whether or not it's supported here. */
    private val OptionNames = hashSetOf(
        "third-party", "3p", "first-party", "1p", "strict3p", "strict1p", "important", "badfilter",
        "match-case", "reason", "document", "doc", "elemhide", "ehide", "generichide", "ghide",
        "specifichide", "shide", "all", "domain", "from", "to", "denyallow", "method",
        "header", "ipaddress", "requestheader", "responseheader", "redirect", "redirect-rule", "rewrite", "replace",
        "csp", "permissions", "removeparam", "queryprune", "urlskip", "uritransform", "popup", "popunder",
        "inline-script", "inline-font", "cname", "empty", "mp4", "webrtc", "script", "image",
        "stylesheet", "css", "xmlhttprequest", "xhr", "subdocument", "frame", "font", "media",
        "websocket", "ping", "beacon", "object", "object-subrequest", "other",
    )

    private fun parseNetwork(line: String): Line {
        val exception = line.startsWith("@@")
        val rest = if (exception) line.substring(2) else line

        var pattern = rest
        var options: String? = null
        val dollar = optionsStart(rest)
        if (dollar >= 0) {
            pattern = rest.substring(0, dollar)
            options = rest.substring(dollar + 1)
        }

        val isRegex = pattern.length > 2 && pattern[0] == '/' && pattern[pattern.length - 1] == '/'
        if (!isRegex) pattern = pattern.lowercase(Locale.ROOT)

        var types = ResourceType.None
        var excludedTypes = ResourceType.None
        var party = Party.Any
        var important = false
        var badfilter = false
        var documentType = false
        var removeParam: String? = null
        var include: List<String>? = null
        var exclude: List<String>? = null
        var exemption = PageExemption.None
        val keptOptions = ArrayList<String>()

        if (options != null) {
            for (raw in options.split(',')) {
                val option = raw.trim()
                if (option.isEmpty()) continue
                val negated = option[0] == '~'
                var name = if (negated) option.substring(1) else option
                var value: String? = null
                val eq = name.indexOf('=')
                if (eq >= 0) { value = name.substring(eq + 1); name = name.substring(0, eq) }
                name = name.lowercase(Locale.ROOT)

                if (name == "badfilter") { badfilter = true; continue }
                keptOptions.add(option)

                val isDocument = name == "document" || name == "doc"
                when {
                    name == "third-party" || name == "3p" -> party = if (negated) Party.First else Party.Third
                    name == "first-party" || name == "1p" -> party = if (negated) Party.Third else Party.First
                    name == "important" -> important = true
                    name == "match-case" || name == "reason" -> {}
                    name == "removeparam" || name == "queryprune" -> {
                        // "~name" keeps only name: not supported.
                        if (negated || value?.startsWith("~") == true) return UnsupportedLine
                        removeParam = value ?: ""
                    }
                    // Only with $removeparam: blocking a whole page isn't supported.
                    isDocument && !exception -> documentType = true
                    name == "domain" || name == "from" -> {
                        val domains = value?.let { parseDomainList(it, '|') } ?: return UnsupportedLine
                        include = domains.first
                        exclude = domains.second
                    }
                    name == "all" -> types = types or ResourceType.AllSubresources
                    isDocument && exception -> exemption = exemption or PageExemption.Document
                    (name == "elemhide" || name == "ehide") && exception ->
                        exemption = exemption or PageExemption.ElemHide
                    (name == "generichide" || name == "ghide") && exception ->
                        exemption = exemption or PageExemption.GenericHide
                    (name == "specifichide" || name == "shide") && exception ->
                        exemption = exemption or PageExemption.SpecificHide
                    else -> {
                        val type = typeNamed(name)
                        if (type == ResourceType.None) return UnsupportedLine
                        if (negated) excludedTypes = excludedTypes or type else types = types or type
                    }
                }
            }
        }

        if (removeParam != null) {
            // Only the page's own address is cleaned: rules for other requests are skipped.
            if (excludedTypes != ResourceType.None || (types != ResourceType.None && !documentType) ||
                exemption != PageExemption.None
            ) return UnsupportedLine
            types = ResourceType.Document
        } else if (documentType) return UnsupportedLine

        if (types == ResourceType.None) types = ResourceType.AllSubresources
        types = types and !excludedTypes
        if (types == ResourceType.None && exemption == PageExemption.None) return UnsupportedLine

        val urlPattern = UrlPattern.parse(pattern)
        val text = (if (exception) "@@" else "") + pattern +
            (if (keptOptions.isNotEmpty()) "$" + keptOptions.joinToString(",") else "")

        val rule = NetworkRule(
            text = text,
            pattern = urlPattern,
            isException = exception,
            important = important,
            types = types,
            party = party,
            includeDomains = include,
            excludeDomains = exclude,
            exemption = exemption,
            hostKey = pureHost(urlPattern),
            removeParam = removeParam,
        )
        return if (badfilter) Line(LineKind.Ignored, badfilterTarget = text) else Line(LineKind.Network, rule)
    }

    /** "example.com" for ||example.com^ (or ||example.com^|), else null. */
    private fun pureHost(pattern: UrlPattern): String? {
        if (pattern.isRegex || pattern.left != UrlPattern.Anchor.Domain) return null
        val body = pattern.body
        if (body.length < 2 || body[body.length - 1] != '^') return null
        val host = body.substring(0, body.length - 1)
        for (c in host)
            if (!(c in 'a'..'z' || c in '0'..'9' || c == '.' || c == '-' || c == '_')) return null
        return if (host.isEmpty() || host[0] == '.') null else host
    }

    private fun typeNamed(name: String): ResourceType = when (name) {
        "script" -> ResourceType.Script
        "image" -> ResourceType.Image
        "stylesheet", "css" -> ResourceType.Stylesheet
        "xmlhttprequest", "xhr" -> ResourceType.XmlHttpRequest
        "subdocument", "frame" -> ResourceType.Subdocument
        "font" -> ResourceType.Font
        "media" -> ResourceType.Media
        "websocket" -> ResourceType.WebSocket
        "ping", "beacon" -> ResourceType.Ping
        "object", "object-subrequest" -> ResourceType.Object
        "other" -> ResourceType.Other
        else -> ResourceType.None
    }

    /**
     * "a.com|~b.com" (network) or "a.com,~b.com" (cosmetic), as (include, exclude).
     * Null when the list can't be read: regex domains are not supported.
     */
    private fun parseDomainList(list: String, separator: Char): Pair<List<String>?, List<String>?>? {
        var inc: ArrayList<String>? = null
        var exc: ArrayList<String>? = null
        for (raw in list.split(separator)) {
            var d = raw.trim().lowercase(Locale.ROOT)
            if (d.isEmpty()) continue
            val negated = d[0] == '~'
            if (negated) d = d.substring(1)
            if (d.isEmpty() || d[0] == '/') return null
            if (negated) (exc ?: ArrayList<String>().also { exc = it }).add(d)
            else (inc ?: ArrayList<String>().also { inc = it }).add(d)
        }
        return inc to exc
    }
}
