package app.dungaw.browser

import android.app.Activity
import android.view.ViewGroup
import android.widget.FrameLayout
import androidx.activity.compose.BackHandler
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.BiasAlignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.view.WindowCompat
import app.dungaw.ui.Glyph
import app.dungaw.ui.Glyphs
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.components.Alert
import app.dungaw.ui.components.Sheet
import app.dungaw.ui.components.Snack
import app.dungaw.ui.components.SnackPill
import app.dungaw.ui.components.Txt
import app.dungaw.ui.theme.DungawTheme
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type

@Composable
fun DungawApp(model: BrowserModel) {
    val dark = when (model.theme) {
        ThemeChoice.System -> isSystemInDarkTheme()
        ThemeChoice.Light -> false
        ThemeChoice.Dark -> true
    }
    DungawTheme(dark) { Browser(model) }
}

private enum class SheetKind { Site, Menu }

private data class Ask(val title: String, val message: String, val confirm: String, val run: () -> Unit)

/**
 * The whole app is one screen: the page, the bar floating over it, and what opens over
 * them (the tabs, a sheet, a pushed page). Every layer reads one model.
 */
@Composable
private fun Browser(model: BrowserModel) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val tab = model.current
    var editing by remember { mutableStateOf(false) }
    var tabsOpen by remember { mutableStateOf(false) }
    var settingsOpen by remember { mutableStateOf(false) }
    var libraryOpen by remember { mutableStateOf(false) }
    var sheet by remember { mutableStateOf<SheetKind?>(null) }
    var lastSheet by remember { mutableStateOf(SheetKind.Menu) }
    var options by remember { mutableStateOf<Options?>(null) }
    var lastOptions by remember { mutableStateOf<Options?>(null) }
    var ask by remember { mutableStateOf<Ask?>(null) }
    var lastAsk by remember { mutableStateOf<Ask?>(null) }
    var snack by remember { mutableStateOf<Snack?>(null) }
    if (sheet != null) lastSheet = sheet!!
    if (options != null) lastOptions = options
    if (ask != null) lastAsk = ask

    fun openTabs() {
        editing = false
        Web.capture(tab)
        haptics.play(Haptic.Expand)
        tabsOpen = true
    }

    fun newTab(private: Boolean) {
        sheet = null
        tabsOpen = false
        model.newTab(private)
        editing = true
    }

    // The strip above the page wears the site's own colour, crossfading as pages change.
    val pageColour = if (model.siteColours && !tab.blank && !tab.private) tab.pageColor ?: c.background else c.background
    val strip by animateColorAsState(pageColour, Motion.timed(380, LocalReducedMotion.current), label = "strip")
    val view = LocalView.current
    val lightIcons = if (tabsOpen || settingsOpen || libraryOpen) !c.dark else strip.luminance() > 0.55f
    SideEffect {
        val window = (view.context as Activity).window
        WindowCompat.getInsetsController(window, view).isAppearanceLightStatusBars = lightIcons
    }

    // Back steps back through the page's own history first.
    BackHandler(tab.canGoBack && !editing) { tab.web?.goBack() }

    Box(Modifier.fillMaxSize().background(c.background)) {
        Column(Modifier.fillMaxSize()) {
            Box(Modifier.fillMaxWidth().background(strip).windowInsetsPadding(WindowInsets.statusBars))
            Box(Modifier.weight(1f).fillMaxWidth()) {
                PageView(model, tab)
                if (tab.blank) BlankPage(tab.private)
            }
        }

        // While typing, the page dims behind the bar; a tap on it puts the bar away.
        val dim by animateFloatAsState(if (editing) 1f else 0f, Motion.timed(Motion.STANDARD, LocalReducedMotion.current), label = "dim")
        if (dim > 0f) {
            Box(
                Modifier
                    .fillMaxSize()
                    .graphicsLayer { alpha = dim }
                    .background(c.scrim)
                    .clickable(remember { MutableInteractionSource() }, indication = null) { editing = false },
            )
        }

        AddressBar(
            model,
            tab,
            editing,
            onEdit = { editing = it },
            onShield = {
                haptics.play(Haptic.Tap)
                sheet = SheetKind.Site
            },
            onMenu = { sheet = SheetKind.Menu },
            onTabs = ::openTabs,
            modifier = Modifier.align(Alignment.BottomCenter),
        )
        if (editing) BackHandler { editing = false }

        SnackPill(
            snack,
            onGone = { snack = null },
            modifier = Modifier
                .align(Alignment.BottomCenter)
                .windowInsetsPadding(WindowInsets.navigationBars)
                .padding(bottom = Size.Bar + Space.S6),
        )

        TabsOverview(
            model,
            tabsOpen,
            onDone = { tabsOpen = false },
            onClosed = { closed ->
                model.close(closed)
                snack = Snack("Tab closed", undo = { model.undoClose() })
            },
            onNewTab = ::newTab,
        )

        SettingsPage(
            model,
            settingsOpen,
            onBack = { settingsOpen = false },
            onOptions = { options = it },
            onClearHistory = {
                val n = model.history.size
                ask = Ask(
                    "Clear history?",
                    if (n == 0) "There’s nothing in history yet." else "${plural(n, "page")} will be removed from this phone. Bookmarks stay.",
                    "Clear",
                ) {
                    model.clearHistory()
                    snack = Snack("History cleared")
                }
            },
        )

        LibraryPage(
            model,
            libraryOpen,
            onBack = { libraryOpen = false },
            onOpen = { url ->
                libraryOpen = false
                model.go(url)
            },
            onRemoved = { text, undo -> snack = Snack(text, undo) },
        )

        Sheet(sheet != null, onDismiss = { sheet = null }) {
            when (lastSheet) {
                SheetKind.Site -> SiteContent(
                    model,
                    tab,
                    onOptions = { options = it },
                    onClearData = {
                        ask = Ask(
                            "Clear data for ${tab.host}?",
                            "Its cookies and stored data will be removed from this phone, and you’ll be signed out of it.",
                            "Clear",
                        ) {
                            model.clearSiteData(tab)
                            sheet = null
                            snack = Snack("Data for ${tab.host} cleared")
                        }
                    },
                    onSettings = {
                        sheet = null
                        settingsOpen = true
                    },
                )
                SheetKind.Menu -> MenuContent(
                    model,
                    tab,
                    onClose = { sheet = null },
                    onNewTab = ::newTab,
                    onLibrary = {
                        sheet = null
                        libraryOpen = true
                    },
                    onSettings = {
                        sheet = null
                        settingsOpen = true
                    },
                    onBookmarked = { on ->
                        sheet = null
                        snack = Snack(if (on) "Bookmarked" else "Bookmark removed")
                    },
                )
            }
        }

        Sheet(options != null, onDismiss = { options = null }) {
            lastOptions?.let { OptionsContent(it) { options = null } }
        }

        val a = lastAsk
        Alert(
            open = ask != null,
            title = a?.title.orEmpty(),
            message = a?.message.orEmpty(),
            confirm = a?.confirm.orEmpty(),
            onConfirm = {
                a?.run?.invoke()
                ask = null
            },
            onDismiss = { ask = null },
        )
    }
}

