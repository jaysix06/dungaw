package app.dungaw.browser

import android.content.Intent
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class DefaultBrowserTest {
    @Test fun linkOpens() =
        assertEquals("https://example.com/a", incomingAddress(Intent.ACTION_VIEW, "https://example.com/a", null, null))

    @Test fun otherSchemesAreLeftAlone() =
        assertNull(incomingAddress(Intent.ACTION_VIEW, "mailto:someone@example.com", null, null))

    @Test fun webSearchIsTheQuery() =
        assertEquals("weather today", incomingAddress(Intent.ACTION_WEB_SEARCH, null, " weather today ", null))

    @Test fun sharedTextOpensItsLink() =
        assertEquals("https://example.com/page", incomingAddress(Intent.ACTION_SEND, null, null, "Look at this (https://example.com/page)."))

    @Test fun sharedTextWithoutALinkIsSearched() =
        assertEquals("a phrase to look up", incomingAddress(Intent.ACTION_SEND, null, null, "a phrase to look up"))

    @Test fun emptyShareIsIgnored() = assertNull(incomingAddress(Intent.ACTION_SEND, null, null, "  "))

    @Test fun otherActionsAreIgnored() = assertNull(incomingAddress(Intent.ACTION_MAIN, "https://example.com", null, null))
}
