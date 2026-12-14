package app.dungaw.browser

import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.draw.clip
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.Image
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandHorizontally
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.shrinkHorizontally
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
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
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.unit.dp
import androidx.compose.ui.util.lerp
import app.dungaw.ui.Glyph
import app.dungaw.ui.Glyphs
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.components.Layer
import app.dungaw.ui.components.RoundButton
import app.dungaw.ui.components.Txt
import app.dungaw.ui.components.glass
import app.dungaw.ui.components.pressScale
import app.dungaw.ui.components.pressWash
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import app.dungaw.ui.theme.Shapes
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type

/**
 * The one bar, at the foot of the screen where the thumb is: back, the address capsule
 * (shield · site · ⋯) and the tabs. Reading down a page folds it to the site's name;
 * tapping the name opens it for typing, with suggestions from history and bookmarks above.
 */
@Composable
fun AddressBar(
    model: BrowserModel,
    tab: Tab,
    editing: Boolean,
    onEdit: (Boolean) -> Unit,
    onShield: () -> Unit,
    onMenu: () -> Unit,
    onTabs: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val reduced = LocalReducedMotion.current
    val folded = model.barFolded && !editing && !tab.blank
    val fold = animateFloatAsState(if (folded) 1f else 0f, Motion.sprung(spring(0.9f, 420f), reduced), label = "fold")
    var field by remember { mutableStateOf(TextFieldValue()) }
    LaunchedEffect(editing) {
        if (editing) field = TextFieldValue(tab.url, TextRange(0, tab.url.length))
    }
    val submit = { text: String ->
        if (text.isNotBlank()) {
            model.go(text)
            onEdit(false)
        }
    }

    Column(
        modifier
            .fillMaxWidth()
            .windowInsetsPadding(WindowInsets.navigationBars.union(WindowInsets.ime))
            .padding(bottom = Space.S2),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        AnimatedVisibility(
            visible = editing,
            enter = fadeIn(Motion.timed(Motion.STANDARD, reduced)) + slideInVertically(Motion.sprung(Motion.arrive(), reduced)) { it / 6 },
            exit = fadeOut(Motion.timed(Motion.FAST, reduced)) + slideOutVertically(Motion.timed(Motion.FAST, reduced)) { it / 8 },
        ) {
            Suggestions(model, field.text, onPick = { submit(it) }, modifier = Modifier.padding(horizontal = Space.S4).padding(bottom = Space.S2))
        }
        Box(Modifier.fillMaxWidth(), contentAlignment = Alignment.BottomCenter) {
            Row(
                Modifier
                    .widthIn(max = Size.BarMaxWidth + if (editing) 120.dp else 0.dp)
                    .fillMaxWidth()
                    .padding(horizontal = Space.S4)
                    .graphicsLayer {
                        val f = fold.value
                        alpha = (1f - f * 1.6f).coerceIn(0f, 1f)
                        val s = lerp(1f, 0.8f, f)
                        scaleX = s
                        scaleY = s
                        translationY = f * 18.dp.toPx()
                    },
                verticalAlignment = Alignment.CenterVertically,
            ) {
                AnimatedVisibility(
                    visible = !editing,
                    enter = fadeIn(Motion.timed(Motion.STANDARD, reduced)) + expandHorizontally(Motion.sprung(Motion.move(), reduced)) + scaleIn(initialScale = 0.7f),
                    exit = fadeOut(Motion.timed(Motion.FAST, reduced)) + shrinkHorizontally(Motion.sprung(Motion.move(), reduced)) + scaleOut(targetScale = 0.7f),
                ) {
                    Row {
                        RoundButton(
                            Glyphs.Back, "Back", { tab.web?.goBack() },
                            visual = Size.Bar, layer = Layer.Bar, enabled = tab.canGoBack && !folded,
                        )
                        Spacer(Modifier.width(Space.S1))
                    }
                }
                Capsule(
                    model, tab, editing, field,
                    onField = { field = it },
                    onEdit = onEdit,
                    onSubmit = submit,
                    onShield = onShield,
                    onMenu = onMenu,
                    enabled = !folded,
                    modifier = Modifier.weight(1f),
                )
                AnimatedVisibility(
                    visible = !editing,
                    enter = fadeIn(Motion.timed(Motion.STANDARD, reduced)) + expandHorizontally(Motion.sprung(Motion.move(), reduced)) + scaleIn(initialScale = 0.7f),
                    exit = fadeOut(Motion.timed(Motion.FAST, reduced)) + shrinkHorizontally(Motion.sprung(Motion.move(), reduced)) + scaleOut(targetScale = 0.7f),
                ) {
                    Row {
                        Spacer(Modifier.width(Space.S1))
                        TabsButton(model.tabs.count { it.private == tab.private }, onTabs, onNew = { model.newTab(tab.private); onEdit(true) }, enabled = !folded)
                    }
                }
                AnimatedVisibility(
                    visible = editing,
                    enter = fadeIn(Motion.timed(Motion.STANDARD, reduced, delay = 60)) + expandHorizontally(Motion.sprung(Motion.move(), reduced)),
                    exit = fadeOut(Motion.timed(Motion.FAST, reduced)) + shrinkHorizontally(Motion.sprung(Motion.move(), reduced)),
                ) {
                    val haptics = LocalHaptics.current
                    Box(
                        Modifier
                            .height(Size.Bar)
                            .clickable(remember { MutableInteractionSource() }, indication = null, role = Role.Button) {
                                haptics.play(Haptic.Tap)
                                onEdit(false)
                            }
                            .padding(start = Space.S4, end = Space.S1),
                        contentAlignment = Alignment.Center,
                    ) { Txt("Cancel", Type.Label, LocalColors.current.label) }
                }
            }
            FoldedPill(tab, fold, onOpen = {
                model.barHeld = true
                model.barFolded = false
            })
        }
    }
}

