package app.dungaw.browser

import android.os.PowerManager
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.ContentTransform
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.slideOutVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.State
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.RoundRect
import androidx.compose.ui.geometry.isSpecified
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.ClipOp
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Paint
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.layout.layout
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import app.dungaw.MainActivity
import app.dungaw.ui.Glyph
import app.dungaw.ui.Glyphs
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.components.Footnote
import app.dungaw.ui.components.Group
import app.dungaw.ui.components.Layer
import app.dungaw.ui.components.OptionRow
import app.dungaw.ui.components.PillButton
import app.dungaw.ui.components.PillStyle
import app.dungaw.ui.components.RoundButton
import app.dungaw.ui.components.Segmented
import app.dungaw.ui.components.Txt
import app.dungaw.ui.components.glass
import app.dungaw.ui.components.pressScale
import app.dungaw.ui.components.rememberPresence
import app.dungaw.ui.theme.Corner
import app.dungaw.ui.theme.DarkColors
import app.dungaw.ui.theme.DungawColors
import app.dungaw.ui.theme.LightColors
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import app.dungaw.ui.theme.Shapes
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type
import kotlinx.coroutines.delay
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.roundToInt
import kotlin.math.sin
import androidx.compose.ui.geometry.Size as Area

/** Hello, three choices, then ready. Only the choices count toward the progress dots. */
private const val STEPS = 5
private const val HELLO = 0
private const val READY = STEPS - 1
private val CHOICES = 1..3

/** The window in the welcome opens slowly at first, so it reads as a window, then sweeps wide. */
private val WindowOpening = androidx.compose.animation.core.CubicBezierEasing(0.55f, 0f, 0.2f, 1f)

/** What the search step's field types, one after another. */
private val Queries = listOf("quiet places to read", "how windows are made", "weather this weekend", "slow songs for rainy days")

/**
 * The first launch. Dungaw means to look out of a window, so the welcome is one: light falls
 * through a window behind every step and drifts as you go, a chosen theme spreads out from the
 * tile you touched, and at the end the welcome opens like a window onto the browser.
 *
 * A hello, three short choices (each applied the moment it's made), then ready. Skip leaves
 * everything as it is; Settings can bring the welcome back. With Remove animations on, every
 * move is a cut and the light stands still.
 */
