package app.dungaw.browser.shield

import java.util.concurrent.ConcurrentHashMap

enum class Verdict { Allow, Block }

data class MatchResult(val verdict: Verdict, val rule: NetworkRule?, val exception: NetworkRule?) {
    val blocked: Boolean get() = verdict == Verdict.Block

    companion object {
        @JvmField val NoMatch = MatchResult(Verdict.Allow, null, null)
    }
}

/**
 * Decides whether a request is blocked, quickly enough to run on every one.
 *
 * Rules are filed so a request only meets the few that could match it:
 * - plain ||host^ blocks, with no options (most of every list), as host names
 *   only: a set, looked up for the request's host and each parent;
 * - other ||host^ rules by host, looked up the same way;
 * - other rules by a token every matching URL must contain (see UrlPattern.bestToken),
 *   looked up for each token of the request's URL;
 * - the rest, which have no usable token, are checked every time (keep it small).
 *
 * A request is blocked when a block rule matches and no exception does, or when
 * an $important block rule matches whatever the exceptions say.
 *
 * Safe to call from any thread once built (the WebView asks from its own).
 */
class NetworkMatcher internal constructor(
    private val blockedHosts: HashSet<String>,
    private val blocks: RuleIndex,
    private val exceptions: RuleIndex,
    private val pageExceptions: List<NetworkRule>,
) {
    /** How many plain ||host^ blocks are kept as host names alone. */
    val blockedHostCount: Int get() = blockedHosts.size

    /** Rules with no token to file them under, checked against every request (tests keep it at 0). */
    val untokenizedRuleCount: Int get() = blocks.fallbackCount + exceptions.fallbackCount

    /** Runs for every request every page makes. */
    fun match(request: Request): MatchResult {
        val tokens = tokenize(request.url)
        val block = blockedHost(request) ?: blocks.firstMatch(request, tokens, importantOnly = false)
            ?: return MatchResult.NoMatch
        if (block.important) return MatchResult(Verdict.Block, block, null)

        val exception = exceptions.firstMatch(request, tokens, importantOnly = false)
            ?: return MatchResult(Verdict.Block, block, null)

        val important = blocks.firstMatch(request, tokens, importantOnly = true)
        return if (important != null) MatchResult(Verdict.Block, important, null)
        else MatchResult(Verdict.Allow, block, exception)
    }

    /** The rules the plain ||host^ blocks have been made back into, once each, as they matched. */
    private val hostRules = ConcurrentHashMap<String, NetworkRule>()

    /**
     * The plain ||host^ block for the request's host or a parent of it, made
     * back into a rule only when it matches.
     */
    private fun blockedHost(request: Request): NetworkRule? {
        if (blockedHosts.isEmpty() || !request.type.overlaps(ResourceType.AllSubresources)) return null
        var host = request.host
        if (host.isEmpty()) return null
        while (true) {
            if (host in blockedHosts)
                return hostRules.computeIfAbsent(host) { h ->
                    val text = "||$h^"
                    NetworkRule(text = text, pattern = UrlPattern.parse(text), hostKey = h)
                }
            if (request.hostIsIp) return null
            host = nextParent(host) ?: return null
        }
    }

    /** What page-level exceptions (@@...$document, $generichide, ...) apply to a page. */
    fun exemptionsFor(pageUrl: String): PageExemption {
        if (pageExceptions.isEmpty()) return PageExemption.None
        val page = Request.create(pageUrl, pageUrl, ResourceType.Document)
        var result = PageExemption.None
        for (rule in pageExceptions) {
            if ((result and rule.exemption) == rule.exemption) continue
            if (!rule.domainsAllow(page.host)) continue
            val matches = if (rule.hostKey != null) Domains.matches(page.host, rule.hostKey)
            else rule.pattern.matches(page)
            if (matches) result = result or rule.exemption
        }
        return result
    }

    class Builder {
        private val blockedHosts = HashSet<String>()
        private val blocks = RuleIndex()
        private val exceptions = RuleIndex()
        private val pageExceptions = ArrayList<NetworkRule>()

        fun add(rule: NetworkRule) {
            when {
                rule.isPlainHostBlock -> blockedHosts.add(rule.hostKey!!)
                rule.exemption != PageExemption.None -> pageExceptions.add(rule)
                rule.isException -> exceptions.add(rule)
                else -> blocks.add(rule)
            }
        }

        fun build() = NetworkMatcher(blockedHosts, blocks, exceptions, pageExceptions)
    }

    companion object {
        /** host's parent domain ("b.c" for "a.b.c"), as Domains.selfAndParents steps; null at the top. */
        internal fun nextParent(host: String): String? {
            val dot = host.indexOf('.')
            if (dot < 0 || dot == host.length - 1) return null
            return host.substring(dot + 1)
        }

        /**
         * The distinct runs of letters, digits and % in a lower-case URL, in the order
         * they first appear.
         */
        internal fun tokenize(url: String): List<String> {
            val tokens = ArrayList<String>()
            val seen = HashSet<String>()
            val limit = minOf(url.length, 2048)
            var i = 0
            while (i < limit) {
                if (!UrlPattern.isTokenChar(url[i])) { i++; continue }
                val start = i
                while (i < limit && UrlPattern.isTokenChar(url[i])) i++
                if (i - start >= 2) {
                    val token = url.substring(start, i)
                    if (seen.add(token)) tokens.add(token)
                }
            }
            return tokens
        }
    }
}

