package app.dungaw.ui.components

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import app.dungaw.ui.Glyph
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import app.dungaw.ui.theme.Shapes
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type
import kotlin.math.abs
import kotlin.math.roundToInt

/** One line with an ellipsis unless told otherwise: wrapping is for notes and body text. */
@Composable
fun Txt(
    text: String,
    style: TextStyle,
    color: Color,
    modifier: Modifier = Modifier,
    maxLines: Int = 1,
    align: TextAlign = TextAlign.Start,
) {
    BasicText(
        text = text,
        modifier = modifier,
        style = style.copy(color = color, textAlign = align),
        maxLines = maxLines,
        overflow = TextOverflow.Ellipsis,
    )
}

enum class PillStyle { Primary, Tonal, Text }

/** The pill button. Primary is the one filled thing on a surface; Text is a quiet way out. */
@Composable
fun PillButton(
    label: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    style: PillStyle = PillStyle.Primary,
    icon: ImageVector? = null,
    height: Dp = Size.ButtonMedium,
    enabled: Boolean = true,
) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val source = remember { MutableInteractionSource() }
    val press = rememberPress(source)
    val ink = when (style) {
        PillStyle.Primary -> c.onPrimary
        PillStyle.Tonal, PillStyle.Text -> c.label
    }
    val surface = when (style) {
        PillStyle.Primary -> Modifier.background(c.primary, Shapes.Pill)
        PillStyle.Tonal -> Modifier.glass(Shapes.Pill, c, Layer.Control)
        PillStyle.Text -> Modifier
    }
    Row(
        modifier
            .pressScale(source)
            .graphicsLayer { alpha = if (enabled) 1f else 0.38f }
            .height(height)
            .then(surface)
            .drawBehind {
                val a = press.value
                if (a > 0f) drawRoundRect(c.pressedFill.copy(alpha = c.pressedFill.alpha * a * 1.6f), cornerRadius = CornerRadius(size.height / 2))
            }
            .clickable(source, indication = null, enabled = enabled, role = Role.Button) {
                haptics.play(Haptic.Tap)
                onClick()
            }
            .padding(horizontal = Space.S5),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.Center,
    ) {
        if (icon != null) {
            Glyph(icon, ink, size = Size.IconSmall)
            Spacer(Modifier.width(Space.S2))
        }
        Txt(label, Type.Label, ink)
    }
}

/**
 * A round icon button: a 48 dp target around a visible circle. With no [fill] it is the
 * page's light glass; [filled] makes it the primary circle.
 */
@Composable
fun RoundButton(
    icon: ImageVector,
    description: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    visual: Dp = Size.ControlVisual,
    layer: Layer? = Layer.Control,
    filled: Boolean = false,
    enabled: Boolean = true,
    tint: Color? = null,
    haptic: Haptic = Haptic.Tap,
) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val source = remember { MutableInteractionSource() }
    val press = rememberPress(source)
    val ink = tint ?: if (filled) c.onPrimary else c.label
    Box(
        modifier
            .size(maxOf(visual, Size.Touch))
            .clickable(source, indication = null, enabled = enabled, role = Role.Button) {
                haptics.play(haptic)
                onClick()
            },
        contentAlignment = Alignment.Center,
    ) {
        Box(
            Modifier
                .pressScale(source, 0.9f)
                .size(visual)
                .then(
                    when {
                        filled -> Modifier.background(c.primary, CircleShape)
                        layer != null -> Modifier.glass(CircleShape, c, layer)
                        else -> Modifier
                    },
                )
                .drawBehind {
                    val a = press.value
                    if (a > 0f) drawCircle(c.pressedFill.copy(alpha = c.pressedFill.alpha * a * 1.6f))
                },
            contentAlignment = Alignment.Center,
        ) {
            Glyph(icon, ink.copy(alpha = if (enabled) ink.alpha else 0.3f), description = description)
        }
    }
}

/**
 * A switch in frosted film: a wide capsule and a pill thumb that travels on a spring and
 * stretches toward where it's going while pressed. Neutral when on, unless given [onColor]
 * (the blocker's green is the only other colour a switch wears).
 */
