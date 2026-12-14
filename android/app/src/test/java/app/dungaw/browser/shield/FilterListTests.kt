package app.dungaw.browser.shield

import org.junit.Assert.assertEquals
import org.junit.Test
import java.net.URI

class FilterListTests {
    private val list = URI("https://ublockorigin.github.io/uAssets/filters/filters.txt")

    private fun files(files: Map<String, String>): (URI) -> String? = { uri -> files[uri.toString()] }

    private fun lines(text: String) = text.split('\n').filter { it.isNotEmpty() }

    @Test
    fun includes_are_replaced_by_their_files() {
        val text = FilterLists.preprocess(
            "||top.example^\n!#include filters-2024.txt\n||end.example^", list,
            files(mapOf("https://ublockorigin.github.io/uAssets/filters/filters-2024.txt" to "||inside.example^\n##.ad")),
        )
        assertEquals(listOf("||top.example^", "||inside.example^", "##.ad", "||end.example^"), lines(text))
    }

    @Test
    fun includes_go_three_deep_and_only_beside_the_list() {
        val files = mapOf(
            "https://ublockorigin.github.io/uAssets/filters/a.txt" to "a\n!#include b.txt",
            "https://ublockorigin.github.io/uAssets/filters/b.txt" to "b\n!#include c.txt",
            "https://ublockorigin.github.io/uAssets/filters/c.txt" to "c\n!#include d.txt",
            "https://ublockorigin.github.io/uAssets/filters/d.txt" to "d",
            "https://elsewhere.example/x.txt" to "x",
        )
        val text = FilterLists.preprocess("!#include a.txt\n!#include https://elsewhere.example/x.txt", list, files(files))
        assertEquals(listOf("a", "b", "c"), lines(text))
    }

    @Test
    fun conditions_are_read_as_ublock_on_chromium() {
        val text = FilterLists.preprocess(
            """
            always
            !#if env_mobile
            mobile
            !#endif
            !#if env_chromium
            chromium
            !#else
            not-chromium
            !#endif
            !#if !env_firefox && ext_ublock
            ublock-not-firefox
            !#endif
            !#if env_safari || env_edge
            safari-or-edge
            !#endif
            !#if env_firefox
            !#if env_chromium
            nested-in-false
            !#endif
            !#endif
            end
            """.trimIndent(),
            list, files(emptyMap()),
        )
        assertEquals(
            listOf("always", "chromium", "ublock-not-firefox", "safari-or-edge", "end"),
            lines(text).map { it.trim() },
        )
    }
}
