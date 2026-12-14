package app.dungaw.browser.shield

/**
 * One scriptlet filter: example.com##+js(set-constant, adsEnabled, false), or
 * with #@#, an exception that keeps it (or, with an empty +js(), every
 * scriptlet) off those sites.
 */
data class ScriptletRule(
    val name: String,
    val args: List<String>,
    val includeDomains: List<String>?,
    val excludeDomains: List<String>?,
    val isException: Boolean,
) {
    /** Name and arguments, as exceptions and duplicates are compared. */
    val key: String = name + "\u001f" + args.joinToString("\u001f")
}

/** A scriptlet to run in a page: its name in the library and its arguments. */
data class ScriptletCall(val name: String, val args: List<String>)

/**
 * Scriptlets: small scripts the lists ask for by name, run in a page before
 * its own scripts, to take the teeth out of what blocking a request can't
 * reach (anti-adblock walls, pop-unders, ads announced in a page's own data).
 *
 * The names and arguments are uBlock Origin's, so the lists' rules work as
 * written; the scripts themselves (scriptlets.js, the desktop app's, copied
 * into the app's assets at build time) are Dungaw's own. Only the scriptlets
 * that library has are used; the rest, and uBlock's "trusted" ones, are
 * counted as unsupported, as before.
 */
class ScriptletFilters private constructor(
    private val specific: Map<String, List<ScriptletRule>>,
    private val exceptions: Map<String, Set<String>>,
    private val genericExceptions: Set<String>,
) {
    val isEmpty: Boolean get() = specific.isEmpty()

    /**
     * What a page on host runs, in the order the lists gave it. Nothing on a
     * page where element hiding is off ($elemhide) or the site's own rules are
     * ($specifichide): every scriptlet is a site's own rule.
     */
    fun forHost(host: String, exemption: PageExemption = PageExemption.None): List<ScriptletCall> {
        if (host.isEmpty() || specific.isEmpty()) return emptyList()
        if (exemption.has(PageExemption.Document or PageExemption.ElemHide or PageExemption.SpecificHide))
            return emptyList()

        val keys = ArrayList(Domains.selfAndParents(host))
        Domains.entityOf(host)?.let { keys.add(it) }

        val off = HashSet(genericExceptions)
        for (key in keys) exceptions[key]?.let { off.addAll(it) }
        if (AllKey in off) return emptyList()

        val calls = ArrayList<ScriptletCall>()
        val seen = HashSet<String>()
        for (key in keys) {
            val rules = specific[key] ?: continue
            for (rule in rules) {
                if (rule.key in off || !seen.add(rule.key)) continue
                if (rule.excludeDomains != null && rule.excludeDomains.any { Domains.matches(host, it) }) continue
                calls.add(ScriptletCall(rule.name, rule.args))
            }
        }
        return calls
    }

    /**
     * The script that runs host's scriptlets, to add to the page before its own
     * scripts: the library called with the calls. "" when none apply (or the
     * library hasn't been given yet).
     */
    fun scriptFor(host: String, exemption: PageExemption = PageExemption.None): String =
        script(forHost(host, exemption))

    class Builder {
        private val rules = ArrayList<ScriptletRule>()

        fun add(rule: ScriptletRule) {
            rules.add(rule)
        }

        fun build(): ScriptletFilters {
            val specific = HashMap<String, MutableList<ScriptletRule>>()
            val exceptions = HashMap<String, HashSet<String>>()
            val generic = HashSet<String>()
            for (rule in rules) {
                if (rule.isException) {
                    if (rule.includeDomains == null) { generic.add(rule.key); continue }
                    for (d in rule.includeDomains) exceptions.getOrPut(d) { HashSet() }.add(rule.key)
                    continue
                }
                for (d in rule.includeDomains!!) specific.getOrPut(d) { ArrayList() }.add(rule)
            }
            return ScriptletFilters(specific, exceptions, generic)
        }
    }

    companion object {
        /** Each supported scriptlet by every name the lists use for it. */
        private val Names: Map<String, String> = buildNames(
            "abort-current-script" to listOf("acs", "abort-current-inline-script", "acis"),
            "abort-on-property-read" to listOf("aopr"),
            "abort-on-property-write" to listOf("aopw"),
            "abort-on-stack-trace" to listOf("aost"),
            "set-constant" to listOf("set"),
            "addEventListener-defuser" to listOf("aeld", "prevent-addEventListener"),
            "no-setTimeout-if" to listOf("nostif", "prevent-setTimeout", "setTimeout-defuser"),
            "no-setInterval-if" to listOf("nosiif", "prevent-setInterval", "setInterval-defuser"),
            "nano-setInterval-booster" to listOf("nano-sib"),
            "nano-setTimeout-booster" to listOf("nano-stb"),
            "remove-node-text" to listOf("rmnt"),
            "no-window-open-if" to listOf("nowoif", "prevent-window-open", "window.open-defuser"),
            "no-fetch-if" to listOf("prevent-fetch"),
            "no-xhr-if" to listOf("prevent-xhr"),
            "noeval-if" to listOf("prevent-eval-if"),
            "noeval" to listOf("silent-noeval"),
            "json-prune" to listOf(),
            "set-local-storage-item" to listOf(),
            "set-session-storage-item" to listOf(),
            "set-cookie" to listOf(),
            "remove-cookie" to listOf("cookie-remover"),
            "remove-attr" to listOf("ra"),
            "remove-class" to listOf("rc"),
            "href-sanitizer" to listOf(),
            "nowebrtc" to listOf(),
            "nofab" to listOf("fuckadblock.js-3.2.0"),
        )

        private fun buildNames(vararg entries: Pair<String, List<String>>): Map<String, String> {
            val names = HashMap<String, String>()
            for ((name, aliases) in entries) {
                names[name] = name
                for (alias in aliases) names[alias] = name
            }
            return names
        }

        /**
         * The library's own name for a scriptlet the lists call name (with or
         * without ".js"); null when the library hasn't got it.
         */
        @JvmStatic
        fun canonical(name: String): String? = Names[name.removeSuffix(".js")]

        /** Every scriptlet the library has, by its own name. */
        @JvmStatic
        val supported: Set<String> get() = Names.values.toSet()

        /** Where the scriptlet library is among the app's assets (the build copies it there). */
        const val LibraryAsset = "scriptlets.js"

        /**
         * The scriptlet library, as an expression: a function taking the calls to
         * run. The app sets it once, from the asset [LibraryAsset], before it asks
         * for any script; until then there are no scriptlets to run.
         */
        @Volatile
        @JvmStatic
        var library: String = ""

        /** The script that runs calls: the library applied to them; "" for none. */
        @JvmStatic
        fun script(calls: List<ScriptletCall>): String {
            if (calls.isEmpty() || library.isEmpty()) return ""
            val json = calls.joinToString(",", "[", "]") { c ->
                (listOf(c.name) + c.args).joinToString(",", "[", "]") { jsString(it) }
            }
            // Concatenated, not templated: the library is full of braces and dollars.
            return "(" + library + ")(" + json + ");\n"
        }

        /** text as a JavaScript (and JSON) string literal. */
        @JvmStatic
        fun jsString(text: String): String {
            val sb = StringBuilder(text.length + 2).append('"')
            for (c in text) {
                when (c) {
                    '"' -> sb.append("\\\"")
                    '\\' -> sb.append("\\\\")
                    '\n' -> sb.append("\\n")
                    '\r' -> sb.append("\\r")
                    '\t' -> sb.append("\\t")
                    // Kept out of the page's HTML parser and old JS line terminators.
                    '<', '>', '&', '\'', ' ', ' ' -> sb.append(String.format("\\u%04x", c.code))
                    else -> if (c.code < 0x20) sb.append(String.format("\\u%04x", c.code)) else sb.append(c)
                }
            }
            return sb.append('"').toString()
        }

        /** The key of an empty "+js()": every scriptlet. */
        private val AllKey = ScriptletRule("", emptyList(), null, null, true).key

        /**
         * Reads "+js(name, arg, 'quoted, arg', with\, comma)" into its name and
         * arguments; null when it isn't one. An empty "+js()" gives an empty name
         * (an exception for all).
         */
        @JvmStatic
        fun tryParse(selector: String): Pair<String, List<String>>? {
            if (!selector.startsWith("+js(") || !selector.endsWith(")")) return null
            val inner = selector.substring(4, selector.length - 1)
            if (inner.trim().isEmpty()) return "" to emptyList()

            val parts = ArrayList<String>()
            var i = 0
            while (i <= inner.length) {
                while (i < inner.length && inner[i] == ' ') i++
                val sb = StringBuilder()
                var quotedDone = false
                if (i < inner.length && (inner[i] == '\'' || inner[i] == '"' || inner[i] == '`')) {
                    val quote = inner[i]
                    var j = i + 1
                    val q = StringBuilder()
                    while (j < inner.length && inner[j] != quote) {
                        if (inner[j] == '\\' && j + 1 < inner.length && inner[j + 1] == quote) j++
                        q.append(inner[j])
                        j++
                    }
                    // A quoted argument ends at its closing quote, then a comma or the end.
                    var k = j + 1
                    while (k < inner.length && inner[k] == ' ') k++
                    if (j < inner.length && (k >= inner.length || inner[k] == ',')) {
                        parts.add(q.toString())
                        i = k + 1
                        quotedDone = true
                    }
                }
                if (quotedDone) continue
                while (i < inner.length && inner[i] != ',') {
                    if (inner[i] == '\\' && i + 1 < inner.length && inner[i + 1] == ',') i++
                    sb.append(inner[i])
                    i++
                }
                parts.add(sb.toString().trim())
                i++
            }
            if (parts.isEmpty() || parts[0].isEmpty()) return null
            return parts[0] to parts.drop(1)
        }
    }
}
