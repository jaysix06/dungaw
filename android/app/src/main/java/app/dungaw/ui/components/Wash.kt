package app.dungaw.ui.components

import android.os.PowerManager
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.runtime.Composable
import androidx.compose.runtime.State
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.platform.LocalContext
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Oklch
import kotlin.math.PI
import kotlin.math.max
import kotlin.math.sin

/** True inside a page drawn over the wash: its groups take a veil, so the colour shows through. */
val LocalWashed = staticCompositionLocalOf { false }

private class Blob(val ax: Int, val ay: Int, val px: Float, val py: Float)

// Whole-number speeds, so each path joins up and the 36 s loop has no seam.
private val Blobs = listOf(Blob(1, 2, 0.0f, 0.3f), Blob(2, 1, 2.1f, 1.2f), Blob(1, 3, 4.2f, 2.5f))

/**
 * The page's ground in the site's colour: the background, with three soft blobs of the
 * accent (the accent, the accent at 70 %, and a companion hue turned 28°) drifting on their
 * own paths over 36 s. It stands still with Remove animations on or in battery saver, and is
 * plain background when there's no site colour. [shown] fades it with its page.
 */
@Composable
fun Modifier.washed(shown: () -> Float = { 1f }): Modifier {
    val c = LocalColors.current
    val accent = c.accent
    if (accent.alpha == 0f) return drawBehind { drawRect(c.background.copy(alpha = c.background.alpha * shown())) }
    val context = LocalContext.current
    val reduced = LocalReducedMotion.current
    val still = reduced || remember { context.getSystemService(PowerManager::class.java)?.isPowerSaveMode == true }
    val time: State<Float> = if (still) {
        remember { mutableFloatStateOf(0.18f) }
    } else {
        rememberInfiniteTransition(label = "wash").animateFloat(0f, 1f, infiniteRepeatable(tween(36_000, easing = LinearEasing)), label = "wash")
    }
    val companion = remember(accent) {
        val o = Oklch.of(accent.copy(alpha = 1f).toArgb())
        Color(Oklch(o.l * 0.85, o.c, (o.h + 28) % 360).toArgb())
    }
    val strength = if (c.dark) 0.22f else 0.16f
    val colours = listOf(accent.copy(alpha = 1f), accent.copy(alpha = 0.7f), companion)
    return drawBehind {
        val a = shown()
        drawRect(c.background.copy(alpha = c.background.alpha * a))
        val t = time.value
        val r = max(size.width, size.height) * 0.48f
        Blobs.forEachIndexed { i, b ->
            val centre = Offset(
                size.width * (0.5f + 0.38f * sin(2 * PI.toFloat() * b.ax * t + b.px)),
                size.height * (0.5f + 0.34f * sin(2 * PI.toFloat() * b.ay * t + b.py)),
            )
            val col = colours[i]
            val alpha = col.alpha * strength * accent.alpha * a
            drawCircle(Brush.radialGradient(listOf(col.copy(alpha = alpha), col.copy(alpha = 0f)), centre, r), r, centre)
        }
    }
}
