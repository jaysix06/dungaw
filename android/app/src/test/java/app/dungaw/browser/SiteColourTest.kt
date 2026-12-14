package app.dungaw.browser

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.toArgb
import app.dungaw.ui.theme.DarkColors
import app.dungaw.ui.theme.LightColors
import app.dungaw.ui.theme.Oklch
import app.dungaw.ui.theme.contrast
import app.dungaw.ui.theme.tinted
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

class SiteColourTest {
    private val red = 0xFFFF0033.toInt()
    private val white = 0xFFFFFFFF.toInt()
    private val clear = 0x00000000
    private val grey = 0xFF606060.toInt()

    private fun hue(argb: Int) = Oklch.of(argb).h

    private fun icon(vararg parts: Pair<Int, Int>) = parts.flatMap { (colour, n) -> List(n) { colour } }.toIntArray()

    @Test fun oklchRoundTrips() {
        for (c in listOf(red, white, grey, 0xFF1A73E8.toInt(), 0xFF1DB954.toInt(), 0xFFFFD400.toInt())) {
            assertEquals(c, Oklch.of(c).toArgb())
        }
    }

    @Test fun outOfGamutColoursArePulledIn() {
        val argb = Oklch(0.5, 0.4, 140.0).toArgb()
        assertTrue(Oklch.of(argb).c < 0.4)
    }

    @Test fun aRedMarkOnWhiteIsRed() {
        val accent = SiteColour.iconAccent(icon(white to 600, red to 300, clear to 100))
        assertNotNull(accent)
        assertEquals(hue(red), hue(accent!!), 3.0)
    }

    @Test fun aGreyMarkHasNoColour() = assertNull(SiteColour.iconAccent(icon(white to 500, grey to 400, 0xFF000000.toInt() to 100)))

    @Test fun aSpeckLosesToTheColourTheMarkIsMadeOf() {
        val blue = 0xFF1A73E8.toInt()
        val accent = SiteColour.iconAccent(icon(blue to 500, red to 20, white to 480))!!
        assertEquals(hue(blue), hue(accent), 3.0)
    }

    @Test fun aSpeckAloneIsNoColour() = assertNull(SiteColour.iconAccent(icon(white to 990, red to 10)))

    @Test fun aColourfulThemeColourComesFirst() {
        val green = 0xFF1DB954.toInt()
        assertEquals(green, SiteColour.seed(green, red))
    }

    @Test fun aGreyThemeColourGivesWayToTheIcon() = assertEquals(red, SiteColour.seed(0xFF0F0F0F.toInt(), red))

    @Test fun nothingColourfulMeansNoSeed() = assertNull(SiteColour.seed(white, null))

    @Test fun greyGivesTheBaseThemeBack() {
        assertSame(DarkColors, tinted(DarkColors, grey))
        assertSame(LightColors, tinted(LightColors, null))
    }

    @Test fun textReadsOnEveryTintedPalette() {
        val seeds = listOf(0xFF8B0000.toInt(), 0xFFFFF59D.toInt(), 0xFF1DB954.toInt(), red, 0xFF1A73E8.toInt())
        for (seed in seeds) for (base in listOf(DarkColors, LightColors)) {
            val p = tinted(base, seed)
            for (ground in listOf(p.background, p.surface)) {
                assertTrue("label on $seed", contrast(p.label.toArgb(), ground.toArgb()) >= 7.0)
                assertTrue("secondary on $seed", contrast(p.secondaryLabel.toArgb(), ground.toArgb()) >= 4.5)
            }
        }
    }

    @Test fun theTintKeepsTheSeedsHue() {
        val p = tinted(DarkColors, red)
        assertEquals(hue(red), Oklch.of(p.background.toArgb()).h, 6.0)
        assertTrue(p.accent.alpha > 0f)
        assertEquals(DarkColors.shield, p.shield)
        assertEquals(DarkColors.primary, p.primary)
    }

    @Test fun darkStaysDarkAndLightStaysLight() {
        assertTrue(Oklch.of(tinted(DarkColors, red).background.toArgb()).l < 0.2)
        assertTrue(Oklch.of(tinted(LightColors, red).background.toArgb()).l > 0.93)
        assertEquals(Color.Transparent, DarkColors.accent)
    }
}