@Composable
fun Welcome(model: BrowserModel) {
    val reduced = LocalReducedMotion.current
    val p = rememberPresence(
        !model.welcomed,
        enter = Motion.timed(900, reduced, easing = WindowOpening),
        exit = Motion.timed(900, reduced, easing = WindowOpening),
    )
    if (!p.present) return
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    var step by rememberSaveable { mutableIntStateOf(HELLO) }
    var forward by remember { mutableIntStateOf(1) }

    fun go(to: Int) {
        forward = if (to > step) 1 else -1
        step = to
    }

    fun finish() {
        haptics.play(Haptic.ToggleOn)
        model.chooseWelcomed(true)
    }

    LaunchedEffect(model.welcomed) { if (!model.welcomed) step = HELLO }
    BackHandler(!model.welcomed && step > HELLO) { go(step - 1) }

    // The ground: a new theme spreads out as a circle from where it was chosen.
    val systemDark = isSystemInDarkTheme()
    val dark = when (model.theme) {
        ThemeChoice.System -> systemDark
        ThemeChoice.Light -> false
        ThemeChoice.Dark -> true
    }
    val ground = if (dark) DarkColors.background else LightColors.background
    val origin = remember { mutableStateOf(Offset.Unspecified) }
    var rootAt by remember { mutableStateOf(Offset.Zero) }
    var from by remember { mutableStateOf(ground) }
    var to by remember { mutableStateOf(ground) }
    val spread = remember { Animatable(1f) }
    LaunchedEffect(ground) {
        if (ground == to) return@LaunchedEffect
        from = to
        to = ground
        if (reduced) {
            spread.snapTo(1f)
        } else {
            spread.snapTo(0f)
            spread.animateTo(1f, tween(820, easing = Motion.Emphasized))
        }
    }

    Box(
        Modifier
            .fillMaxSize()
            .onGloballyPositioned { rootAt = it.positionInRoot() }
            .graphicsLayer {
                // Leaving, the welcome swells a little as the window in it opens.
                val e = 1f - p.shown.value.coerceIn(0f, 1f)
                val s = 1f + e * 0.08f
                scaleX = s
                scaleY = s
            }
            .drawWithContent {
                val e = 1f - p.shown.value.coerceIn(0f, 1f)
                if (e <= 0.001f) {
                    drawContent()
                } else {
                    val side = e * hypot(size.width, size.height) * 1.25f
                    val centre = Offset(size.width / 2, size.height * 0.46f)
                    val hole = Path().apply {
                        addRoundRect(RoundRect(Rect(centre, side / 2), CornerRadius(side * 0.28f)))
                    }
                    clipPath(hole, ClipOp.Difference) { this@drawWithContent.drawContent() }
                }
            }
            .drawBehind {
                val v = spread.value
                if (v >= 1f) {
                    drawRect(to)
                } else {
                    drawRect(from)
                    val o = origin.value.takeIf { it.isSpecified }?.minus(rootAt) ?: Offset(size.width / 2, size.height / 2)
                    val far = hypot(max(o.x, size.width - o.x), max(o.y, size.height - o.y))
                    drawCircle(to, far * v, o)
                }
            }
            .clickable(remember { MutableInteractionSource() }, indication = null) {},
    ) {
        WindowLight(step)
        Column(
            Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            TopRow(
                step,
                onBack = { go(step - 1) },
                onSkip = {
                    haptics.play(Haptic.Tap)
                    model.chooseWelcomed(true)
                },
            )
            AnimatedContent(
                targetState = step,
                transitionSpec = {
                    val dir = forward
                    if (reduced) {
                        ContentTransform(fadeIn(snap()), fadeOut(snap()))
                    } else {
                        (slideInHorizontally(Motion.arrive()) { it / 6 * dir } + fadeIn(Motion.timed(Motion.STANDARD, false, delay = 60)))
                            .togetherWith(slideOutHorizontally(Motion.arrive()) { -it / 6 * dir } + fadeOut(Motion.timed(Motion.FAST, false)))
                    }
                },
                modifier = Modifier.weight(1f).fillMaxWidth(),
                label = "welcome",
            ) { s ->
                val centred = s == HELLO || s == READY
                BoxWithConstraints(Modifier.fillMaxSize()) {
                    val tall = maxHeight
                    Column(
                        Modifier.fillMaxSize().verticalScroll(rememberScrollState()),
                        horizontalAlignment = Alignment.CenterHorizontally,
                    ) {
                        Column(
                            Modifier
                                .widthIn(max = Size.SheetMaxWidth)
                                .fillMaxWidth()
                                .heightIn(min = if (centred) tall else 0.dp)
                                .padding(bottom = if (centred) Space.S8 else 0.dp),
                            verticalArrangement = if (centred) Arrangement.Center else Arrangement.Top,
                        ) {
                            when (s) {
                                HELLO -> Hello()
                                1 -> Step(Glyphs.Moon, c.label, "Light or dark?", "Dungaw can follow your phone, or keep to one.", pulse = model.theme) {
                                    ThemePicker(model, origin)
                                }
                                2 -> Step(Glyphs.Search, c.label, "Search with", "What you type in the bar goes here, and only when you press Go.", pulse = model.engine) {
                                    TypingField(model.engine)
                                    Spacer(Modifier.height(Space.S5))
                                    Group(
                                        rows = Engine.entries.map { e ->
                                            @Composable { OptionRow(e.label, model.engine == e) { model.chooseEngine(e) } }
                                        },
                                    )
                                }
                                3 -> {
                                    val level = model.level
                                    Step(
                                        when (level) {
                                            Blocker.Level.Off -> Glyphs.ShieldOff
                                            Blocker.Level.Standard -> Glyphs.Shield
                                            Blocker.Level.Strict -> Glyphs.ShieldOn
                                        },
                                        if (level == Blocker.Level.Off) c.secondaryLabel else c.shield,
                                        "The blocker",
                                        "Ads and trackers are stopped before they load. You can turn it off for any site from the shield.",
                                        pulse = level,
                                    ) {
                                        BlockedPage(level)
                                        Spacer(Modifier.height(Space.S5))
                                        Column(Modifier.padding(horizontal = Space.S4)) {
                                            Segmented(
                                                Blocker.Level.entries.map { it.label },
                                                level.ordinal,
                                                { model.chooseLevel(Blocker.Level.entries[it]) },
                                                Modifier.fillMaxWidth(),
                                            )
                                        }
                                        Footnote(level.note)
                                    }
                                }
                                else -> Ready()
                            }
                        }
                    }
                }
            }
            Box(Modifier.fillMaxWidth().padding(Space.S4), contentAlignment = Alignment.Center) {
                PillButton(
                    when (step) {
                        HELLO -> "Get started"
                        READY -> "Start browsing"
                        else -> "Next"
                    },
                    { if (step < READY) go(step + 1) else finish() },
                    Modifier.widthIn(max = Size.BarMaxWidth).fillMaxWidth().rise(6),
                    height = Size.ButtonLarge,
                )
            }
        }
    }
}

