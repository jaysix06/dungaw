package app.dungaw.ui.theme

import androidx.compose.runtime.Immutable
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.ui.graphics.Color

/**
 * The interface is monochrome: a grey ladder and grey type. Colour comes only from the
 * page itself (its own theme colour, its icon). Two fixed colours mean something: green
 * is the blocker's and nothing else's, red is for what can't be undone.
 */
@Immutable
data class DungawColors(
    val dark: Boolean,
    /** The ground behind everything. */
    val background: Color,
    /** Groups and cards on the ground. */
    val surface: Color,
    val surfaceHigh: Color,
    val surfaceHighest: Color,
    /** Titles, anything the eye lands on first. */
    val label: Color,
    /** A row's second line, metadata, captions. */
    val secondaryLabel: Color,
    /** Placeholders, disabled rows, timestamps. */
    val tertiaryLabel: Color,
    /** Hairlines between rows. */
    val separator: Color,
    /** Behind chips, fields, round icon buttons and tonal buttons. */
    val controlFill: Color,
    /** The chosen option among several: a soft fill, never an accent bar. */
    val selectedFill: Color,
    /** A pressed row or button. */
    val pressedFill: Color,
    /** The one filled thing on a surface, and the ink on it. */
    val primary: Color,
    val onPrimary: Color,
    /** The blocker's green: the shield, its switch. Never a general highlight. */
    val shield: Color,
    val destructive: Color,
    val scrim: Color,
    /** Chrome floating over pages: the address bar, the tabs dock. */
    val barFill: Color,
    /** Sheets, menus, suggestions, alerts: text is read straight off these. */
    val popupFill: Color,
    val glassEdge: Color,
    val glassRim: Color,
    val glassSheen: Color,
    val shadow: Color,
    /** The site's own colour, made to read here; transparent while there is none. For the wash, the rim and the loading line only. */
    val accent: Color = Color.Transparent,
)

private val White = Color(0xFFFAFAFA)
private val Ink = Color(0xFF111111)

val DarkColors = DungawColors(
    dark = true,
    background = Color(0xFF000000),
    surface = Color(0xFF1C1C1E),
    surfaceHigh = Color(0xFF2C2C2E),
    surfaceHighest = Color(0xFF3A3A3C),
    label = White,
    secondaryLabel = Color(0xFF8E8E93),
    tertiaryLabel = White.copy(alpha = 0.32f),
    separator = Color(0xFF38383A),
    controlFill = White.copy(alpha = 0.10f),
    selectedFill = White.copy(alpha = 0.12f),
    pressedFill = White.copy(alpha = 0.08f),
    primary = White,
    onPrimary = Ink,
    shield = Color(0xFF6FD0A2),
    destructive = Color(0xFFFF453A),
    scrim = Color.Black.copy(alpha = 0.40f),
    barFill = Color(0xFF1E1E20).copy(alpha = 0.90f),
    popupFill = Color(0xFF1C1C1E).copy(alpha = 0.97f),
    glassEdge = Color.White.copy(alpha = 0.10f),
    glassRim = Color.White.copy(alpha = 0.34f),
    glassSheen = Color.White.copy(alpha = 0.07f),
    shadow = Color.Black,
)

val LightColors = DungawColors(
    dark = false,
    background = Color(0xFFEFEFF1),
    surface = Color(0xFFFFFFFF),
    surfaceHigh = Color(0xFFE5E5EA),
    surfaceHighest = Color(0xFFD1D1D6),
    label = Ink,
    secondaryLabel = Color(0xFF6E6E73),
    tertiaryLabel = Ink.copy(alpha = 0.32f),
    separator = Color(0xFFD1D1D6),
    controlFill = Ink.copy(alpha = 0.06f),
    selectedFill = Ink.copy(alpha = 0.07f),
    pressedFill = Ink.copy(alpha = 0.06f),
    primary = Color(0xFF1D1D1F),
    onPrimary = Color.White,
    shield = Color(0xFF2F7D5B),
    destructive = Color(0xFFFF3B30),
    scrim = Color.Black.copy(alpha = 0.22f),
    barFill = Color(0xFFFBFBFC).copy(alpha = 0.94f),
    popupFill = Color(0xFFF6F6F7).copy(alpha = 0.98f),
    glassEdge = Color.Black.copy(alpha = 0.07f),
    glassRim = Color.White.copy(alpha = 0.95f),
    glassSheen = Color.White.copy(alpha = 0.55f),
    shadow = Color(0xFF13252F),
)

val LocalColors = compositionLocalOf { DarkColors }
