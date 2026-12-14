package app.dungaw.browser.shield

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class ScriptletTests {
    private fun lists(text: String) = FilterSet.fromLists(listOf(text))

    private fun callsFor(set: FilterSet, host: String, exemption: PageExemption = PageExemption.None) =
        set.scriptlets.forHost(host, exemption).map { (listOf(it.name) + it.args).joinToString("|") }

    @Test
    fun arguments_are_split_on_commas_with_quotes_and_escapes() {
        var parsed = ScriptletFilters.tryParse("+js(set, a.b, 'x, y')")!!
        assertEquals("set", parsed.first)
        assertEquals(listOf("a.b", "x, y"), parsed.second)

        parsed = ScriptletFilters.tryParse("""+js(nostif, a\,b, 500)""")!!
        assertEquals(listOf("a,b", "500"), parsed.second)

        parsed = ScriptletFilters.tryParse("+js(set, x, '')")!!
        assertEquals(listOf("x", ""), parsed.second)

        parsed = ScriptletFilters.tryParse("+js()")!!
        assertEquals("", parsed.first)
        assertTrue(parsed.second.isEmpty())
    }

    @Test
    fun short_names_and_js_suffixes_mean_the_same_scriptlet() {
        assertEquals("abort-current-script", ScriptletFilters.canonical("acs"))
        assertEquals("abort-current-script", ScriptletFilters.canonical("acis.js"))
        assertEquals("set-constant", ScriptletFilters.canonical("set"))
        assertEquals("no-setTimeout-if", ScriptletFilters.canonical("nostif"))
        assertNull(ScriptletFilters.canonical("trusted-click-element"))
    }

    @Test
    fun scriptlets_run_on_their_sites_and_subdomains_only() {
        val set = lists(
            """
            example.com##+js(set, adsEnabled, false)
            other.example##+js(aopr, detector)
            """.trimIndent()
        )
        assertEquals(listOf("set-constant|adsEnabled|false"), callsFor(set, "www.example.com"))
        assertEquals(listOf("abort-on-property-read|detector"), callsFor(set, "other.example"))
        assertTrue(callsFor(set, "unrelated.example").isEmpty())
        assertEquals(2, set.stats.scriptletRules)
    }

    @Test
    fun excluded_subdomains_and_entity_domains() {
        val set = lists(
            """
            news.example,~live.news.example##+js(nowoif)
            streamsite.*##+js(acs, document.write, popunder)
            """.trimIndent()
        )
        assertEquals(1, callsFor(set, "news.example").size)
        assertTrue(callsFor(set, "live.news.example").isEmpty())
        assertEquals(listOf("abort-current-script|document.write|popunder"), callsFor(set, "streamsite.co.uk"))
    }

    @Test
    fun exceptions_turn_one_scriptlet_or_all_of_them_off() {
        val set = lists(
            """
            example.com##+js(acs, document.write, ads)
            example.com##+js(set, x, true)
            shop.example.com#@#+js(abort-current-script, document.write, ads)
            example.com##+js(nostif, ads)
            off.example.com#@#+js()
            """.trimIndent()
        )
        assertEquals(3, callsFor(set, "example.com").size)
        assertEquals(listOf("set-constant|x|true", "no-setTimeout-if|ads"), callsFor(set, "shop.example.com"))
        assertTrue(callsFor(set, "off.example.com").isEmpty())
    }

    @Test
    fun the_same_scriptlet_from_two_lists_runs_once() {
        val set = FilterSet.fromLists(listOf("example.com##+js(set, x, true)", "example.com##+js(set, x, true)"))
        assertEquals(1, callsFor(set, "example.com").size)
    }

    @Test
    fun page_exceptions_that_turn_hiding_off_turn_scriptlets_off() {
        val set = lists("example.com##+js(set, x, true)")
        assertTrue(callsFor(set, "example.com", PageExemption.ElemHide).isEmpty())
        assertTrue(callsFor(set, "example.com", PageExemption.SpecificHide).isEmpty())
        assertEquals(1, callsFor(set, "example.com", PageExemption.GenericHide).size)
    }

    @Test
    fun scriptlets_the_library_has_not_got_are_skipped_and_counted() {
        val set = lists(
            """
            example.com##+js(trusted-click-element, button)
            example.com##+js(nobab)
            ##+js(set, everywhere, true)
            /regex-domain/##+js(set, x, true)
            example.com#@#+js(nobab)
            """.trimIndent()
        )
        assertEquals(4, set.stats.unsupported)
        assertEquals(0, set.stats.scriptletRules)
        assertTrue(set.scriptlets.isEmpty)
    }

    /** The one scriptlets.js both apps use: the build copies it into the app's assets. */
    private fun libraryText(): String =
        File("../../src/Dungaw.Core/Shield/scriptlets.js").takeIf { it.isFile }?.readText()
            ?: error("scriptlets.js not found from ${File(".").absolutePath}")

    @Test
    fun the_library_has_every_scriptlet_the_parser_accepts() {
        val library = libraryText()
        assertTrue(library.startsWith("//"))
        for (name in ScriptletFilters.supported)
            assertTrue(name, library.contains("'$name'(") || library.contains("'$name':"))
    }

    @Test
    fun the_script_for_a_host_calls_the_library_with_its_scriptlets() {
        val before = ScriptletFilters.library
        try {
            ScriptletFilters.library = "function (calls) {}"
            val set = lists("example.com##+js(set, ads\"</script>, 'a, b')")
            assertEquals(
                "(function (calls) {})([[\"set-constant\",\"ads\\\"\\u003c/script\\u003e\",\"a, b\"]]);\n",
                set.scriptlets.scriptFor("www.example.com"),
            )
            assertEquals("", set.scriptlets.scriptFor("other.example"))
        } finally {
            ScriptletFilters.library = before
        }
    }
}