/**
 * Light falling through a window at the top left: a soft glow where the window is and four
 * shafts, one a pane, with the frame's cross left dark between them. It brightens as the
 * welcome opens, swings slowly, and moves on a little with each step. In light mode the
 * light is white on the pale ground. Still with Remove animations or in battery saver.
 */
@Composable
private fun WindowLight(step: Int) {
    val c = LocalColors.current
    val context = LocalContext.current
    val reduced = LocalReducedMotion.current
    val still = reduced || remember { context.getSystemService(PowerManager::class.java)?.isPowerSaveMode == true }
    val pan by animateFloatAsState(
        step.toFloat() / READY,
        if (reduced) snap() else spring(dampingRatio = 1f, stiffness = 30f),
        label = "pan",
    )
    val dawn = remember { Animatable(if (reduced) 1f else 0f) }
    LaunchedEffect(Unit) { if (dawn.value < 1f) dawn.animateTo(1f, tween(1800, easing = Motion.Decelerate)) }
    val sway: State<Float> = if (still) {
        remember { mutableFloatStateOf(0.5f) }
    } else {
        rememberInfiniteTransition(label = "light").animateFloat(
            0f, 1f, infiniteRepeatable(tween(12_000, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "sway",
        )
    }
    // Follows the ground as it changes, so the light never flares over a theme spreading in.
    val strong = 1f + 6f * c.background.luminance()
    Box(
        Modifier.fillMaxSize().drawBehind {
            val w = size.width
            val h = size.height
            val k = dawn.value
            val light = Color.White
            val source = Offset(w * (0.08f + 0.22f * pan), -h * 0.06f)
            val gr = max(w, h) * 0.75f
            drawCircle(Brush.radialGradient(listOf(light.copy(alpha = (0.085f * strong * k).coerceAtMost(0.9f)), Color.Transparent), source, gr), gr, source)
            rotate(-30f + 5f * (sway.value - 0.5f) - 8f * pan, pivot = source) {
                val pane = w * 0.15f
                val bar = w * 0.04f
                val reach = h * 1.25f
                val cross = h * 0.30f
                // The shafts are drawn soft-sided into a layer, the cross is taken out of them,
                // and the layer is faded along its length.
                val span = Rect(source.x - w, source.y, source.x + w, source.y + reach)
                drawContext.canvas.saveLayer(span, Paint())
                for (i in 0 until 2) {
                    val x = source.x - pane - bar / 2 + i * (pane + bar)
                    drawRect(
                        Brush.horizontalGradient(
                            0f to Color.Transparent, 0.22f to light, 0.78f to light, 1f to Color.Transparent,
                            startX = x - pane * 0.1f, endX = x + pane * 1.1f,
                        ),
                        Offset(x - pane * 0.1f, source.y),
                        Area(pane * 1.2f, reach),
                    )
                }
                drawRect(
                    Brush.verticalGradient(
                        0f to Color.Transparent, 0.3f to Color.Black, 0.7f to Color.Black, 1f to Color.Transparent,
                        startY = source.y + cross - bar * 0.4f, endY = source.y + cross + bar * 1.4f,
                    ),
                    Offset(span.left, source.y + cross - bar * 0.4f),
                    Area(span.width, bar * 1.8f),
                    blendMode = BlendMode.DstOut,
                )
                drawRect(
                    Brush.verticalGradient(
                        0f to Color.Black.copy(alpha = (0.07f * strong * k).coerceAtMost(0.8f)),
                        0.5f to Color.Black.copy(alpha = (0.03f * strong * k).coerceAtMost(0.5f)),
                        1f to Color.Transparent,
                        startY = source.y,
                        endY = source.y + reach,
                    ),
                    span.topLeft,
                    span.size,
                    blendMode = BlendMode.DstIn,
                )
                drawContext.canvas.restore()
            }
        },
    )
}

/** Back on the left once there's somewhere to go back to, the choices' dots in the middle, Skip on the right. */
@Composable
private fun TopRow(step: Int, onBack: () -> Unit, onSkip: () -> Unit) {
    val c = LocalColors.current
    val reduced = LocalReducedMotion.current
    val back by animateFloatAsState(if (step > HELLO) 1f else 0f, Motion.timed(Motion.STANDARD, reduced), label = "back")
    val dots by animateFloatAsState(if (step in CHOICES) 1f else 0f, Motion.timed(Motion.STANDARD, reduced), label = "dots")
    val skip by animateFloatAsState(if (step < READY) 1f else 0f, Motion.timed(Motion.STANDARD, reduced), label = "skip")
    Box(Modifier.fillMaxWidth().height(Size.Touch)) {
        if (back > 0f) {
            RoundButton(
                Glyphs.Back,
                "Back",
                onBack,
                Modifier.align(Alignment.CenterStart).padding(start = Space.S1).graphicsLayer { alpha = back },
                layer = null,
                enabled = step > HELLO,
                tint = c.secondaryLabel,
            )
        }
        if (dots > 0f) {
            Dots(step.coerceIn(CHOICES.first, CHOICES.last), Modifier.align(Alignment.Center).graphicsLayer { alpha = dots })
        }
        if (skip > 0f) {
            Box(
                Modifier
                    .align(Alignment.CenterEnd)
                    .height(Size.Touch)
                    .graphicsLayer { alpha = skip }
                    .clickable(remember { MutableInteractionSource() }, indication = null, enabled = step < READY, role = Role.Button, onClick = onSkip)
                    .padding(horizontal = Space.S5),
                contentAlignment = Alignment.Center,
            ) { Txt("Skip", Type.Label, c.secondaryLabel) }
        }
    }
}

/** One dot a choice: the current one stretches, the ones behind stay lit. Grey ink, never an accent. */
@Composable
private fun Dots(step: Int, modifier: Modifier) {
    val c = LocalColors.current
    val reduced = LocalReducedMotion.current
    Row(
        modifier.semantics { contentDescription = "Step $step of ${CHOICES.last}" },
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        for (i in CHOICES) {
            val wide by animateFloatAsState(if (i == step) 1f else 0f, Motion.sprung(Motion.bounce(), reduced), label = "dot")
            val lit by animateFloatAsState(if (i <= step) 1f else 0f, Motion.timed(Motion.STANDARD, reduced), label = "lit")
            Box(
                Modifier
                    .height(6.dp)
                    .width(6.dp + 18.dp * wide)
                    .drawBehind {
                        drawRoundRect(c.label.copy(alpha = 0.18f + 0.82f * lit), cornerRadius = CornerRadius(size.height / 2))
                    },
            )
        }
    }
}

/** Fades in and rises a few dp, [order] beats after the step arrives. Instant with reduced motion. */
@Composable
private fun Modifier.rise(order: Int): Modifier {
    val reduced = LocalReducedMotion.current
    val a = remember { Animatable(if (reduced) 1f else 0f) }
    LaunchedEffect(Unit) {
        if (a.value < 1f) {
            delay(70L + 60L * order)
            a.animateTo(1f, Motion.arrive())
        }
    }
    return graphicsLayer {
        val v = a.value
        alpha = v.coerceIn(0f, 1f)
        translationY = (1f - v) * 16.dp.toPx()
    }
}

/**
 * The mark lands with a small overshoot in a pool of light. On [celebrate] a ring breaks
 * out of it and soft rays turn slowly behind it.
 */
@Composable
private fun Mark(size: Dp, celebrate: Boolean = false) {
    val c = LocalColors.current
    val reduced = LocalReducedMotion.current
    val land = remember { Animatable(if (reduced) 1f else 0f) }
    val ring = remember { Animatable(if (reduced) 1f else 0f) }
    LaunchedEffect(Unit) {
        if (land.value < 1f) {
            delay(40L)
            land.animateTo(1f, Motion.bounce())
        }
    }
    LaunchedEffect(Unit) {
        if (celebrate && ring.value < 1f) {
            delay(260L)
            ring.animateTo(1f, tween(1400, easing = Motion.Decelerate))
        }
    }
    val turn: State<Float> = if (!celebrate || reduced) {
        remember { mutableFloatStateOf(0f) }
    } else {
        rememberInfiniteTransition(label = "rays").animateFloat(0f, 360f, infiniteRepeatable(tween(60_000, easing = LinearEasing)), label = "turn")
    }
    val ink = c.label
    val glow = ink.copy(alpha = if (c.dark) 0.12f else 0.06f)
    Box(
        Modifier
            .size(size)
            .drawBehind {
                val m = this.size.minDimension
                val l = land.value.coerceIn(0f, 1f)
                val r = m * 1.3f
                drawCircle(Brush.radialGradient(listOf(glow.copy(alpha = glow.alpha * l), Color.Transparent), center, r), r, center)
                if (celebrate) {
                    val rays = 14
                    for (i in 0 until rays) {
                        val a = (turn.value + i * 360f / rays) * PI.toFloat() / 180f
                        val dir = Offset(cos(a), sin(a))
                        val start = center + dir * (m * 0.62f)
                        val end = center + dir * (m * (1.35f + 0.25f * (i % 2)))
                        drawLine(
                            Brush.linearGradient(listOf(ink.copy(alpha = 0.10f * l), Color.Transparent), start, end),
                            start,
                            end,
                            strokeWidth = 2.dp.toPx(),
                            cap = androidx.compose.ui.graphics.StrokeCap.Round,
                        )
                    }
                    val v = ring.value
                    if (v in 0.001f..0.999f) {
                        val grow = m * (0.55f + 1.1f * v)
                        drawRoundRect(
                            ink.copy(alpha = 0.35f * (1f - v)),
                            topLeft = center - Offset(grow, grow),
                            size = Area(grow * 2, grow * 2),
                            cornerRadius = CornerRadius(grow * 0.35f),
                            style = Stroke(1.5.dp.toPx() * (1f + (1f - v))),
                        )
                    }
                }
            },
        contentAlignment = Alignment.Center,
    ) {
        WindowMark(
            size,
            Modifier.graphicsLayer {
                val v = land.value
                alpha = v.coerceIn(0f, 1f)
                val s = 0.78f + 0.22f * v
                scaleX = s
                scaleY = s
                rotationZ = (1f - v) * -8f
            },
        )
    }
}

@Composable
private fun Hello() {
    val c = LocalColors.current
    Column(Modifier.fillMaxWidth().padding(horizontal = Space.S6), horizontalAlignment = Alignment.CenterHorizontally) {
        Mark(96.dp)
        Spacer(Modifier.height(Space.S6))
        Txt("Dungaw", Type.Display, c.label, Modifier.rise(1), align = TextAlign.Center)
        Spacer(Modifier.height(Space.S2))
        Txt("A quieter window to the web.", Type.Body, c.secondaryLabel, Modifier.rise(2), align = TextAlign.Center)
        Spacer(Modifier.height(Space.S12))
        Column(Modifier.widthIn(max = 380.dp).fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(Space.S4)) {
            Point(Glyphs.Shield, c.shield, "Ads and trackers are stopped before they load.", Modifier.rise(3))
            Point(Glyphs.Search, c.label, "Searches go out only when you press Go.", Modifier.rise(4))
            Point(Glyphs.Private, c.label, "Private tabs forget everything when they close.", Modifier.rise(5))
        }
    }
}

@Composable
private fun Point(icon: ImageVector, tint: Color, text: String, modifier: Modifier) {
    val c = LocalColors.current
    Row(modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(40.dp).background(c.controlFill, CircleShape), contentAlignment = Alignment.Center) {
            Glyph(icon, tint, size = Size.IconSmall)
        }
        Spacer(Modifier.width(Space.S4))
        Txt(text, Type.Body, c.label, Modifier.weight(1f), maxLines = 3)
    }
}

/**
 * A choice's page: its badge, title and line, then [content], each settling in a beat after
 * the last. When [pulse] changes (a choice was made), a ring breaks out of the badge.
 */
@Composable
private fun Step(icon: ImageVector, tint: Color, title: String, body: String, pulse: Any?, content: @Composable () -> Unit) {
    val c = LocalColors.current
    val reduced = LocalReducedMotion.current
    val ring = remember { Animatable(1f) }
    var seen by remember { mutableStateOf(pulse) }
    LaunchedEffect(pulse) {
        if (pulse != seen) {
            seen = pulse
            if (!reduced) {
                ring.snapTo(0f)
                ring.animateTo(1f, tween(700, easing = Motion.Decelerate))
            }
        }
    }
    Column(Modifier.fillMaxWidth().padding(horizontal = Space.S5).padding(top = Space.S6, bottom = Space.S6)) {
        Box(
            Modifier
                .rise(0)
                .size(48.dp)
                .drawBehind {
                    val v = ring.value
                    if (v < 1f) {
                        val grow = 1f + 0.7f * v
                        val w = size.width * grow
                        drawRoundRect(
                            tint.copy(alpha = 0.55f * (1f - v)),
                            topLeft = center - Offset(w / 2, w / 2),
                            size = Area(w, w),
                            cornerRadius = CornerRadius(Corner.Row.toPx() * grow),
                            style = Stroke(2.dp.toPx()),
                        )
                    }
                }
                .background(c.controlFill, RoundedCornerShape(Corner.Row)),
            contentAlignment = Alignment.Center,
        ) {
            Crossfade(icon to tint, animationSpec = Motion.timed(Motion.STANDARD, reduced), label = "badge") { (g, t) -> Glyph(g, t) }
        }
        Spacer(Modifier.height(Space.S5))
        Txt(title, Type.LargeTitle, c.label, Modifier.rise(1), maxLines = 2)
        Spacer(Modifier.height(Space.S2))
        Txt(body, Type.Body, c.secondaryLabel, Modifier.rise(2), maxLines = 4)
    }
    Column(Modifier.fillMaxWidth().rise(3)) { content() }
}

/** Three small phones, each drawn in the theme it stands for; Same as phone is split corner to corner. */
@Composable
private fun ThemePicker(model: BrowserModel, origin: MutableState<Offset>) {
    Row(
        Modifier.fillMaxWidth().padding(horizontal = Space.S4),
        horizontalArrangement = Arrangement.spacedBy(Space.S3),
    ) {
        ThemeChoice.entries.forEach { t ->
            ThemeTile(t, model.theme == t, Modifier.weight(1f)) { at ->
                origin.value = at
                model.chooseTheme(t)
            }
        }
    }
}

@Composable
private fun ThemeTile(t: ThemeChoice, chosen: Boolean, modifier: Modifier, onClick: (Offset) -> Unit) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val reduced = LocalReducedMotion.current
    val source = remember { MutableInteractionSource() }
    val on by animateFloatAsState(if (chosen) 1f else 0f, Motion.timed(Motion.STANDARD, reduced), label = "tile")
    val inner = RoundedCornerShape(Corner.Tile - 4.dp)
    var centre by remember { mutableStateOf(Offset.Unspecified) }
    Column(
        modifier
            .pressScale(source, 0.94f)
            .selectable(chosen, source, indication = null, role = Role.RadioButton) {
                if (!chosen) {
                    haptics.play(Haptic.Select)
                    onClick(centre)
                }
            },
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Box(
            Modifier
                .fillMaxWidth()
                .aspectRatio(0.62f)
                .onGloballyPositioned { centre = it.boundsInRoot().center }
                .drawBehind {
                    val w = 2.dp.toPx()
                    drawRoundRect(
                        c.label.copy(alpha = on),
                        topLeft = Offset(w / 2, w / 2),
                        size = Area(size.width - w, size.height - w),
                        cornerRadius = CornerRadius(Corner.Tile.toPx()),
                        style = Stroke(w),
                    )
                }
                .padding(5.dp)
                .clip(inner)
                .drawBehind {
                    when (t) {
                        ThemeChoice.Light -> phone(LightColors)
                        ThemeChoice.Dark -> phone(DarkColors)
                        ThemeChoice.System -> {
                            phone(LightColors)
                            val half = Path().apply {
                                moveTo(size.width, 0f)
                                lineTo(size.width, size.height)
                                lineTo(0f, size.height)
                                close()
                            }
                            clipPath(half) { phone(DarkColors) }
                        }
                    }
                }
                .border(Size.Hairline, c.separator, inner),
        )
        Spacer(Modifier.height(Space.S2))
        Txt(t.label, Type.Label, lerp(c.secondaryLabel, c.label, on), align = TextAlign.Center)
    }
}

