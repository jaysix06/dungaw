package app.dungaw.browser

import androidx.compose.ui.graphics.drawscope.clipRect
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.draw.drawBehind
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.rememberInfiniteTransition
import android.app.Activity
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.SizeTransform
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.dungaw.browser.downloads.sizeLabel
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.components.Gap
import app.dungaw.ui.components.Layer
import app.dungaw.ui.components.PillButton
import app.dungaw.ui.components.Txt
import app.dungaw.ui.components.glass
import app.dungaw.ui.components.pressWash
import app.dungaw.ui.components.rememberPresence
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import app.dungaw.ui.theme.Shapes
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type
import kotlinx.coroutines.delay

private enum class Phase { Offer, Downloading, Ready, Installing, Failed, InstallFailed }

/**
 * The update card: shown a moment after Dungaw opens when a newer version is out. The mark,
 * the version, what's new, then Update now, with Later and Not today beneath it. The same card
 * stays up through the download and the hand-off to Android's installer; only its lower half
 * changes. [allowed] holds it back while the welcome or a full-screen video is up.
 */
@Composable
fun UpdateCard(allowed: Boolean) {
    // Let the page settle before the card arrives.
    var settled by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) {
        delay(700)
        settled = true
    }
    val open = Updates.cardOpen && allowed && settled && Updates.available != null
    var shown by remember { mutableStateOf(Updates.available) }
    Updates.available?.let { shown = it }
    val p = rememberPresence(open, enter = spring(0.8f, 420f), exit = tween(Motion.FAST, easing = Motion.Exit))
    val release = shown
    if (!p.present || release == null) return

    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val reduced = LocalReducedMotion.current
    val activity = LocalContext.current as Activity
    val phase = when (Updates.state) {
        Updates.State.Downloading -> Phase.Downloading
        Updates.State.Ready -> Phase.Ready
        Updates.State.Failed -> Phase.Failed
        Updates.State.Installing -> Phase.Installing
        Updates.State.InstallFailed -> Phase.InstallFailed
        else -> Phase.Offer
    }
    val downloading = phase == Phase.Downloading || phase == Phase.Installing
    BackHandler(open) { Updates.later() }

    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        Box(
            Modifier
                .fillMaxSize()
                .graphicsLayer { alpha = p.shown.value.coerceIn(0f, 1f) }
                .background(c.scrim)
                // A stray tap beside the card doesn't throw away a download.
                .clickable(remember { MutableInteractionSource() }, indication = null) { if (!downloading) Updates.later() },
        )
        Column(
            Modifier
                .windowInsetsPadding(WindowInsets.safeDrawing)
                .padding(horizontal = Space.S6, vertical = Space.S6)
                .graphicsLayer {
                    val s = p.shown.value
                    alpha = s.coerceIn(0f, 1f)
                    val scale = 0.92f + 0.08f * s
                    scaleX = scale
                    scaleY = scale
                }
                .widthIn(max = 360.dp)
                .fillMaxWidth()
                .glass(Shapes.Alert, c, Layer.Popup, elevation = 24.dp)
                .clickable(remember { MutableInteractionSource() }, indication = null) {},
        ) {
            Column(
                Modifier.fillMaxWidth().padding(top = Space.S8, start = Space.S6, end = Space.S6),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) {
                WindowMark(64.dp)
                Gap(Space.S5)
                Txt(
                    when (phase) {
                        Phase.Offer -> "New version"
                        Phase.Downloading -> "Downloading"
                        Phase.Ready -> "Ready to install"
                        Phase.Failed -> "Couldn’t download"
                        Phase.Installing -> "Installing"
                        Phase.InstallFailed -> "Couldn’t install"
                    }.uppercase(),
                    Type.Badge.copy(letterSpacing = 1.4.sp),
                    c.secondaryLabel,
                )
                Gap(6.dp)
                Txt("Dungaw ${release.version}", Type.Headline, c.label, align = TextAlign.Center, maxLines = 2)
                Gap(Space.S1)
                Txt(
                    if (release.size > 0) "You have ${Updates.installed} · ${sizeLabel(release.size)}" else "You have ${Updates.installed}",
                    Type.BodySmall,
                    c.secondaryLabel,
                    align = TextAlign.Center,
                    maxLines = 2,
                )
                Gap(if (release.notes.isNotEmpty()) Space.S5 else Space.S2)
            }
            if (release.notes.isNotEmpty()) {
                Box(Modifier.fillMaxWidth().height(Size.Hairline).background(c.separator))
                Notes(release.notes, Modifier.weight(1f, fill = false))
                Box(Modifier.fillMaxWidth().height(Size.Hairline).background(c.separator))
            }
            AnimatedContent(
                targetState = phase,
                transitionSpec = {
                    fadeIn(Motion.timed(Motion.STANDARD, reduced, delay = 60)) togetherWith fadeOut(Motion.timed(Motion.FAST, reduced)) using SizeTransform(clip = false)
                },
                label = "update actions",
            ) { now ->
                Column(
                    Modifier.fillMaxWidth().padding(start = Space.S5, end = Space.S5, top = Space.S4, bottom = Space.S3),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    when (now) {
                        Phase.Offer -> {
                            PillButton("Update now", { Updates.download(activity) }, Modifier.fillMaxWidth(), height = Size.ButtonLarge)
                            Words("Later" to { Updates.later() }, "Not today" to { Updates.notToday() })
                        }
                        Phase.Downloading -> {
                            val total = Updates.total
                            val fraction = if (total > 0) (Updates.done.toFloat() / total).coerceIn(0f, 1f) else null
                            Track(fraction)
                            Row(Modifier.fillMaxWidth().padding(top = Space.S2 + 2.dp), horizontalArrangement = Arrangement.SpaceBetween) {
                                Txt(
                                    if (total > 0) "${sizeLabel(Updates.done)} of ${sizeLabel(total)}" else sizeLabel(Updates.done),
                                    Type.Caption.copy(fontSize = 13.sp),
                                    c.secondaryLabel,
                                )
                                if (fraction != null) Txt("${(fraction * 100).toInt()}%", Type.Caption.copy(fontSize = 13.sp), c.label)
                            }
                            Words("Cancel" to {
                                haptics.play(Haptic.Reject)
                                Updates.cancel()
                            })
                        }
                        Phase.Ready -> {
                            PillButton("Install", { Updates.install(activity) }, Modifier.fillMaxWidth(), height = Size.ButtonLarge)
                            Caption("Android asks you to confirm. The first time, it also asks you to let Dungaw install apps.")
                            Words("Later" to { Updates.later() })
                        }
                        Phase.Installing -> {
                            // Android's install screen can be slow, or stall; after a while the card offers another way.
                            var slow by remember { mutableStateOf(false) }
                            LaunchedEffect(Unit) {
                                delay(45_000)
                                slow = true
                            }
                            Track(null)
                            Caption(
                                if (slow) "Still installing. If Android seems stuck, install it from the release page instead."
                                else "Android asks you to confirm, then installs it. Dungaw closes when it’s done; open it again to use the new version.",
                                Modifier.padding(top = Space.S3),
                            )
                            if (slow) Words("Release page" to { Updates.openReleasePage(activity) })
                        }
                        Phase.InstallFailed -> {
                            Caption(Updates.installProblem ?: "Android couldn’t install it.", Modifier.padding(bottom = Space.S3))
                            PillButton("Try again", { Updates.install(activity) }, Modifier.fillMaxWidth(), height = Size.ButtonLarge)
                            Words("Close" to { Updates.later() }, "Release page" to { Updates.openReleasePage(activity) })
                        }
                        Phase.Failed -> {
                            Caption("Couldn’t download the update. Check your connection and try again.", Modifier.padding(bottom = Space.S3))
                            PillButton("Try again", { Updates.download(activity) }, Modifier.fillMaxWidth(), height = Size.ButtonLarge)
                            Words("Close" to { Updates.later() }, "Release page" to { Updates.openReleasePage(activity) })
                        }
                    }
                }
            }
        }
    }
}