@Composable
private fun Capsule(
    model: BrowserModel,
    tab: Tab,
    editing: Boolean,
    field: TextFieldValue,
    onField: (TextFieldValue) -> Unit,
    onEdit: (Boolean) -> Unit,
    onSubmit: (String) -> Unit,
    onShield: () -> Unit,
    onMenu: () -> Unit,
    enabled: Boolean,
    modifier: Modifier,
) {
    val c = LocalColors.current
    val reduced = LocalReducedMotion.current
    val haptics = LocalHaptics.current
    val source = remember { MutableInteractionSource() }
    Box(
        modifier
            .height(Size.Bar)
            .glass(Shapes.Pill, c, Layer.Bar)
            .progressLine(tab),
    ) {
        AnimatedContent(
            editing,
            transitionSpec = { fadeIn(Motion.timed(Motion.FAST, reduced)) togetherWith fadeOut(Motion.timed(90, reduced)) },
            label = "capsule",
        ) { isEditing ->
            if (isEditing) {
                val focus = remember { FocusRequester() }
                val keyboard = LocalSoftwareKeyboardController.current
                LaunchedEffect(Unit) {
                    focus.requestFocus()
                    // The IME connects a moment after focus; asking at once can leave the keyboard down.
                    kotlinx.coroutines.delay(60)
                    keyboard?.show()
                }
                Row(Modifier.height(Size.Bar).padding(start = Space.S4), verticalAlignment = Alignment.CenterVertically) {
                    Glyph(if (tab.private) Glyphs.Private else Glyphs.Search, c.secondaryLabel, size = Size.IconSmall)
                    Spacer(Modifier.width(Space.S2))
                    Box(Modifier.weight(1f), contentAlignment = Alignment.CenterStart) {
                        if (field.text.isEmpty()) {
                            Txt(if (tab.private) "Search privately or enter address" else "Search or enter address", Type.Body, c.tertiaryLabel)
                        }
                        BasicTextField(
                            field,
                            onField,
                            singleLine = true,
                            textStyle = Type.Body.copy(color = c.label),
                            cursorBrush = SolidColor(c.label),
                            keyboardOptions = KeyboardOptions(
                                capitalization = KeyboardCapitalization.None,
                                autoCorrectEnabled = false,
                                keyboardType = KeyboardType.Uri,
                                imeAction = ImeAction.Go,
                            ),
                            keyboardActions = KeyboardActions(onGo = { onSubmit(field.text) }),
                            modifier = Modifier.fillMaxWidth().focusRequester(focus).semantics { contentDescription = "Address" },
                        )
                    }
                    if (field.text.isNotEmpty()) {
                        RoundButton(Glyphs.Close, "Clear", { onField(TextFieldValue()) }, visual = 28.dp, layer = Layer.Control, tint = c.secondaryLabel)
                    } else {
                        Spacer(Modifier.width(Space.S3))
                    }
                }
            } else {
                Row(Modifier.height(Size.Bar), verticalAlignment = Alignment.CenterVertically) {
                    ShieldButton(model, tab, enabled, onShield)
                    Row(
                        Modifier
                            .weight(1f)
                            .height(Size.Bar)
                            .pressScale(source, 0.97f)
                            .clickable(source, indication = null, enabled = enabled, role = Role.Button) {
                                haptics.play(Haptic.Tap)
                                onEdit(true)
                            },
                        horizontalArrangement = Arrangement.Center,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        if (tab.private) {
                            Glyph(Glyphs.Private, c.secondaryLabel, size = 14.dp)
                            Spacer(Modifier.width(6.dp))
                        }
                        if (tab.blank) {
                            Txt("Search or address", Type.Body, c.secondaryLabel)
                        } else {
                            Txt(tab.host, Type.Body.copy(fontWeight = androidx.compose.ui.text.font.FontWeight.SemiBold), c.label)
                        }
                    }
                    Box {
                        RoundButton(Glyphs.More, if (Updates.available != null) "More options, update ready" else "More options", onMenu, visual = 40.dp, layer = null, enabled = enabled)
                        // A newer Dungaw is ready: one small dot, nothing louder.
                        if (Updates.available != null) {
                            Box(
                                Modifier
                                    .align(Alignment.TopEnd)
                                    .padding(top = 12.dp, end = 10.dp)
                                    .size(7.dp)
                                    .background(c.label, androidx.compose.foundation.shape.CircleShape),
                            )
                        }
                    }
                }
            }
        }
    }
}

