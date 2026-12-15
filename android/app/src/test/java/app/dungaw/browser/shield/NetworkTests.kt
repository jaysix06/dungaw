package app.dungaw.browser.shield

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

class NetworkTests {
    private fun lists(text: String) = FilterSet.fromLists(listOf(text))

    private fun blocked(
        set: FilterSet,
        url: String,
        page: String? = "https://news.example/",
        type: ResourceType = ResourceType.Script,
    ) = set.network.match(Request.create(url, page, type)).blocked

    @Test
    fun host_rule_blocks_host_and_subdomains_only() {
        val set = lists("||doubleclick.net^")
        assertTrue(blocked(set, "https://doubleclick.net/x.js"))
        assertTrue(blocked(set, "https://ad.doubleclick.net:443/x.js"))
        assertFalse(blocked(set, "https://notdoubleclick.net/x.js"))
        assertFalse(blocked(set, "https://example.com/?u=https://doubleclick.net/"))
    }

    @Test
    fun host_rule_is_filed_by_host() {
        val set = lists("||ads.example.com^")
        assertEquals(1, set.stats.networkRules)
        assertEquals(0, set.network.untokenizedRuleCount)
    }

    @Test
    fun path_patterns_wildcards_and_separators() {
        val set = lists(
            """
            /banner/*/ad_
            ||cdn.example.com/ads/
            &ad_type=
            |https://tracker.
            .gif^stats|
            """.trimIndent()
        )
        assertTrue(blocked(set, "https://x.com/banner/300x250/ad_1.png"))
        assertFalse(blocked(set, "https://x.com/banner/ad_1.png"))
        assertTrue(blocked(set, "https://cdn.example.com/ads/a.js"))
        assertFalse(blocked(set, "https://cdn.example.com/assets/a.js"))
        assertTrue(blocked(set, "https://x.com/p?id=1&ad_type=video"))
        assertTrue(blocked(set, "https://tracker.io/p"))
        assertFalse(blocked(set, "http://tracker.io/p"))
        assertTrue(blocked(set, "https://x.com/a.gif?stats"))
        assertFalse(blocked(set, "https://x.com/a.gif?stats=1"))
    }

    @Test
    fun separator_matches_end_of_url() {
        val set = lists("||example.org/pixel^")
        assertTrue(blocked(set, "https://example.org/pixel"))
        assertTrue(blocked(set, "https://example.org/pixel?x"))
        assertFalse(blocked(set, "https://example.org/pixels"))
    }

    @Test
    fun matching_ignores_case() {
        val set = lists("||Tracker.Example^")
        assertTrue(blocked(set, "https://TRACKER.example/a"))
    }

    @Test
    fun exceptions_allow_and_important_beats_them() {
        val set = lists(
            """
            ||ads.example^
            @@||ads.example/allowed/
            ||evil.example^${'$'}important
            @@||evil.example^
            """.trimIndent()
        )
        assertTrue(blocked(set, "https://ads.example/a.js"))
        assertFalse(blocked(set, "https://ads.example/allowed/a.js"))
        assertTrue(blocked(set, "https://evil.example/a.js"))
    }

    @Test
    fun third_party_option() {
        val set = lists("||widgets.example^\$third-party")
        assertTrue(blocked(set, "https://widgets.example/w.js", page = "https://blog.other/"))
        assertFalse(blocked(set, "https://widgets.example/w.js", page = "https://www.widgets.example/"))
    }

    @Test
    fun first_party_short_forms() {
        val set = lists("/analytics.js\$1p")
        assertTrue(blocked(set, "https://shop.example/analytics.js", page = "https://shop.example/"))
        assertFalse(blocked(set, "https://cdn.other/analytics.js", page = "https://shop.example/"))
    }

    @Test
    fun shared_suffixes_count_as_separate_sites() {
        assertEquals("bbc.co.uk", Domains.site("news.bbc.co.uk"))
        assertEquals("example.com", Domains.site("a.b.example.com"))
        assertTrue(Domains.isThirdParty("alice.github.io", "bob.github.io"))
        assertFalse(Domains.isThirdParty("static.bbc.co.uk", "www.bbc.co.uk"))
    }

    @Test
    fun resource_types_and_negated_types() {
        val set = lists(
            """
            ||img.example^${'$'}image
            ||noscript.example^${'$'}~script
            """.trimIndent()
        )
        assertTrue(blocked(set, "https://img.example/a.png", type = ResourceType.Image))
        assertFalse(blocked(set, "https://img.example/a.js", type = ResourceType.Script))
        assertFalse(blocked(set, "https://noscript.example/a.js", type = ResourceType.Script))
        assertTrue(blocked(set, "https://noscript.example/a.png", type = ResourceType.Image))
    }

    @Test
    fun rules_never_block_the_page_itself() {
        val set = lists("||ads.example^")
        assertFalse(blocked(set, "https://ads.example/", page = null, type = ResourceType.Document))
    }

