package app.dungaw.browser

import androidx.activity.compose.BackHandler
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.Orientation
import androidx.compose.foundation.gestures.draggable
import androidx.compose.foundation.gestures.rememberDraggableState
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.requiredSize
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.layout.offset
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.setValue
import app.dungaw.R
import app.dungaw.ui.Glyph
import app.dungaw.ui.Glyphs
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.components.Layer
import app.dungaw.ui.components.LocalWashed
import app.dungaw.ui.components.washed
import app.dungaw.ui.components.RoundButton
import app.dungaw.ui.components.Txt
import app.dungaw.ui.components.rememberPresence
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type
import kotlinx.coroutines.launch
import kotlin.math.abs
import kotlin.math.roundToInt

/** A site's icon on a quiet tile, or its first letter when it has none. */
@Composable
fun SiteTile(host: String, icon: ImageBitmap?, size: Dp = Size.SiteTile, modifier: Modifier = Modifier) {
    val c = LocalColors.current
    val shape = RoundedCornerShape(size * 0.26f)
    Box(modifier.size(size).clip(shape).background(c.controlFill, shape), contentAlignment = Alignment.Center) {
        if (icon != null) {
            Image(icon, null, Modifier.size(size * 0.6f), contentScale = ContentScale.Fit)
        } else {
            val letter = host.firstOrNull { it.isLetterOrDigit() }?.uppercase() ?: "·"
            Txt(letter, Type.Title.copy(fontSize = Type.Title.fontSize * (size.value / 40f)), c.secondaryLabel)
        }
    }
}

/**
 * Dungaw's mark: the graphite window on its near-white tile, the launcher icon's own two layers.
 * In light mode it's flipped, so the tile doesn't fade into the page.
 */
@Composable
fun WindowMark(size: Dp, modifier: Modifier = Modifier) {
    // The adaptive icon's layers are 108 units with the tile's visible part in the middle 72.
    // The launcher's window is 53 units tall to clear a round mask; nothing is cut here, so it is
    // drawn at the icon's own 80% of the tile (57.6 units), with the icon's own corners.
    val shape = RoundedCornerShape(size * 0.175f)
    val dark = LocalColors.current.dark
    val tile = if (dark) R.drawable.ic_launcher_background else R.drawable.mark_light_background
    val window = if (dark) R.drawable.ic_launcher_foreground else R.drawable.mark_light_foreground
    Box(modifier.size(size).clip(shape), contentAlignment = Alignment.Center) {
        Image(painterResource(tile), null, Modifier.requiredSize(size * 1.5f))
        Image(painterResource(window), null, Modifier.requiredSize(size * 1.5f * (57.6f / 53f)))
    }
}

/** 46 dp, the magnifier leading, ✕ once there's text; clearing keeps the keyboard up. */
@Composable
fun SearchField(value: String, onChange: (String) -> Unit, hint: String, modifier: Modifier = Modifier) {
    val c = LocalColors.current
    Row(
        modifier
            .fillMaxWidth()
            .height(Size.Field)
            .background(c.controlFill, RoundedCornerShape(11.dp))
            .padding(start = Space.S3),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Glyph(Glyphs.Search, c.secondaryLabel, size = Size.IconSmall)
        Spacer(Modifier.width(Space.S2))
        Box(Modifier.weight(1f), contentAlignment = Alignment.CenterStart) {
            if (value.isEmpty()) Txt(hint, Type.Body, c.tertiaryLabel)
            BasicTextField(
                value,
                onChange,
                singleLine = true,
                textStyle = Type.Body.copy(color = c.label),
                cursorBrush = SolidColor(c.label),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                modifier = Modifier.fillMaxWidth(),
            )
        }
        if (value.isNotEmpty()) {
            RoundButton(Glyphs.Close, "Clear", { onChange("") }, visual = 28.dp, layer = null, tint = c.secondaryLabel)
        }
    }
}

/**
 * Swipe sideways to remove: the item follows the finger and fades; let go past 35% of its
 * width (or flicked) and it leaves, otherwise it springs back.
 */
@Composable
fun Modifier.swipeAway(onRemove: () -> Unit): Modifier {
    val x = remember { Animatable(0f) }
    var width by remember { mutableIntStateOf(1) }
    val scope = rememberCoroutineScope()
    val haptics = LocalHaptics.current
    val density = LocalDensity.current
    return this
        .onSizeChanged { width = it.width.coerceAtLeast(1) }
        .offset { IntOffset(x.value.roundToInt(), 0) }
        .graphicsLayer { alpha = 1f - (abs(x.value) / width).coerceIn(0f, 1f) * 0.9f }
        .draggable(
            rememberDraggableState { d -> scope.launch { x.snapTo(x.value + d) } },
            Orientation.Horizontal,
            onDragStopped = { v ->
                val fling = abs(v) > with(density) { 1200.dp.toPx() }
                if (abs(x.value) > width * 0.35f || fling) {
                    val dir = if (x.value + v * 0.05f >= 0) 1f else -1f
                    haptics.play(Haptic.Select)
                    x.animateTo(dir * width * 1.1f, tween(Motion.STANDARD, easing = Motion.Exit))
                    onRemove()
                    x.snapTo(0f)
                } else {
                    x.animateTo(0f, Motion.move())
                }
            },
        )
}

/**
 * A page pushed over the browser: it slides in from the right (the browser underneath stays
 * still, since a WebView flickers when moved) and leaves faster than it came. A round glass
 * back button stays top-left; the large title rides with the content.
 */
@Composable
fun PushedPage(open: Boolean, onBack: () -> Unit, content: LazyListScope.() -> Unit) {
    val reduced = LocalReducedMotion.current
    val p = rememberPresence(
        open,
        enter = Motion.timed(Motion.PAGE_IN, reduced, easing = Motion.Emphasized),
        exit = Motion.timed(Motion.PAGE_OUT, reduced, easing = Motion.Exit),
    )
    if (!p.present) return
    val c = LocalColors.current
    BackHandler(open, onBack)
    val top = WindowInsets.statusBars.asPaddingValues().calculateTopPadding()
    Box(Modifier.fillMaxSize()) {
        Box(Modifier.fillMaxSize().graphicsLayer { alpha = p.shown.value * 0.5f }.background(Color.Black))
        Box(
            Modifier
                .fillMaxSize()
                .graphicsLayer {
                    translationX = (1f - p.shown.value) * size.width
                    shadowElevation = if (p.shown.value < 1f) 24.dp.toPx() else 0f
                }
                .washed()
                .clickable(remember { MutableInteractionSource() }, indication = null) {},
        ) {
            // The groups on the page take a veil, so the wash shows through them.
            androidx.compose.runtime.CompositionLocalProvider(LocalWashed provides true) {
                LazyColumn(
                    Modifier.fillMaxSize(),
                    contentPadding = androidx.compose.foundation.layout.PaddingValues(top = top + Size.Touch + Space.S2, bottom = 48.dp),
                    content = content,
                )
            }
            // The status-bar fade: the page colour easing out over the clock.
            Box(
                Modifier
                    .fillMaxWidth()
                    .height(top + 28.dp)
                    .drawBehind {
                        drawRect(
                            Brush.verticalGradient(
                                0f to c.background.copy(alpha = 0.92f),
                                0.55f to c.background.copy(alpha = 0.55f),
                                1f to c.background.copy(alpha = 0f),
                            ),
                        )
                    },
            )
            RoundButton(
                Glyphs.Back,
                "Back",
                onBack,
                Modifier.windowInsetsPadding(WindowInsets.statusBars).padding(start = Space.S2),
                layer = Layer.Bar,
            )
        }
    }
}
