package app.dungaw.browser

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class UpdatesTest {
    @Test fun laterPatchIsNewer() = assertTrue(isNewerVersion("1.0.1", "1.0.0"))
    @Test fun numbersCompareAsNumbers() = assertTrue(isNewerVersion("1.10.0", "1.9.2"))
    @Test fun sameIsNotNewer() = assertFalse(isNewerVersion("1.0.0", "1.0.0"))
    @Test fun olderIsNotNewer() = assertFalse(isNewerVersion("0.9.9", "1.0.0"))
    @Test fun missingPartsCountAsZero() = assertFalse(isNewerVersion("1.0", "1.0.0"))

    @Test fun notesAreTheListItemsInPlainWords() = assertEquals(
        listOf("Can be your default browser. Settings › Default browser asks Android.", "Links open in a new tab."),
        releaseNotes(
            """
            The first public build.

            - **Can be your default browser.** Settings › Default browser asks Android.
            * Links open in a [new tab](https://example.com/tabs).

            To install, download the APK.
            """.trimIndent(),
        ),
    )

    @Test fun notesStopAtFive() = assertEquals(5, releaseNotes((1..8).joinToString("\n") { "- Item $it" }).size)

    @Test fun noListMeansNoNotes() = assertEquals(emptyList<String>(), releaseNotes("Just a paragraph."))
}
