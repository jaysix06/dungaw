package app.dungaw.browser

import android.app.Activity
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.graphics.Color as AndroidColor
import android.view.ViewGroup
import android.widget.FrameLayout
import androidx.compose.animation.core.animateFloatAsState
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
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.BiasAlignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.util.lerp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import app.dungaw.browser.downloads.Downloads
import app.dungaw.ui.Glyph
import app.dungaw.ui.Glyphs
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.components.Group
import app.dungaw.ui.components.Layer
import app.dungaw.ui.components.PillButton
import app.dungaw.ui.components.PillStyle
import app.dungaw.ui.components.RoundButton
import app.dungaw.ui.components.SettingsRow
import app.dungaw.ui.components.SheetTitle
import app.dungaw.ui.components.Snack
import app.dungaw.ui.components.Txt
import app.dungaw.ui.components.Gap
import app.dungaw.ui.components.glass
import app.dungaw.ui.components.rememberPresence
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import app.dungaw.ui.theme.Shapes
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type

/**
 * A site asking for location or the camera: one question in plain words, just above the bar,
 * with Block on the left and Allow on the right. Android asks for its own permission only
 * after Allow.
 */
@Composable
fun PermissionBar(prompt: SitePrompt?, onAnswer: (Boolean) -> Unit, modifier: Modifier = Modifier) {
    var shown by remember { mutableStateOf(prompt) }
    if (prompt != null) shown = prompt
    val p = rememberPresence(prompt != null)
    val s = shown
    if (!p.present || s == null) return
    val c = LocalColors.current
    Column(
        modifier
            .graphicsLayer {
                val v = p.shown.value
                alpha = v.coerceIn(0f, 1f)
                translationY = (1f - v) * 28.dp.toPx()
            }
            .padding(horizontal = Space.S4)
            .widthIn(max = Size.BarMaxWidth)
            .fillMaxWidth()
            .glass(Shapes.Panel, c, Layer.Popup, elevation = 16.dp)
            .clickable(remember { MutableInteractionSource() }, indication = null) {}
            .padding(Space.S4),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(36.dp).background(c.controlFill, RoundedCornerShape(10.dp)), contentAlignment = Alignment.Center) {
                Glyph(if (s.access == SiteAccess.Location) Glyphs.Location else Glyphs.Camera, c.label, size = Size.IconSmall)
            }
            Spacer(Modifier.width(Space.S3))
            Txt("Allow ${s.host} to use ${s.access.noun}?", Type.Body, c.label, Modifier.weight(1f), maxLines = 3)
        }
        Spacer(Modifier.height(Space.S3))
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(Space.S2)) {
            PillButton("Block", { onAnswer(false) }, Modifier.weight(1f), style = PillStyle.Tonal, height = 42.dp)
            PillButton("Allow", { onAnswer(true) }, Modifier.weight(1f), height = 42.dp)
        }
    }
}

/** Find on page: the field where the bar was, the count, previous and next, and Done. */
@Composable
fun FindBar(tab: Tab, onDone: () -> Unit, modifier: Modifier = Modifier) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    var query by remember { mutableStateOf("") }
    val focus = remember { FocusRequester() }
    val keyboard = LocalSoftwareKeyboardController.current
    LaunchedEffect(Unit) {
        focus.requestFocus()
        kotlinx.coroutines.delay(60)
        keyboard?.show()
    }
    LaunchedEffect(query) {
        val web = tab.web ?: return@LaunchedEffect
        if (query.isEmpty()) {
            web.clearMatches()
            tab.findCount = 0
            tab.findIndex = 0
        } else {
            web.findAllAsync(query)
        }
    }
    DisposableEffect(Unit) { onDispose { tab.web?.clearMatches() } }
    Row(
        modifier
            .fillMaxWidth()
            .windowInsetsPadding(WindowInsets.navigationBars.union(WindowInsets.ime))
            .padding(bottom = Space.S2)
            .padding(horizontal = Space.S4),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.Center,
    ) {
        Row(
            Modifier
                .widthIn(max = Size.BarMaxWidth)
                .weight(1f, fill = false)
                .fillMaxWidth()
                .height(Size.Bar)
                .glass(Shapes.Pill, c, Layer.Bar)
                .padding(start = Space.S4, end = Space.S1),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Glyph(Glyphs.Find, c.secondaryLabel, size = Size.IconSmall)
            Spacer(Modifier.width(Space.S2))
            Box(Modifier.weight(1f), contentAlignment = Alignment.CenterStart) {
                if (query.isEmpty()) Txt("Find on page", Type.Body, c.tertiaryLabel)
                BasicTextField(
                    query,
                    { query = it },
                    singleLine = true,
                    textStyle = Type.Body.copy(color = c.label),
                    cursorBrush = SolidColor(c.label),
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                    keyboardActions = KeyboardActions(onSearch = { tab.web?.findNext(true) }),
                    modifier = Modifier.fillMaxWidth().focusRequester(focus),
                )
            }
            if (query.isNotEmpty()) {
                Txt(
                    if (tab.findCount == 0) "No matches" else "${tab.findIndex + 1} of ${tab.findCount}",
                    Type.Caption,
                    c.secondaryLabel,
                    Modifier.padding(horizontal = Space.S1),
                )
            }
            RoundButton(Glyphs.ChevronUp, "Previous match", { tab.web?.findNext(false) }, visual = 36.dp, layer = null, enabled = tab.findCount > 1, haptic = Haptic.Tick)
            RoundButton(Glyphs.ChevronDown, "Next match", { tab.web?.findNext(true) }, visual = 36.dp, layer = null, enabled = tab.findCount > 1, haptic = Haptic.Tick)
        }
        Box(
            Modifier
                .height(Size.Bar)
                .clickable(remember { MutableInteractionSource() }, indication = null, role = Role.Button) {
                    haptics.play(Haptic.Tap)
                    onDone()
                }
                .padding(start = Space.S4, end = Space.S1),
            contentAlignment = Alignment.Center,
        ) { Txt("Done", Type.Label, c.label) }
    }
}

