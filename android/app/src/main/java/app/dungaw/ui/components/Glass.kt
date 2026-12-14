package app.dungaw.ui.components

import androidx.compose.foundation.background
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.addOutline
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import app.dungaw.ui.theme.DungawColors

/**
 * Which layer a surface belongs to decides its material.
 *
 * A browser's pages are a WebView, which can't be recorded for glass to sample (it would draw
 * twice and blink), so Dungaw's glass is the light-glass recipe: the glass fill, a sheen
 * along the top, a rim lit at the corners and a hairline edge, without a live blur.
 */
enum class Layer {
    /** Chrome floating over pages: the address bar, the tabs dock. */
    Bar,
    /** Sheets, menus, suggestions, alerts: text is read straight off them, so they're denser. */
    Popup,
    /** A control lying on a page: round buttons, the segmented track, tonal buttons. */
    Control,
}

fun DungawColors.fill(layer: Layer): Color = when (layer) {
    Layer.Bar -> barFill
    Layer.Popup -> popupFill
    Layer.Control -> controlFill
}

/**
 * Draws [layer]'s material in [shape]: shadow, fill, sheen, then the content, then the rim
 * (bright at the top-left and bottom-right corners, fading along the sides) and the edge.
 */
fun Modifier.glass(
    shape: Shape,
    colors: DungawColors,
    layer: Layer,
    elevation: Dp = when (layer) {
        Layer.Bar -> 18.dp
        Layer.Popup -> 0.dp
        Layer.Control -> 0.dp
    },
): Modifier {
    val sheen = colors.glassSheen
    val rim = if (layer == Layer.Control) colors.glassRim.copy(alpha = colors.glassRim.alpha * 0.4f) else colors.glassRim
    val edge = colors.glassEdge
    val shadowColor = colors.shadow.copy(alpha = if (colors.dark) 0.55f else 0.22f)
    return this
        .then(if (elevation > 0.dp) Modifier.shadow(elevation, shape, clip = false, ambientColor = shadowColor, spotColor = shadowColor) else Modifier)
        .clip(shape)
        .background(colors.fill(layer), shape)
        .drawWithCache {
            val outline = shape.createOutline(size, layoutDirection, this)
            val path = Path().apply { addOutline(outline) }
            val sheenBrush = Brush.verticalGradient(
                0f to sheen,
                0.35f to sheen.copy(alpha = sheen.alpha * 0.2f),
                0.6f to Color.Transparent,
            )
            val rimBrush = Brush.linearGradient(
                0f to rim,
                0.32f to rim.copy(alpha = rim.alpha * 0.12f),
                0.68f to rim.copy(alpha = rim.alpha * 0.12f),
                1f to rim.copy(alpha = rim.alpha * 0.6f),
                start = Offset.Zero,
                end = Offset(size.width, size.height),
            )
            // Clipped to the shape, a stroke shows only its inner half: draw it twice as wide.
            val hairline = Stroke(width = 1.dp.toPx())
            onDrawWithContent {
                drawPath(path, sheenBrush)
                drawContent()
                drawPath(path, edge, style = hairline)
                drawPath(path, rimBrush, style = hairline)
            }
        }
}