    @Test
    fun domain_option_includes_and_excludes_pages() {
        val set = lists(
            """
            /promo.js${'$'}domain=shop.example|~deals.shop.example
            /tag.js${'$'}domain=news.*
            """.trimIndent()
        )
        assertTrue(blocked(set, "https://cdn.x/promo.js", page = "https://www.shop.example/"))
        assertFalse(blocked(set, "https://cdn.x/promo.js", page = "https://deals.shop.example/"))
        assertFalse(blocked(set, "https://cdn.x/promo.js", page = "https://other.example/"))
        assertTrue(blocked(set, "https://cdn.x/tag.js", page = "https://www.news.co.uk/"))
        assertFalse(blocked(set, "https://cdn.x/tag.js", page = "https://newsy.com/"))
    }

    /** A "/" at each end doesn't make a regex of a rule whose options end in one. */
    @Test
    fun options_ending_in_a_regex_are_still_options() {
        for (rule in listOf(
            """/theme/002/js/application.js?2.0|${'$'}script,1p,replace=/video\.maxPop/0/""",
            """/^https:\/\/[a-z]{3,4}\.com\/loader\.js$/${'$'}script,3p,match-case,header=etag:/^W\/x$/""",
        )) assertEquals(rule, FilterParser.LineKind.Unsupported, FilterParser.parseLine(rule).kind)
        for (rule in listOf("""/ads\.js$/""", """/ads\.js$|banner\.js$/""", """/ads\.js$/${'$'}script"""))
            assertTrue(rule, blocked(lists(rule), "https://x.example/ads.js"))
    }

    @Test
    fun regex_rules() {
        val set = lists("""/^https:\/\/[a-z]+\.example\/\d{3,}\.js/""")
        assertTrue(blocked(set, "https://abc.example/1234.js"))
        assertFalse(blocked(set, "https://abc.example/12.js"))
    }

    @Test
    fun badfilter_cancels_a_rule_from_another_list() {
        val set = FilterSet.fromLists(listOf("||cdn.example^\$script", "||cdn.example^\$script,badfilter"))
        assertFalse(blocked(set, "https://cdn.example/a.js"))
        assertEquals(1, set.stats.badfiltered)
    }

    @Test
    fun hosts_file_lines() {
        val set = lists(
            """
            # comment
            127.0.0.1 localhost
            0.0.0.0 tracker.example # trailing comment
            """.trimIndent()
        )
        assertTrue(blocked(set, "https://tracker.example/x"))
        assertEquals(1, set.stats.networkRules)
    }

    @Test
    fun plain_host_blocks_are_kept_as_names_and_still_obey_exceptions() {
        val set = lists(
            """
            ||tracker.example^
            ||ads.example^${'$'}script
            @@||ok.tracker.example^
            """.trimIndent()
        )
        assertEquals(1, set.network.blockedHostCount)
        assertTrue(blocked(set, "https://cdn.tracker.example/a.gif", type = ResourceType.Image))
        assertFalse(blocked(set, "https://ok.tracker.example/a.gif", type = ResourceType.Image))
        assertFalse(blocked(set, "https://tracker.example.org/a.gif", type = ResourceType.Image))
        assertTrue(blocked(set, "https://ads.example/a.js", type = ResourceType.Script))
        assertEquals(
            "||tracker.example^",
            set.network.match(Request.create("https://tracker.example/x", "https://page.example/", ResourceType.Image)).rule!!.text,
        )
    }

    @Test
    fun unsupported_rules_are_skipped_and_counted() {
        val set = lists(
            """
            ||ads.example^${'$'}redirect=noop.js
            ||pop.example^${'$'}popup
            ||x.example^${'$'}xhr,removeparam=utm_source
            example.com##+js(nobab)
            example.com##^script:has-text(ads)
            example.com#?#div:has-text(Sponsored)
            example.com##.box:style(display: none)
            example.com${'$'}${'$'}script[tag-content="ad"]
            ||ok.example^
            """.trimIndent()
        )
        assertEquals(8, set.stats.unsupported)
        assertEquals(1, set.stats.networkRules)
        assertFalse(blocked(set, "https://ads.example/a.js"))
    }

    @Test
    fun document_exceptions_turn_blocking_off_for_a_page() {
        val set = lists(
            """
            @@||trusted.example^${'$'}document
            @@||shop.example^${'$'}generichide
            """.trimIndent()
        )
        assertEquals(PageExemption.Document, set.network.exemptionsFor("https://www.trusted.example/a"))
        assertEquals(PageExemption.GenericHide, set.network.exemptionsFor("https://shop.example/"))
        assertEquals(PageExemption.None, set.network.exemptionsFor("https://other.example/"))
    }

    @Test
    fun preprocessor_keeps_chromium_branches() {
        val set = lists(
            """
            !#if env_firefox
            ||firefox-only.example^
            !#else
            ||not-firefox.example^
            !#endif
            !#if env_chromium && !env_mobile
            ||chromium-desktop.example^
            !#endif
            """.trimIndent()
        )
        assertFalse(blocked(set, "https://firefox-only.example/"))
        assertTrue(blocked(set, "https://not-firefox.example/"))
        assertTrue(blocked(set, "https://chromium-desktop.example/"))
    }