/**
 * The page: one container that holds whichever tab's WebView is current. A tab's WebView is
 * made the first time it has somewhere to go, and kept while the tab is open.
 */
@Composable
private fun PageView(model: BrowserModel, tab: Tab) {
    val context = LocalContext.current
    val c = LocalColors.current
    val blank = tab.blank
    AndroidView(
        factory = { FrameLayout(it) },
        modifier = Modifier.fillMaxSize(),
        update = { frame ->
            val web = tab.web ?: if (!blank) Web.create(context as Activity, model, tab, c.background) else null
            if (web == null) {
                frame.removeAllViews()
            } else if (frame.getChildAt(0) !== web) {
                frame.removeAllViews()
                (web.parent as? ViewGroup)?.removeView(web)
                frame.addView(web, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
            }
        },
    )
}

/** A blank tab is quiet: the window, one line, and the bar waiting below. */
@Composable
private fun BlankPage(private: Boolean) {
    val c = LocalColors.current
    Box(Modifier.fillMaxSize().background(c.background), contentAlignment = BiasAlignment(0f, -0.2f)) {
        Column(horizontalAlignment = Alignment.CenterHorizontally) {
            if (private) {
                Box(Modifier.size(64.dp).background(c.controlFill, androidx.compose.foundation.shape.RoundedCornerShape(18.dp)), contentAlignment = Alignment.Center) {
                    Glyph(Glyphs.Private, c.label, size = 30.dp)
                }
                Spacer(Modifier.height(Space.S5))
                Txt("Private tab", Type.TitleLarge, c.label)
                Spacer(Modifier.height(Space.S2))
                Txt(
                    if (Web.privateProfiles) "Nothing you do here is kept. Its history, cookies and data go when it closes."
                    else "Nothing you do here is added to history.",
                    Type.BodySmall,
                    c.secondaryLabel,
                    Modifier.padding(horizontal = Space.S12),
                    maxLines = 3,
                    align = TextAlign.Center,
                )
            } else {
                WindowMark(64.dp)
                Spacer(Modifier.height(Space.S5))
                Txt("A quieter window to the web.", Type.BodySmall, c.secondaryLabel)
            }
        }
    }
}
