package app.dungaw.browser

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.ContentTransform
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.components.Footnote
import app.dungaw.ui.components.Group
import app.dungaw.ui.components.OptionRow
import app.dungaw.ui.components.PillButton
import app.dungaw.ui.components.PillStyle
import app.dungaw.ui.components.Segmented
import app.dungaw.ui.components.Txt
import app.dungaw.ui.components.rememberPresence
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type

private const val STEPS = 4

/**
 * The first launch: four short steps, each applied the moment it's chosen (the theme changes
 * under your finger), then the browser. Skip leaves everything as it is; Settings can bring
 * the welcome back.
 */
@Composable
fun Welcome(model: BrowserModel) {
    val p = rememberPresence(!model.welcomed, exit = Motion.timed(Motion.EMPHASISED, LocalReducedMotion.current))
    if (!p.present) return
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val reduced = LocalReducedMotion.current
    var step by rememberSaveable { mutableIntStateOf(0) }
    var forward by remember { mutableIntStateOf(1) }

    fun finish() {
        haptics.play(Haptic.ToggleOn)
        model.chooseWelcomed(true)
        step = 0
    }

    BackHandler(!model.welcomed && step > 0) {
        forward = -1
        step--
    }

    Box(
        Modifier
            .fillMaxSize()
            .graphicsLayer {
                val v = p.shown.value
                alpha = v.coerceIn(0f, 1f)
                val s = 1f + (1f - v) * 0.04f
                scaleX = s
                scaleY = s
            }
            .background(c.background)
            .clickable(remember { MutableInteractionSource() }, indication = null) {}
            .windowInsetsPadding(WindowInsets.safeDrawing),
    ) {
        Column(Modifier.fillMaxSize(), horizontalAlignment = Alignment.CenterHorizontally) {
            Row(
                Modifier.fillMaxWidth().height(Size.Touch).padding(start = Space.S5),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Txt("${step + 1} of $STEPS", Type.Caption, c.secondaryLabel, Modifier.weight(1f))
                if (step < STEPS - 1) {
                    Box(
                        Modifier
                            .height(Size.Touch)
                            .clickable(remember { MutableInteractionSource() }, indication = null, role = Role.Button) {
                                haptics.play(Haptic.Tap)
                                model.chooseWelcomed(true)
                            }
                            .padding(horizontal = Space.S5),
                        contentAlignment = Alignment.Center,
                    ) { Txt("Skip", Type.Label, c.secondaryLabel) }
                }
            }
            AnimatedContent(
                targetState = step,
                transitionSpec = {
                    val dir = forward
                    if (reduced) {
                        ContentTransform(fadeIn(Motion.timed(90, false)), fadeOut(Motion.timed(90, false)))
                    } else {
                        (slideInHorizontally(Motion.arrive()) { it / 4 * dir } + fadeIn(Motion.timed(Motion.STANDARD, false, delay = 60)))
                            .togetherWith(slideOutHorizontally(Motion.arrive()) { -it / 4 * dir } + fadeOut(Motion.timed(Motion.FAST, false)))
                    }
                },
                modifier = Modifier.weight(1f).fillMaxWidth(),
                label = "welcome",
            ) { s ->
                Column(
                    Modifier.fillMaxSize().verticalScroll(rememberScrollState()),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Column(Modifier.widthIn(max = Size.SheetMaxWidth).fillMaxWidth()) {
                        when (s) {
                            0 -> Step("Light or dark?", "Dungaw can follow your phone, or keep to one.") {
                                Group(
                                    rows = ThemeChoice.entries.map { t ->
                                        @Composable { OptionRow(t.label, model.theme == t) { model.chooseTheme(t) } }
                                    },
                                )
                            }
                            1 -> Step("Search with", "What you type in the bar goes here, and only when you press Go.") {
                                Group(
                                    rows = Engine.entries.map { e ->
                                        @Composable { OptionRow(e.label, model.engine == e) { model.chooseEngine(e) } }
                                    },
                                )
                            }
                            2 -> Step("The blocker", "Ads and trackers are stopped before they load. You can turn it off for any site from the shield.") {
                                Column(Modifier.padding(horizontal = Space.S4)) {
                                    Segmented(
                                        Blocker.Level.entries.map { it.label },
                                        model.level.ordinal,
                                        { model.chooseLevel(Blocker.Level.entries[it]) },
                                        Modifier.fillMaxWidth(),
                                    )
                                }
                                Footnote(model.level.note)
                            }
                            else -> Ready()
                        }
                    }
                }
            }
            Box(Modifier.fillMaxWidth().padding(Space.S4), contentAlignment = Alignment.Center) {
                PillButton(
                    if (step < STEPS - 1) "Next" else "Start browsing",
                    {
                        if (step < STEPS - 1) {
                            forward = 1
                            step++
                        } else {
                            finish()
                        }
                    },
                    Modifier.widthIn(max = Size.BarMaxWidth).fillMaxWidth(),
                    height = Size.ButtonLarge,
                )
            }
        }
    }
}

@Composable
private fun Step(title: String, body: String, content: @Composable () -> Unit) {
    val c = LocalColors.current
    Column(Modifier.fillMaxWidth().padding(horizontal = Space.S5).padding(top = Space.S8, bottom = Space.S6)) {
        Txt(title, Type.LargeTitle, c.label, maxLines = 2)
        Spacer(Modifier.height(Space.S2))
        Txt(body, Type.Body, c.secondaryLabel, maxLines = 4)
    }
    content()
}

@Composable
private fun Ready() {
    val c = LocalColors.current
    Column(
        Modifier.fillMaxWidth().padding(top = 120.dp, start = Space.S8, end = Space.S8),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.Center,
    ) {
        WindowMark(88.dp)
        Spacer(Modifier.height(Space.S6))
        Txt("You’re all set", Type.LargeTitle, c.label, align = TextAlign.Center)
        Spacer(Modifier.height(Space.S2))
        Txt("A quieter window to the web.", Type.Body, c.secondaryLabel, align = TextAlign.Center)
        if (DefaultBrowser.available) {
            val main = androidx.compose.ui.platform.LocalContext.current as app.dungaw.MainActivity
            Spacer(Modifier.height(Space.S8))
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