/** A page and the address bar, in [k]'s colours, in units of a hundredth of the width. */
private fun DrawScope.phone(k: DungawColors) {
    val u = size.width / 100f
    fun bar(x: Float, y: Float, w: Float, h: Float, color: Color) =
        drawRoundRect(color, Offset(x * u, y * u), Area(w * u, h * u), CornerRadius(h * u / 2))
    drawRect(k.background)
    drawRoundRect(k.surface, Offset(10 * u, 14 * u), Area(80 * u, 50 * u), CornerRadius(9 * u))
    bar(18f, 23f, 40f, 7f, k.label.copy(alpha = 0.85f))
    bar(18f, 37f, 62f, 4.5f, k.secondaryLabel.copy(alpha = 0.55f))
    bar(18f, 46f, 50f, 4.5f, k.secondaryLabel.copy(alpha = 0.55f))
    bar(10f, 74f, 80f, 5f, k.surfaceHigh)
    bar(10f, 84f, 66f, 5f, k.surfaceHigh)
    bar(10f, 94f, 72f, 5f, k.surfaceHigh)
    val h = 16 * u
    val y = size.height - h - 8 * u
    drawRoundRect(k.barFill.copy(alpha = 1f), Offset(8 * u, y), Area(84 * u, h), CornerRadius(h / 2))
    drawRoundRect(k.glassEdge, Offset(8 * u, y), Area(84 * u, h), CornerRadius(h / 2), style = Stroke(1f))
    drawCircle(k.shield, 2.8f * u, Offset(20 * u, y + h / 2))
    drawRoundRect(k.label.copy(alpha = 0.6f), Offset(32 * u, y + h / 2 - 2 * u), Area(36 * u, 4 * u), CornerRadius(2 * u))
}

