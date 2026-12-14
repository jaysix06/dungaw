package app.dungaw.browser

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class UpdatesTest {
    @Test fun laterPatchIsNewer() = assertTrue(isNewerVersion("1.0.1", "1.0.0"))
    @Test fun numbersCompareAsNumbers() = assertTrue(isNewerVersion("1.10.0", "1.9.2"))
    @Test fun sameIsNotNewer() = assertFalse(isNewerVersion("1.0.0", "1.0.0"))
    @Test fun olderIsNotNewer() = assertFalse(isNewerVersion("0.9.9", "1.0.0"))
    @Test fun missingPartsCountAsZero() = assertFalse(isNewerVersion("1.0", "1.0.0"))
}
