package app.dungaw.ui.components

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.PressInteraction
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import app.dungaw.ui.theme.Corner
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

/**
 * How far a press has gone, 0 to 1, driven by the press events rather than by "is pressed":
 * a quick tap is a press and a release a frame apart, so the push-in completes first and
 * the release waits for it. A press always plays out.
 */
@Composable
fun rememberPress(source: MutableInteractionSource, inMs: Int = 90, outMs: Int = 240): Animatable<Float, *> {
    val amount = remember { Animatable(0f) }
    val reduced = LocalReducedMotion.current
    LaunchedEffect(source, reduced) {
        var push: Job? = null
        source.interactions.collect { interaction ->
            when (interaction) {
                is PressInteraction.Press -> push = launch { amount.animateTo(1f, if (reduced) tween(0) else tween(inMs)) }
                is PressInteraction.Release, is PressInteraction.Cancel -> launch {
                    push?.join()
                    amount.animateTo(0f, if (reduced) tween(0) else tween(outMs))
                }
            }
        }
    }
    return amount
}

/** Buttons, chips and cards shrink a little while held and spring back. */
@Composable
fun Modifier.pressScale(source: MutableInteractionSource, to: Float = 0.96f): Modifier {
    val scale = remember { Animatable(1f) }
    val reduced = LocalReducedMotion.current
    LaunchedEffect(source, reduced) {
        if (reduced) return@LaunchedEffect
        var push: Job? = null
        source.interactions.collect { interaction ->
            when (interaction) {
                is PressInteraction.Press -> push = launch { scale.animateTo(to, tween(90, easing = Motion.Ease)) }
                is PressInteraction.Release, is PressInteraction.Cancel -> launch {
                    push?.join()
                    scale.animateTo(1f, Motion.press())
                }
            }
        }
    }
    return graphicsLayer {
        scaleX = scale.value
        scaleY = scale.value
    }
}

/**
 * The press wash: a rounded fill that shows the hit area while held, bleeding [bleed] past
 * the row's sides. Nothing moves.
 */
@Composable
fun Modifier.pressWash(
    source: MutableInteractionSource,
    color: Color,
    bleed: Dp = 0.dp,
    corner: Dp = Corner.Row,
): Modifier {
    val press = rememberPress(source)
    return drawBehind {
        val a = press.value
        if (a > 0f) {
            val b = bleed.toPx()
            drawRoundRect(
                color = color.copy(alpha = color.alpha * a),
                topLeft = Offset(-b, 0f),
                size = Size(size.width + 2 * b, size.height),
                cornerRadius = CornerRadius(corner.toPx()),
            )
        }
    }
}
