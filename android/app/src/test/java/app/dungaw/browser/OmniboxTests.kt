package app.dungaw.browser

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class OmniboxTests {
    private val ddg = Omnibox.engineById("duckduckgo")

    @Test
    fun addresses() {
        val cases = listOf(
            "example.com" to "https://example.com",
            "  example.com/path?q=1  " to "https://example.com/path?q=1",
            "https://example.com" to "https://example.com",
            "localhost:3000" to "http://localhost:3000",
            "localhost" to "http://localhost",
            "app.localhost:5173/x" to "http://app.localhost:5173/x",
            "192.168.1.1" to "http://192.168.1.1",
            "8.8.8.8" to "https://8.8.8.8",
            "about:blank" to "about:blank",
            "bbc.co.uk" to "https://bbc.co.uk",
            "xn--bcher-kva.example" to "https://xn--bcher-kva.example",
            "deno.land" to "https://deno.land",
            "example.com:8080" to "https://example.com:8080",
        )
        for ((typed, expected) in cases) assertEquals(typed, expected, Omnibox.resolve(typed, ddg))
    }

    @Test
    fun searches() {
        val cases = listOf("how to bake bread", "node.js", "readme.md", "3.5", "weather", "c#", "name@example.com")
        for (typed in cases) assertEquals(typed, ddg.urlFor(typed.trim()), Omnibox.resolve(typed, ddg))
    }

    @Test
    fun empty_is_nothing() = assertNull(Omnibox.resolve("   ", ddg))

    @Test
    fun search_words_are_escaped() =
        assertEquals("https://duckduckgo.com/?q=a%26b%20c", Omnibox.resolve("a&b c", ddg))

    @Test
    fun display_is_readable_but_keeps_meaningful_escapes() {
        val cases = listOf(
            "https://example.com/" to "https://example.com",
            "https://example.com/a/" to "https://example.com/a/",
            "https://duckduckgo.com/?q=windows%20webview2" to "https://duckduckgo.com/?q=windows webview2",
            "https://duckduckgo.com/?q=a%26b%20c" to "https://duckduckgo.com/?q=a%26b c",
            "https://fr.wikipedia.org/wiki/%C3%89t%C3%A9" to "https://fr.wikipedia.org/wiki/Été",
            "https://x.example/%2F%3F%23%25" to "https://x.example/%2F%3F%23%25",
            "https://x.example/%E2%80%AEevil" to "https://x.example/%E2%80%AEevil",
            "https://x.example/%ZZ%4" to "https://x.example/%ZZ%4",
            "https://x.example/%FF" to "https://x.example/%FF",
        )
        for ((url, shown) in cases) assertEquals(url, shown, Omnibox.display(url))
    }

    @Test
    fun minimal_shows_only_the_site() {
        val cases = listOf(
            "https://github.com/jaysix06/dungaw/releases/tag/v1.0.0" to "github.com",
            "https://www.example.com/a?b=c#d" to "example.com",
            "https://docs.github.com/en" to "docs.github.com",
            "http://localhost:5173/app" to "localhost:5173",
            "https://example.com:443/" to "example.com",
            "file:///C:/notes/a.txt" to "file:///C:/notes/a.txt",
            "about:blank" to "about:blank",
        )
        for ((url, shown) in cases) assertEquals(url, shown, Omnibox.minimal(url))
    }

    @Test
    fun a_shown_address_submits_back_to_the_same_page() {
        val url = "https://duckduckgo.com/?q=a%26b%20c"
        assertEquals(url, Omnibox.resolve(Omnibox.display(url), ddg))
    }
}