/**
 * The address bar typing searches by itself, with a blinking caret, and the chosen engine
 * at its end, sliding up when it changes.
 */
@Composable
private fun TypingField(engine: Engine) {
    val c = LocalColors.current
    val reduced = LocalReducedMotion.current
    var text by remember { mutableStateOf(if (reduced) Queries[0] else "") }
    LaunchedEffect(reduced) {
        if (reduced) return@LaunchedEffect
        delay(600)
        var i = 0
        while (true) {
            val q = Queries[i % Queries.size]
            for (n in 1..q.length) {
                text = q.take(n)
                delay(if (q[n - 1] == ' ') 120L else 48L + (n * 37 % 30))
            }
            delay(1800)
            for (n in q.length - 1 downTo 0) {
                text = q.take(n)
                delay(16)
            }
            delay(420)
            i++
        }
    }
    val blink: State<Float> = if (reduced) {
        remember { mutableFloatStateOf(1f) }
    } else {
        rememberInfiniteTransition(label = "caret").animateFloat(1f, 0f, infiniteRepeatable(tween(520), RepeatMode.Reverse), label = "caret")
    }
    Row(
        Modifier
            .padding(horizontal = Space.S4)
            .fillMaxWidth()
            .height(Size.Bar)
            .glass(Shapes.Pill, c, Layer.Bar)
            .padding(start = Space.S4, end = Space.S2),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Glyph(Glyphs.Search, c.secondaryLabel, size = Size.IconSmall)
        Spacer(Modifier.width(Space.S3))
        Row(Modifier.weight(1f), verticalAlignment = Alignment.CenterVertically) {
            Txt(text, Type.Body, c.label, Modifier.weight(1f, fill = false))
            Box(
                Modifier
                    .padding(start = 1.dp)
                    .width(2.dp)
                    .height(20.dp)
                    .graphicsLayer { alpha = if (blink.value > 0.5f) 1f else 0f }
                    .background(c.label, Shapes.Pill),
            )
        }
        Spacer(Modifier.width(Space.S2))
        AnimatedContent(
            engine,
            transitionSpec = {
                if (reduced) {
                    ContentTransform(fadeIn(snap()), fadeOut(snap()))
                } else {
                    (slideInVertically(Motion.arrive()) { it } + fadeIn(Motion.timed(Motion.STANDARD, false)))
                        .togetherWith(slideOutVertically(Motion.arrive()) { -it } + fadeOut(Motion.timed(Motion.FAST, false)))
                }
            },
            label = "engine",
        ) { e ->
            Box(Modifier.background(c.controlFill, Shapes.Pill).padding(horizontal = Space.S3, vertical = 6.dp)) {
                Txt(e.label, Type.Caption, c.secondaryLabel)
            }
        }
    }
}

