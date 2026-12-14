package app.dungaw.ui.theme

import androidx.compose.ui.text.PlatformTextStyle
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.LineHeightStyle
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.sp
import app.dungaw.R

/** Satoshi, the desktop app's typeface: one variable file, five weights. */
val Satoshi = FontFamily(
    Font(R.font.satoshi, FontWeight.Normal),
    Font(R.font.satoshi, FontWeight.Medium),
    Font(R.font.satoshi, FontWeight.SemiBold),
    Font(R.font.satoshi, FontWeight.Bold),
    Font(R.font.satoshi, FontWeight.Black),
)

private fun style(size: Int, line: Int, weight: FontWeight, tracking: Float): TextStyle = TextStyle(
    fontFamily = Satoshi,
    fontSize = size.sp,
    lineHeight = line.sp,
    fontWeight = weight,
    letterSpacing = TextUnit(tracking, androidx.compose.ui.unit.TextUnitType.Sp),
    // Text boxes are exactly their line height.
    platformStyle = PlatformTextStyle(includeFontPadding = false),
    lineHeightStyle = LineHeightStyle(LineHeightStyle.Alignment.Center, LineHeightStyle.Trim.None),
)

/** Big text is bold and drawn slightly tight; small text sits at neutral spacing. */
object Type {
    val Display = style(38, 44, FontWeight.Bold, -0.6f)
    /** The large page title: Tabs, Settings, Library. */
    val LargeTitle = style(34, 41, FontWeight.Bold, -0.5f)
    val Headline = style(28, 34, FontWeight.Bold, -0.3f)
    /** Section header. */
    val Section = style(22, 28, FontWeight.Bold, -0.25f)
    val TitleLarge = style(20, 25, FontWeight.Bold, -0.2f)
    /** A row's or card's title. */
    val Title = style(17, 22, FontWeight.SemiBold, -0.2f)
    /** Button and chip labels. */
    val Label = style(15, 20, FontWeight.SemiBold, -0.1f)
    val Emphasis = style(15, 20, FontWeight.SemiBold, -0.1f)
    /** Running text, list-row and settings-row titles. */
    val Body = style(16, 22, FontWeight.Medium, -0.1f)
    /** A row's second line, values at a row's end. */
    val BodySmall = style(14, 19, FontWeight.Medium, 0f)
    /** Settings-row notes, footnotes, captions. */
    val Caption = style(12, 16, FontWeight.Medium, 0f)
    /** Settings section headers, in capitals. */
    val Overline = style(13, 18, FontWeight.SemiBold, 0.6f)
    val Badge = style(11, 13, FontWeight.Bold, 0.1f)
}