/** The shield: the blocker's green while it's on for this site, grey and struck through when off. */
@Composable
private fun ShieldButton(model: BrowserModel, tab: Tab, enabled: Boolean, onShield: () -> Unit) {
    val c = LocalColors.current
    if (tab.blank) {
        Box(Modifier.size(Size.Touch), contentAlignment = Alignment.Center) {
            Glyph(Glyphs.Search, c.secondaryLabel, size = Size.IconSmall)
        }
        return
    }
    val on = model.blockerOn(tab.host)
    AnimatedContent(
        on,
        transitionSpec = { (fadeIn(tween(Motion.FAST)) + scaleIn(initialScale = 0.6f)) togetherWith (fadeOut(tween(90)) + scaleOut(targetScale = 0.6f)) },
        label = "shield",
    ) { isOn ->
        RoundButton(
            if (isOn) Glyphs.ShieldOn else Glyphs.ShieldOff,
            if (isOn) "Blocker on for this site" else "Blocker off for this site",
            onShield,
            visual = 40.dp,
            layer = null,
            enabled = enabled,
            tint = if (isOn) c.shield else c.secondaryLabel,
        )
    }
}

/** The tabs button: the count in a rounded square. Held, it opens a new tab. */
@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun TabsButton(count: Int, onClick: () -> Unit, onNew: () -> Unit, enabled: Boolean) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val source = remember { MutableInteractionSource() }
    Box(
        Modifier
            .size(Size.Bar)
            .pressScale(source, 0.9f)
            .glass(CircleShape, c, Layer.Bar)
            .combinedClickable(
                interactionSource = source,
                indication = null,
                enabled = enabled,
                role = Role.Button,
                onClickLabel = "Show tabs",
                onLongClick = {
                    haptics.play(Haptic.Expand)
                    onNew()
                },
                onClick = {
                    haptics.play(Haptic.Tap)
                    onClick()
                },
            )
            .semantics { contentDescription = "$count tabs" },
        contentAlignment = Alignment.Center,
    ) {
        Box(
            Modifier
                .size(21.dp)
                .border(1.6.dp, c.label, RoundedCornerShape(6.dp)),
            contentAlignment = Alignment.Center,
        ) {
            AnimatedContent(
                count,
                transitionSpec = {
                    val up = targetState > initialState
                    (slideInVertically(Motion.press()) { if (up) it else -it } + fadeIn(tween(Motion.FAST))) togetherWith
                        (slideOutVertically(tween(Motion.FAST)) { if (up) -it else it } + fadeOut(tween(90)))
                },
                label = "count",
            ) { n -> Txt(if (n > 99) "∞" else "$n", Type.Badge, c.label) }
        }
    }
}

/**
 * The bar tucked away: a small glass pill with the site's icon, so the page has the screen. A tap
 * or a swipe up on it opens the bar again; it takes touches across a full 48 dp target.
 */
@Composable
private fun FoldedPill(tab: Tab, fold: androidx.compose.runtime.State<Float>, onOpen: () -> Unit) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val folded = fold.value > 0.5f
    val open = {
        haptics.play(Haptic.Expand)
        onOpen()
    }
    Box(
        Modifier
            .size(width = 96.dp, height = 48.dp)
            // Only a tucked pill takes touches: open, the capsule under it gets them.
            .then(
                if (folded) {
                    Modifier
                        .semantics { contentDescription = tab.host }
                        .clickable(remember { MutableInteractionSource() }, indication = null, onClickLabel = "Show the address bar", onClick = open)
                        .pointerInput(Unit) {
                            var pulled = 0f
                            detectVerticalDragGestures(
                                onDragStart = { pulled = 0f },
                                onVerticalDrag = { change, dy ->
                                    pulled += dy
                                    if (pulled < -12.dp.toPx()) {
                                        pulled = Float.NEGATIVE_INFINITY
                                        change.consume()
                                        open()
                                    }
                                },
                            )
                        }
                } else {
                    Modifier
                },
            ),
        contentAlignment = Alignment.BottomCenter,
    ) {
        Box(
            Modifier
                .graphicsLayer {
                    val f = fold.value
                    alpha = ((f - 0.35f) / 0.65f).coerceIn(0f, 1f)
                    // It grows out of the bar as the bar shrinks into it.
                    val s = lerp(1.7f, 1f, f)
                    scaleX = s
                    scaleY = s
                    translationY = (1f - f) * -12.dp.toPx()
                    transformOrigin = androidx.compose.ui.graphics.TransformOrigin(0.5f, 1f)
                }
                .size(width = 52.dp, height = Size.BarFolded)
                .glass(Shapes.Pill, c, Layer.Bar, elevation = 10.dp)
                .progressLine(tab),
            contentAlignment = Alignment.Center,
        ) {
            val icon = tab.favicon
            when {
                tab.private -> Glyph(Glyphs.Private, c.label, size = 14.dp)
                icon != null -> Image(icon, null, Modifier.size(15.dp).clip(RoundedCornerShape(4.dp)), contentScale = ContentScale.Fit)
                else -> Glyph(if (tab.secure) Glyphs.Lock else Glyphs.Globe, c.secondaryLabel, size = 13.dp)
            }
        }
    }
}