/** A page's full-screen video, over everything, with the phone's bars put away. */
@Composable
fun FullScreenView(fs: FullScreen?) {
    if (fs == null) return
    val view = LocalView.current
    DisposableEffect(fs) {
        val window = (view.context as Activity).window
        val controller = WindowCompat.getInsetsController(window, view)
        controller.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        controller.hide(WindowInsetsCompat.Type.systemBars())
        onDispose { controller.show(WindowInsetsCompat.Type.systemBars()) }
    }
    key(fs) {
        AndroidView(
            factory = { context ->
                FrameLayout(context).apply {
                    setBackgroundColor(AndroidColor.BLACK)
                    (fs.view.parent as? ViewGroup)?.removeView(fs.view)
                    addView(fs.view, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
                }
            },
            modifier = Modifier.fillMaxSize(),
        )
    }
}

/** A page that couldn't be shown says why, in a line, with the one thing to do next. */
@Composable
fun ErrorPage(model: BrowserModel, tab: Tab, error: PageError) {
    val c = LocalColors.current
    Box(
        Modifier.fillMaxSize().background(c.background).clickable(remember { MutableInteractionSource() }, indication = null) {},
        contentAlignment = BiasAlignment(0f, -0.2f),
    ) {
        Column(Modifier.padding(horizontal = Space.S8), horizontalAlignment = Alignment.CenterHorizontally) {
            Box(Modifier.size(64.dp).background(c.controlFill, RoundedCornerShape(18.dp)), contentAlignment = Alignment.Center) {
                Glyph(if (error is PageError.Certificate) Glyphs.Unlocked else Glyphs.Globe, c.label, size = 30.dp)
            }
            Spacer(Modifier.height(Space.S5))
            when (error) {
                is PageError.Unreachable -> {
                    Txt("Couldn’t reach ${error.host.ifEmpty { "this page" }}", Type.TitleLarge, c.label, maxLines = 2, align = TextAlign.Center)
                    Spacer(Modifier.height(Space.S2))
                    Txt("Check your connection and try again.", Type.BodySmall, c.secondaryLabel, maxLines = 3, align = TextAlign.Center)
                    Spacer(Modifier.height(Space.S6))
                    PillButton("Try again", { model.reload(tab) })
                }
                is PageError.Certificate -> {
                    Txt("This connection isn’t private", Type.TitleLarge, c.label, maxLines = 2, align = TextAlign.Center)
                    Spacer(Modifier.height(Space.S2))
                    Txt(
                        "${error.host}’s certificate isn’t valid, so someone could read or change what’s sent. Dungaw stopped before anything was sent.",
                        Type.BodySmall,
                        c.secondaryLabel,
                        maxLines = 5,
                        align = TextAlign.Center,
                    )
                    Spacer(Modifier.height(Space.S6))
                    if (tab.canGoBack) {
                        PillButton("Go back", {
                            tab.error = null
                            tab.web?.goBack()
                        })
                    } else {
                        PillButton("Close tab", { model.close(tab) })
                    }
                }
            }
        }
    }
}

/** The reload circle that comes down with a pull past the top of a page. */
@Composable
fun PullIndicator(model: BrowserModel, modifier: Modifier = Modifier) {
    val c = LocalColors.current
    val context = LocalContext.current
    val haptics = LocalHaptics.current
    val reduced = LocalReducedMotion.current
    val threshold = remember { Web.pullToReload(context) }
    val target = (model.pull / threshold).coerceIn(0f, 1.3f)
    val p by animateFloatAsState(target, if (model.pull == 0f) Motion.sprung(Motion.arrive(), reduced) else Motion.timed(0, true), label = "pull")
    var armed by remember { mutableStateOf(false) }
    LaunchedEffect(target >= 1f) {
        if (target >= 1f && !armed) haptics.play(Haptic.Tick)
        armed = target >= 1f
    }
    if (p <= 0.01f) return
    val density = LocalDensity.current
    Box(
        modifier
            .graphicsLayer {
                alpha = (p * 1.4f).coerceIn(0f, 1f)
                translationY = with(density) { lerp(-20.dp.toPx(), 28.dp.toPx(), p.coerceAtMost(1.2f)) }
                val s = lerp(0.6f, 1f, p.coerceAtMost(1f))
                scaleX = s
                scaleY = s
                rotationZ = p * 280f
            }
            .size(40.dp)
            .glass(CircleShape, c, Layer.Popup, elevation = 10.dp),
        contentAlignment = Alignment.Center,
    ) {
        Glyph(Glyphs.Reload, if (p >= 1f) c.label else c.secondaryLabel, size = Size.IconSmall)
    }
}

/** What to do with a long-pressed link or picture. */
@Composable
fun LinkContent(model: BrowserModel, target: LinkTarget, onDone: () -> Unit, onSnack: (Snack) -> Unit) {
    val c = LocalColors.current
    val context = LocalContext.current
    val shown = target.link ?: target.image.orEmpty()
    Column(Modifier.fillMaxWidth().padding(horizontal = Space.S5).padding(bottom = Space.S4)) {
        Txt(hostOf(shown).ifEmpty { if (target.link == null) "Image" else "Link" }, Type.Title, c.label)
        Spacer(Modifier.size(2.dp))
        Txt(if (shown.startsWith("data:")) "An image in the page" else shown, Type.Caption, c.secondaryLabel, maxLines = 2)
    }
    fun openInBackground(url: String, private: Boolean) {
        val tab = model.newTab(private, url, select = false)
        onDone()
        onSnack(Snack(if (private) "Opened in a private tab" else "Opened in a new tab", undo = { model.select(tab) }, action = "Switch"))
    }
    val link = target.link
    if (link != null) {
        Group(
            rows = buildList<@Composable () -> Unit> {
                add { SettingsRow("Open in new tab", icon = Glyphs.Plus, onClick = { openInBackground(link, target.private) }) }
                if (!target.private) add { SettingsRow("Open in private tab", icon = Glyphs.Private, onClick = { openInBackground(link, true) }) }
                add {
                    SettingsRow("Copy link", icon = Glyphs.Copy, onClick = {
                        copy(context, link)
                        onDone()
                        onSnack(Snack("Link copied"))
                    })
                }
                add {
                    SettingsRow("Share link", icon = Glyphs.Share, onClick = {
                        context.startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, link), null))
                        onDone()
                    })
                }
            },
        )
    }
    val image = target.image
    if (image != null) {
        if (link != null) Gap(Space.S3)
        Group(
            rows = buildList<@Composable () -> Unit> {
                if (!image.startsWith("data:")) {
                    add { SettingsRow("Open image in new tab", icon = Glyphs.Image, onClick = { openInBackground(image, target.private) }) }
                }
                add {
                    SettingsRow("Download image", icon = Glyphs.Download, onClick = {
                        Downloads.fromLink(context as Activity, image, model.current.url, target.private)
                        onDone()
                    })
                }
            },
        )
    }
}

private fun copy(context: Context, text: String) {
    val clipboard = context.getSystemService(ClipboardManager::class.java)
    clipboard.setPrimaryClip(ClipData.newPlainText("Link", text))
}

/** Whose work Dungaw carries, and on what terms. */
@Composable
fun LicencesContent() {
    SheetTitle("Licences")
    Group(
        rows = listOf(
            @Composable { SettingsRow("Satoshi", note = "Typeface by Indian Type Foundry, under the ITF Free Font License.") },
            @Composable { SettingsRow("Filter lists", note = "EasyList, EasyPrivacy, uBlock filters and Peter Lowe’s list, each under its own licence. Downloaded, never bundled.") },
            @Composable { SettingsRow("AndroidX and Jetpack Compose", note = "By Google, under the Apache License 2.0.") },
        ),
    )
}
