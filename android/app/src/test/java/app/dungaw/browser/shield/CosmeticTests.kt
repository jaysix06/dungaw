package app.dungaw.browser.shield

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class CosmeticTests {
    private fun filters(text: String) = FilterSet.fromLists(listOf(text)).cosmetic

    @Test
    fun generic_rules_apply_everywhere() {
        val css = filters("##.adsbygoogle").cssFor("any.example")
        assertTrue(css.contains(".adsbygoogle{display:none!important}"))
    }

    @Test
    fun specific_rules_apply_to_their_site_and_subdomains() {
        val filters = filters("reddit.com##.promotedlink")
        assertTrue(filters.cssFor("old.reddit.com").contains(".promotedlink"))
        assertFalse(filters.cssFor("example.com").contains(".promotedlink"))
    }

    @Test
    fun excluded_domains_and_exceptions() {
        val filters = filters(
            """
            ~wikipedia.org##.banner-ad
            ##.sponsor
            example.com#@#.sponsor
            news.example,~live.news.example##.popup
            """.trimIndent()
        )
        assertFalse(filters.cssFor("en.wikipedia.org").contains(".banner-ad"))
        assertTrue(filters.cssFor("other.example").contains(".banner-ad"))
        assertFalse(filters.cssFor("www.example.com").contains(".sponsor"))
        assertTrue(filters.cssFor("other.example").contains(".sponsor"))
        assertTrue(filters.cssFor("www.news.example").contains(".popup"))
        assertFalse(filters.cssFor("live.news.example").contains(".popup"))
    }

    @Test
    fun generic_exception_removes_a_selector_everywhere() {
        val filters = filters(
            """
            ##.ad
            #@#.ad
            """.trimIndent()
        )
        assertFalse(filters.cssFor("any.example").contains(".ad{"))
    }

    @Test
    fun entity_domains() {
        val filters = filters("google.*##.commercial-unit")
        assertTrue(filters.cssFor("www.google.co.uk").contains(".commercial-unit"))
        assertTrue(filters.cssFor("www.google.com").contains(".commercial-unit"))
        assertFalse(filters.cssFor("google.example.com").contains(".commercial-unit"))
    }

    @Test
    fun page_exemptions() {
        val filters = filters(
            """
            ##.generic
            site.example##.specific
            """.trimIndent()
        )
        assertEquals("", filters.cssFor("site.example", PageExemption.ElemHide))
        val noGeneric = filters.cssFor("site.example", PageExemption.GenericHide)
        assertFalse(noGeneric.contains(".generic"))
        assertTrue(noGeneric.contains(".specific"))
        val noSpecific = filters.cssFor("site.example", PageExemption.SpecificHide)
        assertTrue(noSpecific.contains(".generic"))
        assertFalse(noSpecific.contains(".specific"))
    }

    @Test
    fun page_plan_splits_shared_and_site_rules() {
        val filters = filters(
            """
            ##.sponsor
            ~wikipedia.org##.banner-ad
            example.com#@#.sponsor
            example.com##.cookie-wall
            """.trimIndent()
        )
        assertTrue(filters.sharedCss.contains(".sponsor{"))
        assertTrue(filters.sharedCss.contains(".banner-ad{"))

        val plan = filters.planFor("www.example.com")
        assertTrue(plan.specificCss.contains(".cookie-wall{"))
        assertEquals(listOf(".sponsor"), plan.removeFromShared)
        assertFalse(plan.noShared)

        assertEquals(listOf(".banner-ad"), filters.planFor("en.wikipedia.org").removeFromShared)
        assertTrue(filters.planFor("x.example", PageExemption.GenericHide).noShared)
    }

    @Test
    fun native_has_is_kept() {
        val css = filters("example.com##div:has(> .ad)").cssFor("example.com")
        assertTrue(css.contains("div:has(> .ad){display:none!important}"))
    }
}
