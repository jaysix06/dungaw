package app.dungaw.browser.shield

/**
 * The blocker as the welcome offers it: off, the lists that are on by default,
 * or those and the lists that also hide cookie banners and pop-ups.
 */
enum class BlockerLevel { Off, Standard, Strict }

object BlockerLevels {
    /** What Strict adds to the default lists. */
    @JvmField
    val StrictExtras: List<String> = listOf("ublock-annoyances", "easylist-cookie")

    /**
     * The lists for a level, as the settings' enabled lists keep them. Null means each
     * list's default (Standard); Off leaves the lists as they are.
     */
    @JvmStatic
    fun listsFor(level: BlockerLevel, current: List<String>?): List<String>? = when (level) {
        BlockerLevel.Standard -> null
        BlockerLevel.Strict -> defaults() + StrictExtras
        else -> current
    }

    /**
     * The level the settings amount to. A hand-picked set that is neither the
     * defaults nor the defaults plus Strict's extras counts as Standard if it holds
     * the defaults' lists, and Strict if it also holds Strict's.
     */
    @JvmStatic
    fun levelOf(on: Boolean, enabled: List<String>?): BlockerLevel {
        if (!on) return BlockerLevel.Off
        if (enabled == null) return BlockerLevel.Standard
        return if (StrictExtras.all { it in enabled }) BlockerLevel.Strict else BlockerLevel.Standard
    }

    /** The lists that are on unless chosen otherwise (Standard). */
    @JvmStatic
    fun defaults(): List<String> = FilterLists.Known.filter { it.onByDefault }.map { it.id }
}