/**
 * A thin line along the foot of a bar while the page loads, in the site's colour (else the ink's grey). It
 * follows the load on a spring and fades once the page is in.
 */
@Composable
private fun Modifier.progressLine(tab: Tab): Modifier {
    val c = LocalColors.current
    val reduced = LocalReducedMotion.current
    val target = if (tab.loading) tab.progress.coerceIn(0.08f, 1f) else 1f
    val p = animateFloatAsState(target, Motion.sprung(spring(1f, 120f), reduced), label = "progress")
    val a = animateFloatAsState(if (tab.loading) 1f else 0f, Motion.timed(if (tab.loading) 90 else 420, reduced), label = "progressAlpha")
    return drawWithContent {
        drawContent()
        val alpha = a.value
        if (alpha > 0f) {
            val h = 2.dp.toPx()
            drawRoundRect(
                (if (c.accent.alpha > 0f) c.accent.copy(alpha = c.accent.alpha * 0.9f * alpha) else c.label.copy(alpha = 0.55f * alpha)),
                topLeft = Offset(size.height / 2, size.height - h - 1.5.dp.toPx()),
                size = androidx.compose.ui.geometry.Size((size.width - size.height) * p.value, h),
                cornerRadius = CornerRadius(h / 2),
            )
        }
    }
}

/** Above the bar while typing: Search for what's typed, then matches from history and bookmarks. */
@Composable
private fun Suggestions(model: BrowserModel, query: String, onPick: (String) -> Unit, modifier: Modifier) {
    val c = LocalColors.current
    val items = model.suggest(query)
    if (query.isBlank() && items.isEmpty()) return
    Column(
        modifier
            .widthIn(max = Size.BarMaxWidth + 120.dp)
            .fillMaxWidth()
            .glass(RoundedCornerShape(24.dp), c, Layer.Popup, elevation = 16.dp)
            .padding(vertical = Space.S2),
    ) {
        if (query.isNotBlank()) {
            val resolved = model.resolve(query)
            val isAddress = !resolved.startsWith(model.engine.query)
            SuggestionRow(
                icon = { Glyph(if (isAddress) Glyphs.Globe else Glyphs.Search, c.label, size = Size.IconSmall) },
                title = if (isAddress) hostOf(resolved) else "“${query.trim()}”",
                subtitle = if (isAddress) "Go to this address" else "Search with ${model.engine.label}",
                onClick = { onPick(query) },
            )
        } else {
            Txt("Recent", Type.Overline, c.secondaryLabel, Modifier.padding(horizontal = Space.S4, vertical = Space.S1))
        }
        items.forEach { (url, title) ->
            SuggestionRow(
                icon = { SiteTile(hostOf(url), null, size = 32.dp) },
                title = title.ifBlank { hostOf(url) },
                subtitle = hostOf(url) + if (model.isBookmarked(url)) " · Bookmark" else "",
                onClick = { onPick(url) },
            )
        }
    }
}

@Composable
private fun SuggestionRow(icon: @Composable () -> Unit, title: String, subtitle: String, onClick: () -> Unit) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val source = remember { MutableInteractionSource() }
    Row(
        Modifier
            .fillMaxWidth()
            .height(56.dp)
            .padding(horizontal = Space.S2)
            .pressWash(source, c.pressedFill)
            .clickable(source, indication = null, role = Role.Button) {
                haptics.play(Haptic.Tap)
                onClick()
            }
            .padding(horizontal = Space.S2),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(32.dp), contentAlignment = Alignment.Center) { icon() }
        Spacer(Modifier.width(Space.S3))
        Column(Modifier.weight(1f)) {
            Txt(title, Type.Body, c.label)
            Txt(subtitle, Type.Caption, c.secondaryLabel)
        }
    }
}
