package app.dungaw.ui

import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.paint
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.addPathNodes
import androidx.compose.ui.graphics.vector.rememberVectorPainter
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import app.dungaw.ui.theme.Size

/**
 * Dungaw's glyphs: one line weight, round ends, drawn on a 24 grid. Kept here as paths so
 * the app carries no icon library.
 */
object Glyphs {
    private fun glyph(name: String, vararg strokes: String, fills: List<String> = emptyList(), weight: Float = 1.7f): ImageVector =
        ImageVector.Builder(name, 24.dp, 24.dp, 24f, 24f).apply {
            strokes.forEach {
                addPath(
                    pathData = addPathNodes(it),
                    stroke = SolidColor(Color.Black),
                    strokeLineWidth = weight,
                    strokeLineCap = StrokeCap.Round,
                    strokeLineJoin = StrokeJoin.Round,
                )
            }
            fills.forEach { addPath(pathData = addPathNodes(it), fill = SolidColor(Color.Black)) }
        }.build()

    private fun dot(x: Float, y: Float, r: Float) = "M${x - r},$y a$r,$r 0 1,0 ${2 * r},0 a$r,$r 0 1,0 ${-2 * r},0 Z"

    val Back = glyph("back", "M15,5 L8,12 L15,19")
    val Forward = glyph("forward", "M9,5 L16,12 L9,19")
    val ChevronRight = glyph("chevron", "M9.5,6 L15.5,12 L9.5,18", weight = 2f)
    val ChevronDown = glyph("down", "M6,9.5 L12,15.5 L18,9.5", weight = 2f)
    val Reload = glyph("reload", "M19.5,12 A7.5,7.5 0 1,1 16.82,6.25", "M16.5,2.7 L16.82,6.25 L13.2,6.55")
    val Share = glyph(
        "share",
        "M12,3.5 V14.5", "M8,7.5 L12,3.5 L16,7.5",
        "M8.5,10.5 H7.5 A2,2 0 0,0 5.5,12.5 V18.5 A2,2 0 0,0 7.5,20.5 H16.5 A2,2 0 0,0 18.5,18.5 V12.5 A2,2 0 0,0 16.5,10.5 H15.5",
    )
    val Shield = glyph("shield", "M12,3 L19,5.8 V11.2 C19,15.6 16.1,19.2 12,21 C7.9,19.2 5,15.6 5,11.2 V5.8 Z")
    val ShieldOff = glyph("shield-off", "M12,3 L19,5.8 V11.2 C19,15.6 16.1,19.2 12,21 C7.9,19.2 5,15.6 5,11.2 V5.8 Z", "M4,4 L20,20")
    val ShieldOn = glyph(
        "shield-on",
        "M12,3 L19,5.8 V11.2 C19,15.6 16.1,19.2 12,21 C7.9,19.2 5,15.6 5,11.2 V5.8 Z",
        "M8.8,12 L11.1,14.3 L15.4,9.6",
    )
    val Lock = glyph(
        "lock",
        "M8,10.5 V8 A4,4 0 0,1 16,8 V10.5",
        "M7,10.5 H17 A1.5,1.5 0 0,1 18.5,12 V18.5 A1.5,1.5 0 0,1 17,20 H7 A1.5,1.5 0 0,1 5.5,18.5 V12 A1.5,1.5 0 0,1 7,10.5 Z",
    )
    val Unlocked = glyph(
        "unlocked",
        "M8,10.5 V8 A4,4 0 0,1 15.6,6.3",
        "M7,10.5 H17 A1.5,1.5 0 0,1 18.5,12 V18.5 A1.5,1.5 0 0,1 17,20 H7 A1.5,1.5 0 0,1 5.5,18.5 V12 A1.5,1.5 0 0,1 7,10.5 Z",
    )
    val More = glyph("more", fills = listOf(dot(5.5f, 12f, 1.6f), dot(12f, 12f, 1.6f), dot(18.5f, 12f, 1.6f)))
    val Plus = glyph("plus", "M12,5 V19", "M5,12 H19", weight = 2f)
    val Close = glyph("close", "M7,7 L17,17", "M17,7 L7,17", weight = 2f)
    val Search = glyph("search", "M17,10.5 A6.5,6.5 0 1,1 4,10.5 A6.5,6.5 0 1,1 17,10.5 Z", "M15.3,15.3 L20,20")
    private const val STAR =
        "M12,3.8 L14.4,9.1 L20.1,9.7 L15.8,13.6 L17,19.3 L12,16.4 L7,19.3 L8.2,13.6 L3.9,9.7 L9.6,9.1 Z"
    val Star = glyph("star", STAR)
    val StarFilled = glyph("star-filled", STAR, fills = listOf(STAR))
    val Clock = glyph("clock", "M20.5,12 A8.5,8.5 0 1,1 3.5,12 A8.5,8.5 0 1,1 20.5,12 Z", "M12,7.5 V12 L15,14")
    val Settings = glyph(
        "settings",
        "M4,8 H6.6", "M11.4,8 H20", "M4,16 H12.6", "M17.4,16 H20",
        "M11.2,8 A2.2,2.2 0 1,1 6.8,8 A2.2,2.2 0 1,1 11.2,8 Z",
        "M17.2,16 A2.2,2.2 0 1,1 12.8,16 A2.2,2.2 0 1,1 17.2,16 Z",
    )
    val Private = glyph("private", "M19.5,14.6 A7.8,7.8 0 1,1 9.4,4.5 A6.3,6.3 0 0,0 19.5,14.6 Z")
    val Check = glyph("check", "M5.5,12.5 L10,17 L18.5,7.5", weight = 2.1f)
    val Globe = glyph(
        "globe",
        "M20.5,12 A8.5,8.5 0 1,1 3.5,12 A8.5,8.5 0 1,1 20.5,12 Z",
        "M3.5,12 H20.5",
        "M12,3.5 C9.4,6 9.4,18 12,20.5 C14.6,18 14.6,6 12,3.5 Z",
    )
    val Reader = glyph(
        "reader",
        "M4,5.5 C6.5,4.8 9.5,5 12,6.6 C14.5,5 17.5,4.8 20,5.5 V18.5 C17.5,17.8 14.5,18 12,19.6 C9.5,18 6.5,17.8 4,18.5 Z",
        "M12,6.6 V19.6",
    )
    val Trash = glyph("trash", "M4.5,7 H19.5", "M9.5,7 V4.8 H14.5 V7", "M6.5,7 L7.4,19.5 H16.6 L17.5,7")
    val Desktop = glyph(
        "desktop",
        "M5,5 H19 A1.5,1.5 0 0,1 20.5,6.5 V15 A1.5,1.5 0 0,1 19,16.5 H5 A1.5,1.5 0 0,1 3.5,15 V6.5 A1.5,1.5 0 0,1 5,5 Z",
        "M9,20 H15", "M12,16.5 V20",
    )
    val Moon = Private
    val Sleep = glyph("sleep", "M20.5,12 A8.5,8.5 0 1,1 3.5,12 A8.5,8.5 0 1,1 20.5,12 Z", "M9.5,9.5 H14.5 L9.5,14.5 H14.5")
    val Location = glyph("location", "M12,21 C12,21 18.5,14.8 18.5,10 A6.5,6.5 0 0,0 5.5,10 C5.5,14.8 12,21 12,21 Z", "M14.2,10 A2.2,2.2 0 1,1 9.8,10 A2.2,2.2 0 1,1 14.2,10 Z")
    val Camera = glyph(
        "camera",
        "M5,7 H14 A1.5,1.5 0 0,1 15.5,8.5 V15.5 A1.5,1.5 0 0,1 14,17 H5 A1.5,1.5 0 0,1 3.5,15.5 V8.5 A1.5,1.5 0 0,1 5,7 Z",
        "M15.5,10.5 L20.5,8 V16 L15.5,13.5",
    )
    val ChevronUp = glyph("up", "M6,14.5 L12,8.5 L18,14.5", weight = 2f)
    val Download = glyph("download", "M12,4 V15", "M7.5,10.5 L12,15 L16.5,10.5", "M5,19.5 H19")
    val Copy = glyph("copy", "M9,9 H19 V19 H9 Z", "M15,9 V5 H5 V15 H9")
    val Pause = glyph("pause", "M9,6 V18", "M15,6 V18", weight = 2.2f)
    val Play = glyph("play", fills = listOf("M8,5.5 L18.5,12 L8,18.5 Z"))
    val File = glyph("file", "M13.5,3.5 H6.5 V20.5 H17.5 V7.5 Z", "M13.5,3.5 V7.5 H17.5")
    val Find = glyph("find", "M15,10.5 A5,5 0 1,1 5,10.5 A5,5 0 1,1 15,10.5 Z", "M13.6,14.1 L17,17.5", "M14,20 H20")
    val Image = glyph("image", "M4,5.5 H20 V18.5 H4 Z", "M4,16 L9,11 L13,15 L15.5,12.5 L20,17")
    val Link = glyph("link", "M10,14 L14,10", "M11,7 L12.8,5.2 A3.4,3.4 0 0,1 18.8,11.2 L17,13", "M13,17 L11.2,18.8 A3.4,3.4 0 0,1 5.2,12.8 L7,11")
    val Warning = glyph("warning", "M12,4 L21,19.5 H3 Z", "M12,10 V13.8", "M12,16.8 V16.9", weight = 1.8f)
    val Update = glyph("update", "M12,20 V9", "M7.5,13.5 L12,9 L16.5,13.5", "M5,4.5 H19")
    val Bell = glyph("bell", "M6,16.5 V11 A6,6 0 0,1 18,11 V16.5 L19.5,18 H4.5 Z", "M10,20.5 H14")
}

/** A glyph in the ink it's given. Icon-only buttons name their action for screen readers. */
@Composable
fun Glyph(
    vector: ImageVector,
    tint: Color,
    modifier: Modifier = Modifier,
    size: Dp = Size.Icon,
    description: String? = null,
) {
    val painter = rememberVectorPainter(vector)
    val semantics = if (description != null) Modifier.semantics { contentDescription = description } else Modifier
    androidx.compose.foundation.layout.Box(
        modifier
            .then(semantics)
            .size(size)
            .paint(painter, colorFilter = ColorFilter.tint(tint)),
    )
}