internal class RuleIndex {
    private val byHost = HashMap<String, MutableList<NetworkRule>>()
    private val byToken = HashMap<String, MutableList<NetworkRule>>()
    private val fallback = ArrayList<NetworkRule>()

    /**
     * The rules with no token, filed again so a request meets only those that
     * could apply to it: those limited to certain sites (domain=, no exclusions,
     * no example.* entities) by each of those sites, for the page's host and
     * its parents; the rest by each kind of request they apply to. The lists
     * have several hundred such rules, and nearly all are limited one way or the other.
     */
    private val fallbackBySite = HashMap<String, MutableList<NetworkRule>>()
    private val fallbackByType = arrayOfNulls<MutableList<NetworkRule>>(TypeBits)

    var count = 0
        private set
    val fallbackCount: Int get() = fallback.size

    fun add(rule: NetworkRule) {
        count++
        rule.hostKey?.let { append(byHost, it, rule); return }
        rule.pattern.bestToken()?.let { append(byToken, it, rule); return }
        fallback.add(rule)
        val sites = rule.includeDomains
        if (sites != null && sites.isNotEmpty() && rule.excludeDomains == null && sites.none { it.endsWith(".*") }) {
            for (site in sites.distinct()) append(fallbackBySite, site, rule)
            return
        }
        for (bit in 0 until TypeBits)
            if ((rule.types.bits and (1 shl bit)) != 0)
                (fallbackByType[bit] ?: ArrayList<NetworkRule>().also { fallbackByType[bit] = it }).add(rule)
    }

    /** The untokenized rules that could apply to request. */
    private fun firstFallback(request: Request, importantOnly: Boolean): NetworkRule? {
        if (fallback.isEmpty()) return null
        if (fallbackBySite.isNotEmpty() && request.pageHost.isNotEmpty()) {
            val ip = Domains.isIpAddress(request.pageHost)
            var page = request.pageHost
            while (true) {
                fallbackBySite[page]?.let { rules -> first(rules, request, importantOnly)?.let { return it } }
                if (ip) break
                page = NetworkMatcher.nextParent(page) ?: break
            }
        }
        val type = request.type.bits
        // One kind, as every request from a page is; anything else meets them all.
        if (type == 0 || (type and (type - 1)) != 0) return first(fallback, request, importantOnly)
        val byType = fallbackByType.getOrNull(Integer.numberOfTrailingZeros(type)) ?: return null
        return first(byType, request, importantOnly)
    }

    fun firstMatch(request: Request, tokens: List<String>, importantOnly: Boolean): NetworkRule? {
        if (byHost.isNotEmpty() && request.host.isNotEmpty()) {
            var host = request.host
            while (true) {
                byHost[host]?.let { rules -> first(rules, request, importantOnly)?.let { return it } }
                if (request.hostIsIp) break
                host = NetworkMatcher.nextParent(host) ?: break
            }
        }
        if (byToken.isNotEmpty())
            for (token in tokens)
                byToken[token]?.let { rules -> first(rules, request, importantOnly)?.let { return it } }
        return firstFallback(request, importantOnly)
    }

    private companion object {
        const val TypeBits = 12

        fun append(map: HashMap<String, MutableList<NetworkRule>>, key: String, rule: NetworkRule) {
            map.getOrPut(key) { ArrayList() }.add(rule)
        }

        fun first(rules: List<NetworkRule>, request: Request, importantOnly: Boolean): NetworkRule? {
            for (rule in rules) {
                if (importantOnly && !rule.important) continue
                if (rule.appliesTo(request)) return rule
            }
            return null
        }
    }
}