/**
 * A page as the blocker leaves it: Off shows its ad, with a light passing over it, and its
 * cookie banner; Standard folds the ad away; Strict folds the banner away too.
 */
@Composable
private fun BlockedPage(level: Blocker.Level) {
    val c = LocalColors.current
    val reduced = LocalReducedMotion.current
    val ad by animateFloatAsState(if (level == Blocker.Level.Off) 1f else 0f, Motion.sprung(Motion.arrive(), reduced), label = "ad")
    val nag by animateFloatAsState(if (level == Blocker.Level.Strict) 0f else 1f, Motion.sprung(Motion.arrive(), reduced), label = "nag")
    val glint: State<Float> = if (reduced) {
        remember { mutableFloatStateOf(-1f) }
    } else {
        rememberInfiniteTransition(label = "glint").animateFloat(-0.4f, 1.4f, infiniteRepeatable(tween(1800, easing = LinearEasing)), label = "glint")
    }
    Column(
        Modifier
            .padding(horizontal = Space.S4)
            .fillMaxWidth()
            .background(c.surface, RoundedCornerShape(Corner.Panel))
            .padding(Space.S4),
    ) {
        Line(0.5f, 10.dp, c.label.copy(alpha = 0.8f))
        Spacer(Modifier.height(Space.S3))
        Line(0.92f, 7.dp, c.surfaceHighest)
        Spacer(Modifier.height(Space.S2))
        Line(0.78f, 7.dp, c.surfaceHighest)
        Folding({ ad }) {
            Box(
                Modifier
                    .padding(top = Space.S3)
                    .fillMaxWidth()
                    .height(56.dp)
                    .clip(RoundedCornerShape(Corner.Card))
                    .background(c.surfaceHigh)
                    .drawBehind {
                        val g = glint.value
                        if (g > -0.4f) {
                            val x = size.width * g
                            drawRect(
                                Brush.linearGradient(
                                    listOf(Color.Transparent, c.label.copy(alpha = 0.10f), Color.Transparent),
                                    Offset(x - size.width * 0.25f, 0f),
                                    Offset(x + size.width * 0.25f, size.height),
                                ),
                            )
                        }
                    },
                contentAlignment = Alignment.Center,
            ) { Txt("Ad", Type.Caption, c.secondaryLabel) }
        }
        Spacer(Modifier.height(Space.S3))
        Line(0.86f, 7.dp, c.surfaceHighest)
        Spacer(Modifier.height(Space.S2))
        Line(0.6f, 7.dp, c.surfaceHighest)
        Folding({ nag }) {
            Row(
                Modifier
                    .padding(top = Space.S3)
                    .fillMaxWidth()
                    .background(c.surfaceHigh, RoundedCornerShape(Corner.Card))
                    .padding(horizontal = Space.S3, vertical = Space.S2),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Txt("Accept cookies?", Type.Caption, c.secondaryLabel, Modifier.weight(1f))
                Box(Modifier.background(c.controlFill, Shapes.Pill).padding(horizontal = Space.S3, vertical = Space.S1)) {
                    Txt("Accept", Type.Badge, c.label)
                }
            }
        }
    }
}