/** What's new: the release's list items, each behind a small dot, scrolling if there are many. */
@Composable
private fun Notes(notes: List<String>, modifier: Modifier) {
    val c = LocalColors.current
    Column(
        modifier
            .fillMaxWidth()
            .heightIn(max = 240.dp)
            .verticalScroll(rememberScrollState())
            .padding(horizontal = Space.S6, vertical = Space.S4),
    ) {
        notes.forEachIndexed { i, note ->
            Row(Modifier.padding(top = if (i == 0) 0.dp else Space.S2)) {
                Box(Modifier.padding(top = 7.dp).size(5.dp).background(c.secondaryLabel, CircleShape))
                Txt(note, Type.BodySmall, c.label, Modifier.weight(1f).padding(start = Space.S3), maxLines = 6)
            }
        }
    }
}

/** The progress line: filled as far as the download has got, or sweeping while there's no telling how far. */
@Composable
private fun Track(fraction: Float?) {
    val c = LocalColors.current
    val reduced = LocalReducedMotion.current
    val shown by animateFloatAsState(fraction ?: 0f, Motion.timed(Motion.STANDARD, reduced), label = "update progress")
    val sweep = if (fraction == null && !reduced) {
        rememberInfiniteTransition(label = "sweep").animateFloat(
            0f, 1f, infiniteRepeatable(tween(1300, easing = FastOutSlowInEasing)), label = "sweep",
        )
    } else {
        null
    }
    Box(
        Modifier
            .padding(top = 6.dp)
            .fillMaxWidth()
            .height(6.dp)
            .drawBehind {
                val round = CornerRadius(size.height / 2)
                drawRoundRect(c.controlFill, cornerRadius = round)
                if (fraction != null) {
                    drawRoundRect(c.label, size = androidx.compose.ui.geometry.Size(size.width * shown, size.height), cornerRadius = round)
                } else {
                    val w = size.width * 0.3f
                    val x = (sweep?.value ?: 0.6f) * (size.width + w) - w
                    clipRect {
                        drawRoundRect(c.label, topLeft = Offset(x, 0f), size = androidx.compose.ui.geometry.Size(w, size.height), cornerRadius = round)
                    }
                }
            },
    )
}

@Composable
private fun Caption(text: String, modifier: Modifier = Modifier) {
    Txt(
        text,
        Type.Caption.copy(fontSize = 13.sp, lineHeight = 18.sp),
        LocalColors.current.secondaryLabel,
        modifier.fillMaxWidth().padding(top = Space.S3, start = Space.S2, end = Space.S2),
        align = TextAlign.Center,
        maxLines = 4,
    )
}

/** The quiet ways out under the main button, side by side. */
@Composable
private fun Words(vararg words: Pair<String, () -> Unit>) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    Row(Modifier.fillMaxWidth().padding(top = Space.S1), horizontalArrangement = Arrangement.Center) {
        words.forEach { (word, onClick) ->
            val source = remember { MutableInteractionSource() }
            Box(
                Modifier
                    .weight(1f)
                    .height(Size.Touch)
                    .pressWash(source, c.pressedFill)
                    .clickable(source, indication = null, role = Role.Button) {
                        haptics.play(Haptic.Tap)
                        onClick()
                    },
                contentAlignment = Alignment.Center,
            ) { Txt(word, Type.Label, c.secondaryLabel) }
        }
    }
}