@Composable
fun DSwitch(checked: Boolean, modifier: Modifier = Modifier, onColor: Color? = null, pressed: Boolean = false) {
    val c = LocalColors.current
    val reduced = LocalReducedMotion.current
    val t by animateFloatAsState(if (checked) 1f else 0f, Motion.sprung(spring(0.78f, 700f), reduced), label = "switch")
    val stretch by animateFloatAsState(if (pressed) 1f else 0f, Motion.sprung(spring(0.8f, 900f), reduced), label = "stretch")
    val on = onColor ?: c.primary
    val offTrack = if (c.dark) Color.White.copy(alpha = 0.16f) else Color.Black.copy(alpha = 0.09f)
    val thumbOn = if (onColor != null) Color.White else c.onPrimary
    val thumbOff = if (c.dark) Color(0xFFE9E9EC) else Color.White
    Canvas(modifier.size(width = 50.dp, height = 30.dp)) {
        val v = t.coerceIn(0f, 1f)
        drawRoundRect(lerp(offTrack, on, v), cornerRadius = CornerRadius(size.height / 2))
        val inset = 2.5.dp.toPx()
        val h = size.height - inset * 2
        val w = h * (1f + 0.18f * stretch)
        val travel = size.width - inset * 2 - w
        val x = inset + travel * v
        val y = inset
        drawRoundRect(
            Color.Black.copy(alpha = 0.10f),
            topLeft = Offset(x, y + 1.dp.toPx()),
            size = androidx.compose.ui.geometry.Size(w, h),
            cornerRadius = CornerRadius(h / 2),
        )
        drawRoundRect(
            lerp(thumbOff, thumbOn, v),
            topLeft = Offset(x, y),
            size = androidx.compose.ui.geometry.Size(w, h),
            cornerRadius = CornerRadius(h / 2),
        )
    }
}

/**
 * Two to four choices on one track. The thumb travels on a spring, swells slightly while it
 * moves, and each label's ink follows how much of the thumb covers it (read in the draw
 * phase, so a frame of motion is a redraw).
 */
@Composable
fun Segmented(
    options: List<String>,
    selected: Int,
    onSelect: (Int) -> Unit,
    modifier: Modifier = Modifier,
    height: Dp = 36.dp,
) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val reduced = LocalReducedMotion.current
    val pos = remember { Animatable(selected.toFloat()) }
    LaunchedEffect(selected) {
        if (reduced) pos.snapTo(selected.toFloat()) else pos.animateTo(selected.toFloat(), Motion.travel())
    }
    val thumb = if (c.dark) Color(0xFFF2F2F4) else Color.White
    val inkOn = Color(0xFF111111)
    val inkOff = c.secondaryLabel
    BoxWithConstraints(
        modifier
            .height(height)
            .background(c.controlFill, RoundedCornerShape(height / 2))
            .padding(3.dp),
    ) {
        val segment = maxWidth / options.size
        val segmentPx = constraints.maxWidth.toFloat() / options.size
        Box(
            Modifier
                .offset { IntOffset((pos.value * segmentPx).roundToInt(), 0) }
                .graphicsLayer {
                    val moving = (abs(pos.value - pos.targetValue)).coerceIn(0f, 1f)
                    val lift = 1f + 0.06f * kotlin.math.sin(moving * Math.PI.toFloat())
                    scaleX = lift
                    scaleY = lift
                    shadowElevation = 2.dp.toPx()
                    shape = RoundedCornerShape(height / 2)
                    clip = true
                }
                .width(segment)
                .fillMaxHeight()
                .background(thumb, RoundedCornerShape(height / 2)),
        )
        Row(Modifier.fillMaxWidth().fillMaxHeight()) {
            options.forEachIndexed { i, label ->
                val source = remember { MutableInteractionSource() }
                Box(
                    Modifier
                        .weight(1f)
                        .fillMaxHeight()
                        .selectable(i == selected, source, indication = null, role = Role.Tab) {
                            if (i != selected) {
                                haptics.play(Haptic.Select)
                                onSelect(i)
                            }
                        },
                    contentAlignment = Alignment.Center,
                ) {
                    BasicText(
                        label,
                        style = Type.Label.copy(fontSize = Type.Label.fontSize * 0.93f),
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        color = { lerp(inkOff, inkOn, (1f - abs(pos.value - i)).coerceIn(0f, 1f)) },
                    )
                }
            }
        }
    }
}

/** A whole row that toggles: the row flips the switch, with a rising or falling haptic. */
fun Modifier.toggleRow(checked: Boolean, source: MutableInteractionSource, onChange: (Boolean) -> Unit, play: (Haptic) -> Unit): Modifier =
    toggleable(checked, source, indication = null, role = Role.Switch) {
        play(if (it) Haptic.ToggleOn else Haptic.ToggleOff)
        onChange(it)
    }

/** The quiet grey chevron that says a row opens something. */
@Composable
fun Chevron() {
    Glyph(app.dungaw.ui.Glyphs.ChevronRight, LocalColors.current.secondaryLabel.copy(alpha = 0.6f), size = Size.IconSmall)
}