@Composable
private fun Line(fraction: Float, height: Dp, color: Color) {
    Box(Modifier.fillMaxWidth(fraction).height(height).background(color, Shapes.Pill))
}

/** Folds its content's height and fades it by [amount], read while laying out so a frame of it is no recomposition. */
@Composable
private fun Folding(amount: () -> Float, content: @Composable () -> Unit) {
    Box(
        Modifier
            .clipToBounds()
            .layout { measurable, constraints ->
                val placeable = measurable.measure(constraints)
                val h = (placeable.height * amount().coerceIn(0f, 1f)).roundToInt()
                layout(placeable.width, h) { placeable.place(0, 0) }
            }
            .graphicsLayer {
                val a = amount().coerceIn(0f, 1f)
                alpha = a
                val s = 0.94f + 0.06f * a
                scaleX = s
                scaleY = s
            },
    ) { content() }
}

@Composable
private fun Ready() {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    LaunchedEffect(Unit) {
        delay(300)
        haptics.play(Haptic.ToggleOn)
    }
    Column(
        Modifier.fillMaxWidth().padding(horizontal = Space.S8),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Mark(96.dp, celebrate = true)
        Spacer(Modifier.height(Space.S8))
        Txt("You’re all set", Type.LargeTitle, c.label, Modifier.rise(2), align = TextAlign.Center)
        Spacer(Modifier.height(Space.S2))
        Txt("You can change any of this in Settings.", Type.Body, c.secondaryLabel, Modifier.rise(3), maxLines = 2, align = TextAlign.Center)
        if (DefaultBrowser.available) {
            val main = LocalContext.current as MainActivity
            Column(Modifier.rise(4).padding(top = Space.S8), horizontalAlignment = Alignment.CenterHorizontally) {
                if (DefaultBrowser.held) {
                    Txt("Links from other apps open in Dungaw.", Type.BodySmall, c.secondaryLabel, align = TextAlign.Center)
                } else {
                    PillButton("Make Dungaw the default", { main.makeDefault() }, style = PillStyle.Tonal)
                    Spacer(Modifier.height(Space.S2))
                    Txt("Links from other apps will open here.", Type.BodySmall, c.secondaryLabel, align = TextAlign.Center)
                }
            }
        }
    }
}
