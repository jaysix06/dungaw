package app.dungaw.ui.theme

import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.ui.unit.dp

/** Every gap is one of these: a 4 dp ladder. */
object Space {
    val S1 = 4.dp
    val S2 = 8.dp
    val S3 = 12.dp
    /** The page gutter and the bar gutter: content and floating bars share one inset. */
    val S4 = 16.dp
    val S5 = 20.dp
    val S6 = 24.dp
    val S8 = 32.dp
    val S12 = 48.dp
}

/** The larger the surface, the rounder. */
object Corner {
    val Small = 6.dp
    val Art = 8.dp
    val Control = 10.dp
    val Card = 12.dp
    val Row = 14.dp
    val Tile = 16.dp
    val Group = 18.dp
    val Panel = 20.dp
    val Popup = 24.dp
    val Sheet = 28.dp
    /** Corners between rows of a grouped list. */
    val Inner = 4.dp
}

object Shapes {
    val Pill = RoundedCornerShape(50)
    val Card = RoundedCornerShape(Corner.Card)
    val Tile = RoundedCornerShape(Corner.Tile)
    val Panel = RoundedCornerShape(Corner.Panel)
    val Sheet = RoundedCornerShape(topStart = Corner.Sheet, topEnd = Corner.Sheet)
    val Alert = RoundedCornerShape(Corner.Sheet)
}

object Size {
    /** Minimum touch target, whatever the glyph inside. */
    val Touch = 48.dp
    /** The visible circle of an icon button inside its 48 dp target. */
    val ControlVisual = 40.dp
    /** The address bar, its circles and the tabs dock. */
    val Bar = 52.dp
    /** The bar tucked away to a small pill with the site's icon. */
    val BarFolded = 28.dp
    val ButtonLarge = 56.dp
    val ButtonMedium = 48.dp
    val Chip = 34.dp
    val Field = 46.dp
    val Icon = 24.dp
    val IconSmall = 20.dp
    val IconTiny = 16.dp
    val SiteTile = 40.dp
    val SettingsRow = 52.dp
    val IconSlot = 30.dp
    val Hairline = 0.5.dp
    val Grabber = 36.dp
    /** Floating bars stop here and centre on wide windows. */
    val BarMaxWidth = 440.dp
    val SheetMaxWidth = 560.dp
    val PageMaxWidth = 720.dp
    val AlertWidth = 320.dp
}
