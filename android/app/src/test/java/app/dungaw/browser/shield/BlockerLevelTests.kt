package app.dungaw.browser.shield

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

class BlockerLevelTests {
    private val defaults = FilterLists.Known.filter { it.onByDefault }.map { it.id }

    @Test
    fun standard_is_each_lists_default() {
        assertNull(BlockerLevels.listsFor(BlockerLevel.Standard, listOf("easylist")))
        assertEquals(BlockerLevel.Standard, BlockerLevels.levelOf(true, null))
    }

    @Test
    fun strict_is_the_defaults_and_the_annoyance_and_cookie_lists() {
        val lists = BlockerLevels.listsFor(BlockerLevel.Strict, null)!!
        for (id in defaults) assertTrue(id, id in lists)
        assertTrue("ublock-annoyances" in lists)
        assertTrue("easylist-cookie" in lists)
        assertEquals(BlockerLevel.Strict, BlockerLevels.levelOf(true, lists))
    }

    @Test
    fun strict_lists_are_all_known() {
        val known = FilterLists.Known.map { it.id }.toSet()
        for (id in BlockerLevels.listsFor(BlockerLevel.Strict, null)!!) assertTrue(id, id in known)
    }

    @Test
    fun off_keeps_the_lists_chosen() {
        val mine = listOf("easylist", "easylist-cookie")
        assertSame(mine, BlockerLevels.listsFor(BlockerLevel.Off, mine))
        assertEquals(BlockerLevel.Off, BlockerLevels.levelOf(false, mine))
    }

    @Test
    fun a_hand_picked_set_without_both_extras_is_standard() {
        assertEquals(BlockerLevel.Standard, BlockerLevels.levelOf(true, listOf("easylist", "easylist-cookie")))
    }
}
