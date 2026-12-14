package app.dungaw.browser.shield

/**
 * Element hiding: turns ## rules into the stylesheet a page gets before it
 * draws its first frame, so hidden things are never seen appearing and vanishing.
 *
 * Each selector gets a rule of its own, so one the engine doesn't understand
 * drops only itself, not its neighbours.
 */
class CosmeticFilters private constructor(
    private val generic: List<String>,
    private val genericExcept: List<Pair<String, List<String>>>,
    private val specific: Map<String, List<Pair<String, List<String>?>>>,
    private val exceptions: Map<String, Set<String>>,
) {
    /**
     * What a page gets on top of the shared stylesheet: its site's own rules,
     * the shared selectors to take back out, and whether to drop the shared
     * sheet altogether ($generichide, $elemhide).
     */
    data class PagePlan(val specificCss: String, val removeFromShared: List<String>, val noShared: Boolean)

    /**
     * Every generic selector, including those with ~domain exclusions (taken
     * back out per page). Added to every page once, at document creation.
     */
    val sharedCss: String by lazy { css(generic + genericExcept.map { it.first }) }

    fun planFor(host: String, exemption: PageExemption = PageExemption.None): PagePlan {
        if (exemption.has(PageExemption.ElemHide)) return PagePlan("", emptyList(), true)
        val noShared = exemption.has(PageExemption.GenericHide)

        val keys = keysFor(host)
        var siteExceptions: HashSet<String>? = null
        for (key in keys)
            exceptions[key]?.let { (siteExceptions ?: HashSet<String>().also { s -> siteExceptions = s }).addAll(it) }

        val specificSelectors = ArrayList<String>()
        if (!exemption.has(PageExemption.SpecificHide))
            for (key in keys) {
                val entries = specific[key] ?: continue
                for ((selector, exclude) in entries) {
                    if (siteExceptions?.contains(selector) == true) continue
                    if (exclude != null && exclude.any { Domains.matches(host, it) }) continue
                    specificSelectors.add(selector)
                }
            }

        val remove = ArrayList<String>()
        if (!noShared) {
            siteExceptions?.let { set -> remove.addAll(set.filter { it in genericSelectorSet }) }
            for ((selector, exclude) in genericExcept)
                if (exclude.any { Domains.matches(host, it) } || siteExceptions?.contains(selector) == true)
                    remove.add(selector)
        }
        return PagePlan(css(specificSelectors), remove, noShared)
    }

    private val genericSelectorSet: Set<String> by lazy { generic.toHashSet() }

    /**
     * Everything a page on host ends up hiding, as one stylesheet: the shared
     * sheet less what its plan takes out, then its own rules. For checking a plan.
     */
    fun cssFor(host: String, exemption: PageExemption = PageExemption.None): String {
        val plan = planFor(host, exemption)
        if (plan.noShared) return plan.specificCss
        val removed = plan.removeFromShared.toHashSet()
        return css((generic + genericExcept.map { it.first }).filter { it !in removed }) + plan.specificCss
    }

    class Builder {
        private val rules = ArrayList<CosmeticRule>()

        fun add(rule: CosmeticRule) {
            rules.add(rule)
        }

        fun build(): CosmeticFilters {
            val genericExceptions = HashSet<String>()
            val exceptions = HashMap<String, HashSet<String>>()
            for (r in rules) {
                if (!r.isException) continue
                if (r.includeDomains == null) { genericExceptions.add(r.selector); continue }
                for (d in r.includeDomains) exceptions.getOrPut(d) { HashSet() }.add(r.selector)
            }

            val generic = ArrayList<String>()
            val seenGeneric = HashSet<String>()
            val genericExcept = ArrayList<Pair<String, List<String>>>()
            val specific = HashMap<String, MutableList<Pair<String, List<String>?>>>()
            for (r in rules) {
                if (r.isException) continue
                if (r.selector in genericExceptions) continue
                if (r.includeDomains == null) {
                    if (r.excludeDomains == null) { if (seenGeneric.add(r.selector)) generic.add(r.selector) }
                    else genericExcept.add(r.selector to r.excludeDomains)
                    continue
                }
                for (d in r.includeDomains) specific.getOrPut(d) { ArrayList() }.add(r.selector to r.excludeDomains)
            }
            return CosmeticFilters(generic, genericExcept, specific, exceptions)
        }
    }

    companion object {
        /** The host, its parents, and its entity ("example.*"), as rules are filed. */
        private fun keysFor(host: String): List<String> {
            val keys = ArrayList(Domains.selfAndParents(host))
            Domains.entityOf(host)?.let { keys.add(it) }
            return keys
        }

        /**
         * One rule per selector, so a selector the engine doesn't understand drops
         * only itself. Also what the elements you hid yourself become.
         */
        @JvmStatic
        fun css(selectors: Iterable<String>): String {
            val sb = StringBuilder()
            for (s in selectors) sb.append(s).append("{display:none!important}\n")
            return sb.toString()
        }
    }
}
