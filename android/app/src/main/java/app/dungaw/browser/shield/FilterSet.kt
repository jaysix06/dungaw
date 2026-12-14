package app.dungaw.browser.shield

data class FilterStats(
    val networkRules: Int,
    val cosmeticRules: Int,
    val unsupported: Int,
    val badfiltered: Int,
    val scriptletRules: Int = 0,
    val cleaningRules: Int = 0,
)

/** Everything the blocker knows, built once from the enabled lists. */
class FilterSet internal constructor(
    val network: NetworkMatcher,
    val cosmetic: CosmeticFilters,
    val scriptlets: ScriptletFilters,
    val query: QueryCleaner,
    val stats: FilterStats,
) {
    companion object {
        @JvmStatic
        fun fromLists(listTexts: Iterable<String>): FilterSet {
            val builder = FilterSetBuilder()
            for (text in listTexts) FilterParser.parseList(text, builder)
            return builder.build()
        }

        @JvmField
        val Empty: FilterSet = FilterSetBuilder().build()
    }
}

/** Collects parsed lines; $badfilter rules cancel the identical rule from any list. */
class FilterSetBuilder {
    private val network = ArrayList<NetworkRule>()
    private val cosmetic = CosmeticFilters.Builder()
    private val scriptlets = ScriptletFilters.Builder()
    private val badfilters = HashSet<String>()
    private val seenNetwork = HashSet<String>()
    private var cosmeticCount = 0
    private var scriptletCount = 0
    private var unsupported = 0

    fun add(line: FilterParser.Line) {
        when (line.kind) {
            FilterParser.LineKind.Network ->
                // The same rule often appears in more than one list.
                if (seenNetwork.add(line.network!!.text)) network.add(line.network)
            FilterParser.LineKind.Cosmetic -> {
                cosmetic.add(line.cosmetic!!)
                cosmeticCount++
            }
            FilterParser.LineKind.Scriptlet -> {
                scriptlets.add(line.scriptlet!!)
                if (!line.scriptlet.isException) scriptletCount++
            }
            FilterParser.LineKind.Unsupported -> unsupported++
            else -> line.badfilterTarget?.let { badfilters.add(it) }
        }
    }

    fun build(): FilterSet {
        val networkBuilder = NetworkMatcher.Builder()
        val query = QueryCleaner.Builder()
        var badfiltered = 0
        var kept = 0
        var cleaning = 0
        var unsupported = this.unsupported
        for (rule in network) {
            if (rule.text in badfilters) { badfiltered++; continue }
            if (rule.removeParam != null) {
                if (!query.add(rule)) unsupported++
                else if (!rule.isException) cleaning++
                continue
            }
            networkBuilder.add(rule)
            kept++
        }
        return FilterSet(
            networkBuilder.build(), cosmetic.build(), scriptlets.build(), query.build(),
            FilterStats(kept, cosmeticCount, unsupported, badfiltered, scriptletCount, cleaning),
        )
    }
}
