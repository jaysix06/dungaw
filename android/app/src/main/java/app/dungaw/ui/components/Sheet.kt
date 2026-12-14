package app.dungaw.ui.components

import androidx.activity.compose.BackHandler
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.Orientation
import androidx.compose.foundation.gestures.draggable
import androidx.compose.foundation.gestures.rememberDraggableState
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.layout.offset
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import app.dungaw.ui.theme.Shapes
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type
import kotlinx.coroutines.launch
import kotlin.math.roundToInt

/**
 * Keeps something composed while it animates out: [shown] eases 0 → 1 on [enter] and back
 * on [exit], and [present] stays true until the way out has finished.
 */
class Presence(initial: Boolean) {
    val shown = Animatable(if (initial) 1f else 0f)
    var present by mutableStateOf(initial)
}

@Composable
fun rememberPresence(
    open: Boolean,
    enter: androidx.compose.animation.core.FiniteAnimationSpec<Float> = Motion.arrive(),
    exit: androidx.compose.animation.core.FiniteAnimationSpec<Float> = tween(Motion.STANDARD, easing = Motion.Exit),
): Presence {
    val p = remember { Presence(open) }
    val reduced = LocalReducedMotion.current
    LaunchedEffect(open) {
        if (open) {
            p.present = true
            if (reduced) p.shown.snapTo(1f) else p.shown.animateTo(1f, enter)
        } else {
            if (reduced) p.shown.snapTo(0f) else p.shown.animateTo(0f, exit)
            p.present = false
        }
    }
    return p
}

/**
 * The bottom sheet: 28 dp top corners, a grabber, the popup material over a scrim, padded
 * above the gesture bar. It rises on a spring, leaves faster than it came, and follows a
 * finger down; let go past a quarter of its height (or flicked) and it goes.
 */
@Composable
fun Sheet(open: Boolean, onDismiss: () -> Unit, content: @Composable ColumnScope.() -> Unit) {
    val p = rememberPresence(open)
    if (!p.present) return
    val c = LocalColors.current
    val scope = rememberCoroutineScope()
    val density = LocalDensity.current
    var height by remember { mutableIntStateOf(0) }
    val drag = remember { Animatable(0f) }
    LaunchedEffect(open) { if (open) drag.snapTo(0f) }
    BackHandler(open, onDismiss)
    Box(Modifier.fillMaxSize()) {
        Box(
            Modifier
                .fillMaxSize()
                .graphicsLayer { alpha = p.shown.value.coerceIn(0f, 1f) }
                .background(c.scrim)
                .clickable(remember { MutableInteractionSource() }, indication = null, onClick = onDismiss),
        )
        Column(
            Modifier
                .align(Alignment.BottomCenter)
                .widthIn(max = Size.SheetMaxWidth)
                .fillMaxWidth()
                .onSizeChanged { height = it.height }
                .offset {
                    val h = if (height == 0) 4000 else height
                    IntOffset(0, ((1f - p.shown.value) * h + drag.value).roundToInt())
                }
                .glass(Shapes.Sheet, c, Layer.Popup)
                .clickable(remember { MutableInteractionSource() }, indication = null) {}
                .draggable(
                    rememberDraggableState { d -> scope.launch { drag.snapTo((drag.value + d).coerceAtLeast(0f)) } },
                    Orientation.Vertical,
                    onDragStopped = { v ->
                        if (drag.value > height * 0.25f || v > with(density) { 900.dp.toPx() }) {
                            onDismiss()
                        } else {
                            drag.animateTo(0f, Motion.move())
                        }
                    },
                )
                .windowInsetsPadding(WindowInsets.navigationBars)
                .padding(bottom = Space.S3),
        ) {
            Box(Modifier.fillMaxWidth().padding(top = Space.S2, bottom = Space.S3), contentAlignment = Alignment.Center) {
                Box(Modifier.size(Size.Grabber, 5.dp).background(c.tertiaryLabel, RoundedCornerShape(50)))
            }
            content()
        }
    }
}

/** An options sheet's centred title. */
@Composable
fun SheetTitle(text: String) {
    Txt(
        text,
        Type.Title,
        LocalColors.current.label,
        Modifier.fillMaxWidth().padding(horizontal = Space.S4).padding(bottom = Space.S3),
        align = TextAlign.Center,
    )
}

/**
 * The alert: the action as a question, what will happen beneath it, and two words.
 * Dismiss on the left, confirm on the right; the confirm word semibold, red when it can't
 * be undone.
 */
