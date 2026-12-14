package app.dungaw.browser

import androidx.activity.compose.BackHandler
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.spring
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.RoundRect
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.util.lerp
import app.dungaw.ui.Glyph
import app.dungaw.ui.Glyphs
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.components.EmptyState
import app.dungaw.ui.components.Layer
import app.dungaw.ui.components.LargeTitle
import app.dungaw.ui.components.PillButton
import app.dungaw.ui.components.PillStyle
import app.dungaw.ui.components.RoundButton
import app.dungaw.ui.components.Segmented
import app.dungaw.ui.components.Txt
import app.dungaw.ui.components.glass
import app.dungaw.ui.components.pressScale
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Every tab as a card. Opening it, the page itself shrinks into its card while the rest of
 * the grid fades up around it; choosing a card, that card grows back into the page.
 */
@Composable
fun TabsOverview(
    model: BrowserModel,
    open: Boolean,
    onDone: () -> Unit,
    onClosed: (Tab) -> Unit,
    onNewTab: (private: Boolean) -> Unit,
) {
    val reduced = LocalReducedMotion.current
    val c = LocalColors.current
    val density = LocalDensity.current
    val p = remember { Animatable(0f) }
    var present by remember { mutableStateOf(false) }
    var flight by remember { mutableStateOf<Tab?>(null) }
    var screen by remember { mutableStateOf(Rect.Zero) }
    val cards = remember { mutableStateMapOf<Long, Rect>() }
    var privateMode by remember { mutableStateOf(false) }
    val statusTop = WindowInsets.statusBars.asPaddingValues().calculateTopPadding()

    LaunchedEffect(open) {
        if (open) {
            privateMode = model.current.private
            present = true
            flight = model.current
            p.snapTo(0f)
            // Wait for the grid to place the current card, so the page knows where to land.
            withTimeoutOrNull(250) { snapshotFlow { cards[model.currentId] }.first { it != null } }
            if (reduced) p.snapTo(1f) else p.animateTo(1f, spring(0.86f, 320f))
            flight = null
        } else if (present) {
            flight = model.current
            if (reduced) p.snapTo(0f) else p.animateTo(0f, spring(1f, 420f))
            flight = null
            present = false
        }
    }
    if (!present) return
    BackHandler(open, onDone)

    val shown = model.tabs.filter { it.private == privateMode }
    val grid = rememberLazyGridState(initialFirstVisibleItemIndex = (shown.indexOfFirst { it.id == model.currentId } + 1).coerceAtLeast(0))

    Box(
        Modifier
            .fillMaxSize()
            .onGloballyPositioned { screen = it.boundsInRoot() }
            .drawBehind { drawRect(c.background.copy(alpha = p.value.coerceIn(0f, 1f))) },
    ) {
        Box(
            Modifier
                .fillMaxSize()
                .graphicsLayer {
                    val v = p.value.coerceIn(0f, 1f)
                    alpha = v
                    val s = lerp(0.94f, 1f, v)
                    scaleX = s
                    scaleY = s
                },
        ) {
            LazyVerticalGrid(
                columns = GridCells.Adaptive(150.dp),
                state = grid,
                modifier = Modifier.fillMaxSize(),
                contentPadding = PaddingValues(
                    start = Space.S4,
                    end = Space.S4,
                    top = statusTop + Space.S2,
                    bottom = WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding() + Size.Bar + Space.S8,
                ),
                horizontalArrangement = Arrangement.spacedBy(Space.S3),
                verticalArrangement = Arrangement.spacedBy(Space.S4),
            ) {
                item(span = { GridItemSpan(maxLineSpan) }, key = "title") {
                    LargeTitle(
                        if (privateMode) "Private" else "Tabs",
                        Modifier.padding(bottom = Space.S2),
                        subtitle = when (val n = shown.size) {
                            0 -> "None open"
                            1 -> "1 open"
                            else -> "$n open"
                        },
                    )
                }
                if (shown.isEmpty()) {
                    item(span = { GridItemSpan(maxLineSpan) }, key = "empty") {
                        EmptyState(
                            "Browse without a trace",
                            if (Web.privateProfiles) "Private tabs keep their own cookies and leave no history once they close."
                            else "Private tabs leave no history. On this phone they share cookies with your other tabs.",
                            Modifier.padding(top = 120.dp),
                        )
                    }
                }
                items(shown, key = { it.id }) { tab ->
                    TabCard(
                        tab,
                        current = tab.id == model.currentId,
                        hidden = flight?.id == tab.id,
                        onPlaced = { cards[tab.id] = it },
                        onOpen = {
                            model.select(tab)
                            onDone()
                        },
                        onClose = { onClosed(tab) },
                        modifier = Modifier.animateItem(),
                    )
                }
            }
            // The status-bar fade.
            Box(
                Modifier
                    .fillMaxWidth()
                    .height(statusTop + 20.dp)
                    .drawBehind {
                        drawRect(Brush.verticalGradient(0f to c.background, 0.6f to c.background.copy(alpha = 0.7f), 1f to c.background.copy(alpha = 0f)))
                    },
            )
            Dock(
                privateMode,
                onMode = { privateMode = it },
                onNew = { onNewTab(privateMode) },
                onDone = onDone,
                Modifier.align(Alignment.BottomCenter),
            )
        }

        // The page in flight between full screen and its card.
        val f = flight
        if (f != null) {
            val thumb = f.thumbnail
            val radius = with(density) { 18.dp.toPx() }
            Box(
                Modifier
                    .fillMaxSize()
                    .drawBehind {
                        val top = with(density) { statusTop.toPx() }
                        val from = Rect(0f, top, screen.width, screen.height)
                        val to = cards[f.id]?.translate(-screen.left, -screen.top) ?: from
                        val v = p.value
                        val r = Rect(
                            lerp(from.left, to.left, v),
                            lerp(from.top, to.top, v),
                            lerp(from.right, to.right, v),
                            lerp(from.bottom, to.bottom, v),
                        )
                        val corner = lerp(0f, radius, v.coerceIn(0f, 1f))
                        val path = Path().apply { addRoundRect(RoundRect(r, CornerRadius(corner))) }
                        clipPath(path) {
                            drawRect(c.surface, r.topLeft, r.size)
                            if (thumb != null && r.width > 1f && r.height > 1f) {
                                // Keep the top of the page, cropped to the card's shape.
                                val srcH = (thumb.width * r.height / r.width).coerceAtMost(thumb.height.toFloat())
                                drawImage(
                                    thumb,
                                    srcOffset = IntOffset.Zero,
                                    srcSize = IntSize(thumb.width, srcH.toInt().coerceAtLeast(1)),
                                    dstOffset = IntOffset(r.left.toInt(), r.top.toInt()),
                                    dstSize = IntSize(r.width.toInt(), r.height.toInt()),
                                )
                            }
                        }
                    },
            )
        }
    }
}