    @Test
    fun real_easylist_lines_parse() {
        val set = lists(
            """
            [Adblock Plus 2.0]
            ! Title: EasyList
            &adbannerid=
            -ad-banner.
            ||adzerk.net^${'$'}third-party
            ||googletagservices.com/tag/js/gpt.js${'$'}script,domain=~example.com
            @@||google.com/recaptcha/${'$'}script,subdocument
            ##.adsbygoogle
            ~wikipedia.org##.banner-ad
            reddit.com##.promotedlink
            """.trimIndent()
        )
        assertEquals(0, set.stats.unsupported)
        assertEquals(5, set.stats.networkRules)
        assertEquals(3, set.stats.cosmeticRules)
        assertTrue(blocked(set, "https://site.example/img/top-ad-banner.png", type = ResourceType.Image))
        assertTrue(blocked(set, "https://static.adzerk.net/ados.js", page = "https://site.example/"))
        assertTrue(blocked(set, "https://www.googletagservices.com/tag/js/gpt.js"))
        assertFalse(blocked(set, "https://www.googletagservices.com/tag/js/gpt.js", page = "https://example.com/"))
    }

    // Regex rules are first checked for text they can't match without (see
    // UrlPattern.requiredText): these hold that check to never turn a match away.

    @Test
    fun regex_rules_match_as_before() {
        val cases = listOf(
            Triple("""/^https?:\/\/.*\/easylist\/[0-9]{5}/""", "https://cdn.example/a/easylist/12345.js", true),
            Triple("""/^https?:\/\/.*\/easylist\/[0-9]{5}/""", "https://cdn.example/a/easylis/12345.js", false),
            Triple("""/(https?:\/\/)104\.154\..{10,}/""", "http://104.154.1.2/abcdefghijkl", true),
            Triple("""/^https?:\/\/(?:www\.adsite\.net|cj\.other\.com)\/links(?:-t)?\/\d+\//""", "https://cj.other.com/links-t/12/x", true),
            Triple("""/^https?:\/\/(?:www\.adsite\.net|cj\.other\.com)\/links(?:-t)?\/\d+\//""", "https://www.adsite.net/links/9/x", true),
            Triple("""/^https?:\/\/(?:www\.adsite\.net|cj\.other\.com)\/links(?:-t)?\/\d+\//""", "https://www.adsite.net/link/9/x", false),
            // Top-level alternation: neither side's text is required.
            Triple("""/banner123|promo456/""", "https://site.example/promo456.js", true),
            // Optional and repeated characters, and classes, aren't required text.
            Triple("""/adverts?\/serve/""", "https://site.example/advert/serve.js", true),
            Triple("""/ad-boxx*\.js/""", "https://site.example/ad-box.js", true),
            Triple("""/track{1,3}er\.js/""", "https://site.example/trackkker.js", true),
            Triple("""/pix[el]+\.gif/""", "https://site.example/pixel.gif", true),
            Triple("""/[\]]abc[^x]def/""", "https://site.example/]abcydef", true),
        )
        for ((rule, url, expected) in cases) {
            val set = lists(rule)
            assertEquals("$rule on $url", expected, blocked(set, url, page = "https://page.example/", type = ResourceType.Script))
        }
    }

    @Test
    fun untokenized_rules_limited_to_sites_apply_on_those_sites_only() {
        // No token to file them by: filed instead by the sites they're for.
        val set = lists("*\$script,3p,domain=pirate.example|other.example\n*\$image,domain=pics.*")
        assertEquals(2, set.network.untokenizedRuleCount)
        assertTrue(blocked(set, "https://cdn.example/x.js", page = "https://pirate.example/"))
        assertTrue(blocked(set, "https://cdn.example/x.js", page = "https://www.pirate.example/"))
        assertFalse(blocked(set, "https://cdn.example/x.js", page = "https://news.example/"))
        assertFalse(blocked(set, "https://cdn.example/x.png", page = "https://pirate.example/", type = ResourceType.Image))
        assertTrue(blocked(set, "https://cdn.example/x.png", page = "https://pics.co.uk/", type = ResourceType.Image))
        assertFalse(blocked(set, "https://cdn.example/x.png", page = "https://news.example/", type = ResourceType.Image))
    }

    @Test
    fun untokenized_rules_limited_to_kinds_apply_to_those_kinds_only() {
        val set = lists("*\$ping\n*\$websocket,domain=~safe.example")
        assertTrue(blocked(set, "https://t.example/p", type = ResourceType.Ping))
        assertFalse(blocked(set, "https://t.example/p", type = ResourceType.Image))
        assertTrue(blocked(set, "wss://t.example/s", type = ResourceType.WebSocket))
        assertFalse(blocked(set, "wss://t.example/s", page = "https://safe.example/", type = ResourceType.WebSocket))
    }

    @Test
    fun a_block_is_the_same_rule_each_time() {
        val set = lists("||tracker.example^")
        val first = set.network.match(Request.create("https://a.tracker.example/x", "https://page.example/", ResourceType.Image)).rule
        val again = set.network.match(Request.create("https://b.tracker.example/y", "https://page.example/", ResourceType.Script)).rule
        assertEquals("||tracker.example^", first!!.text)
        assertSame(first, again)
    }
}