@Composable
fun Alert(
    open: Boolean,
    title: String,
    message: String,
    confirm: String,
    onConfirm: () -> Unit,
    onDismiss: () -> Unit,
    destructive: Boolean = true,
    dismiss: String = "Cancel",
) {
    val p = rememberPresence(open, enter = spring(0.8f, 600f), exit = tween(Motion.FAST, easing = Motion.Exit))
    if (!p.present) return
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    BackHandler(open, onDismiss)
    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        Box(
            Modifier
                .fillMaxSize()
                .graphicsLayer { alpha = p.shown.value.coerceIn(0f, 1f) }
                .background(c.scrim)
                .clickable(remember { MutableInteractionSource() }, indication = null, onClick = onDismiss),
        )
        Column(
            Modifier
                .graphicsLayer {
                    val s = p.shown.value
                    alpha = s.coerceIn(0f, 1f)
                    val scale = 0.92f + 0.08f * s
                    scaleX = scale
                    scaleY = scale
                }
                .width(Size.AlertWidth)
                .glass(Shapes.Alert, c, Layer.Popup, elevation = 24.dp),
        ) {
            Column(Modifier.padding(start = Space.S5, end = Space.S5, top = 22.dp, bottom = 18.dp)) {
                Txt(title, Type.Title, c.label, Modifier.fillMaxWidth(), align = TextAlign.Center, maxLines = 3)
                Gap(Space.S2)
                Txt(message, Type.BodySmall.copy(fontSize = Type.Emphasis.fontSize, lineHeight = Type.Emphasis.lineHeight), c.secondaryLabel, Modifier.fillMaxWidth(), align = TextAlign.Center, maxLines = 6)
            }
            Box(Modifier.fillMaxWidth().height(Size.Hairline).background(c.separator))
            Row(Modifier.fillMaxWidth().height(Size.SettingsRow)) {
                AlertWord(dismiss, c.label, FontWeight.Medium, Modifier.weight(1f)) {
                    onDismiss()
                }
                Box(Modifier.width(Size.Hairline).height(Size.SettingsRow).background(c.separator))
                AlertWord(confirm, if (destructive) c.destructive else c.label, FontWeight.SemiBold, Modifier.weight(1f)) {
                    haptics.play(if (destructive) Haptic.Reject else Haptic.Select)
                    onConfirm()
                }
            }
        }
    }
}

@Composable
private fun AlertWord(text: String, color: androidx.compose.ui.graphics.Color, weight: FontWeight, modifier: Modifier, onClick: () -> Unit) {
    val c = LocalColors.current
    val source = remember { MutableInteractionSource() }
    Box(
        modifier
            .height(Size.SettingsRow)
            .pressWash(source, c.pressedFill, corner = 0.dp)
            .clickable(source, indication = null, role = Role.Button, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Txt(text, Type.Body.copy(fontWeight = weight, fontSize = Type.Title.fontSize), color)
    }
}

/** A past-tense result in a floating pill, with Undo where it can be undone. */
/** [undo] is the action's work; [action] its word (Undo, unless it does something else). */
data class Snack(val text: String, val undo: (() -> Unit)? = null, val id: Long = System.nanoTime(), val action: String = "Undo")

@Composable
fun SnackPill(snack: Snack?, onGone: () -> Unit, modifier: Modifier = Modifier) {
    var shownSnack by remember { mutableStateOf(snack) }
    if (snack != null) shownSnack = snack
    val p = rememberPresence(snack != null)
    LaunchedEffect(snack?.id) {
        if (snack != null) {
            kotlinx.coroutines.delay(3500)
            onGone()
        }
    }
    val s = shownSnack
    if (!p.present || s == null) return
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    var dragY by remember { mutableFloatStateOf(0f) }
    Row(
        modifier
            .graphicsLayer {
                val v = p.shown.value
                alpha = v.coerceIn(0f, 1f)
                translationY = (1f - v) * 24.dp.toPx() + dragY
            }
            .pointerInput(Unit) {}
            .widthIn(max = Size.BarMaxWidth)
            .height(44.dp)
            .glass(Shapes.Pill, c, Layer.Bar, elevation = 12.dp)
            .padding(start = Space.S5, end = if (s.undo != null) Space.S1 else Space.S5),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Txt(s.text, Type.Label, c.label, Modifier.weight(1f, fill = false))
        val undo = s.undo
        if (undo != null) {
            Box(
                Modifier
                    .padding(start = Space.S2)
                    .height(Size.Touch)
                    .clickable(remember { MutableInteractionSource() }, indication = null, role = Role.Button) {
                        haptics.play(Haptic.Tap)
                        undo()
                        onGone()
                    }
                    .padding(horizontal = Space.S4),
                contentAlignment = Alignment.Center,
            ) { Txt(s.action, Type.Label, c.secondaryLabel) }
        }
    }
}