@Composable
private fun TabCard(
    tab: Tab,
    current: Boolean,
    hidden: Boolean,
    onPlaced: (Rect) -> Unit,
    onOpen: () -> Unit,
    onClose: () -> Unit,
    modifier: Modifier,
) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val source = remember { MutableInteractionSource() }
    val shape = RoundedCornerShape(18.dp)
    Column(
        modifier
            .swipeAway(onClose)
            .pressScale(source, 0.96f)
            .drawBehind {
                // The current tab sits on a soft plate, its title in bold: no accent ring.
                if (current) {
                    val b = 6.dp.toPx()
                    drawRoundRect(
                        c.selectedFill,
                        topLeft = Offset(-b, -b),
                        size = androidx.compose.ui.geometry.Size(size.width + 2 * b, size.height + 2 * b),
                        cornerRadius = CornerRadius(24.dp.toPx()),
                    )
                }
            }
            .clickable(source, indication = null, role = Role.Button, onClickLabel = "Open tab") {
                haptics.play(Haptic.Select)
                onOpen()
            },
    ) {
        Box(
            Modifier
                .fillMaxWidth()
                .aspectRatio(0.74f)
                .onGloballyPositioned { onPlaced(it.boundsInRoot()) }
                .graphicsLayer { alpha = if (hidden) 0f else 1f }
                .clip(shape)
                .background(c.surface, shape)
                .border(0.5.dp, c.glassEdge, shape),
        ) {
            val thumb = tab.thumbnail
            when {
                thumb != null -> Image(
                    thumb,
                    null,
                    Modifier.fillMaxSize(),
                    contentScale = ContentScale.Crop,
                    alignment = Alignment.TopCenter,
                )
                tab.blank -> Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                    if (tab.private) Glyph(Glyphs.Private, c.tertiaryLabel, size = 28.dp) else WindowMark(36.dp)
                }
                else -> Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                    SiteTile(tab.host, tab.favicon, size = 44.dp)
                }
            }
            RoundButton(
                Glyphs.Close,
                "Close tab",
                onClose,
                Modifier.align(Alignment.TopEnd),
                visual = 26.dp,
                layer = Layer.Bar,
                haptic = Haptic.Select,
            )
        }
        Row(Modifier.padding(top = Space.S2, start = 2.dp, end = 2.dp), verticalAlignment = Alignment.CenterVertically) {
            if (!tab.blank) {
                SiteTile(tab.host, tab.favicon, size = 18.dp)
                Spacer(Modifier.width(6.dp))
            }
            Txt(
                tab.label,
                Type.BodySmall.copy(fontWeight = if (current) FontWeight.Bold else FontWeight.Medium),
                if (current) c.label else c.secondaryLabel,
            )
        }
    }
}

/** The foot of the overview: ordinary or private, a new tab (the one filled thing), Done. */
@Composable
private fun Dock(private: Boolean, onMode: (Boolean) -> Unit, onNew: () -> Unit, onDone: () -> Unit, modifier: Modifier) {
    Row(
        modifier
            .widthIn(max = Size.BarMaxWidth)
            .fillMaxWidth()
            .windowInsetsPadding(WindowInsets.navigationBars)
            .padding(horizontal = Space.S4)
            .padding(bottom = Space.S2),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(
            Modifier
                .height(Size.Bar)
                .weight(1f)
                .glass(RoundedCornerShape(50), LocalColors.current, Layer.Bar)
                .padding(5.dp),
        ) {
            Segmented(listOf("Tabs", "Private"), if (private) 1 else 0, { onMode(it == 1) }, Modifier.fillMaxSize(), height = 42.dp)
        }
        Spacer(Modifier.width(Space.S2))
        RoundButton(Glyphs.Plus, if (private) "New private tab" else "New tab", onNew, visual = Size.Bar, filled = true, haptic = Haptic.Expand)
        Spacer(Modifier.width(Space.S2))
        PillButton("Done", onDone, style = PillStyle.Text, height = Size.Bar, modifier = Modifier.glass(RoundedCornerShape(50), LocalColors.current, Layer.Bar))
    }
}
