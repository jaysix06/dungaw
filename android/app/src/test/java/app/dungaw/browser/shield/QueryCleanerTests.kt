package app.dungaw.browser.shield

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Test

class QueryCleanerTests {
    private fun cleaner(text: String) = FilterSet.fromLists(listOf(text)).query

    @Test
    fun named_parameters_are_taken_out_and_the_rest_kept() {
        val cleaner = cleaner(
            """
            ${'$'}removeparam=utm_source
            ${'$'}removeparam=fbclid
            """.trimIndent()
        )
        assertEquals(
            "https://shop.example/item?id=4#reviews",
            cleaner.clean("https://shop.example/item?utm_source=news&id=4&fbclid=abc#reviews"),
        )
        assertEquals("https://shop.example/item", cleaner.clean("https://shop.example/item?fbclid=abc"))
        assertNull(cleaner.clean("https://shop.example/item?id=4"))
        assertNull(cleaner.clean("https://shop.example/item"))
    }

    @Test
    fun a_regex_matches_name_and_value() {
        val cleaner = cleaner("\$removeparam=/^utm_/")
        assertEquals("https://a.example/?q=1", cleaner.clean("https://a.example/?utm_medium=x&q=1&utm_campaign=y"))
    }

    @Test
    fun rules_for_one_site_leave_other_sites_alone() {
        val cleaner = cleaner("||msn.com^\$doc,removeparam=ocid")
        assertEquals("https://www.msn.com/news", cleaner.clean("https://www.msn.com/news?ocid=hp"))
        assertNull(cleaner.clean("https://other.example/?ocid=hp"))
    }

    @Test
    fun exceptions_keep_a_parameter_or_every_one() {
        val cleaner = cleaner(
            """
            ${'$'}removeparam=utm_source
            ${'$'}removeparam=ref
            @@||keep.example^${'$'}removeparam=utm_source
            @@||all.example^${'$'}removeparam
            """.trimIndent()
        )
        assertEquals("https://keep.example/?utm_source=x", cleaner.clean("https://keep.example/?utm_source=x&ref=y"))
        assertNull(cleaner.clean("https://all.example/?utm_source=x&ref=y"))
    }

    @Test
    fun an_empty_removeparam_takes_every_parameter() {
        val cleaner = cleaner("||tracker-links.example^\$removeparam")
        assertEquals("https://tracker-links.example/go", cleaner.clean("https://tracker-links.example/go?a=1&b=2"))
    }

    @Test
    fun rules_for_requests_other_than_pages_are_skipped() {
        val set = FilterSet.fromLists(
            listOf(
                """
                ||api.example^${'$'}xhr,removeparam=ad_config_id
                ${'$'}removeparam=~keep
                ||x.example^${'$'}removeparam=t,to=twitter.com
                ${'$'}removeparam=gclid
                """.trimIndent()
            )
        )
        assertEquals(3, set.stats.unsupported)
        assertEquals(1, set.stats.cleaningRules)
        assertEquals(0, set.stats.networkRules)
    }

    @Test
    fun badfilter_cancels_a_cleaning_rule() {
        val cleaner = cleaner(
            """
            ${'$'}removeparam=ref
            ${'$'}removeparam=ref,badfilter
            """.trimIndent()
        )
        assertNull(cleaner.clean("https://a.example/?ref=x"))
    }

    @Test
    fun removeparam_never_blocks_a_request() {
        val set = FilterSet.fromLists(listOf("||msn.com^\$removeparam=ocid"))
        assertFalse(
            set.network.match(Request.create("https://www.msn.com/a.js?ocid=1", "https://www.msn.com/", ResourceType.Script)).blocked
        )
    }
}
