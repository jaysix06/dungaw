package app.dungaw.browser

import android.content.Intent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import app.dungaw.browser.downloads.Downloads
import app.dungaw.ui.Glyph
import app.dungaw.ui.Glyphs
import app.dungaw.ui.Haptic
import app.dungaw.ui.components.ChoiceRow
import app.dungaw.ui.components.DestructiveRow
import app.dungaw.ui.components.Footnote
import app.dungaw.ui.components.Gap
import app.dungaw.ui.components.Group
import app.dungaw.ui.components.Layer
import app.dungaw.ui.components.NavRow
import app.dungaw.ui.components.OptionRow
import app.dungaw.ui.components.RoundButton
import app.dungaw.ui.components.SettingsRow
import app.dungaw.ui.components.SheetTitle
import app.dungaw.ui.components.SwitchRow
import app.dungaw.ui.components.Txt
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type

/** A list of choices: choosing one selects it and closes the sheet. No Save button. */
data class Options(
    val title: String,
    val options: List<String>,
    val chosen: Int,
    val notes: List<String?> = emptyList(),
    val footnote: String? = null,
    val onPick: (Int) -> Unit,
)

@Composable
fun OptionsContent(o: Options, onClose: () -> Unit) {
    SheetTitle(o.title)
    Group(
        rows = o.options.mapIndexed { i, label ->
            @Composable {
                OptionRow(label, i == o.chosen, o.notes.getOrNull(i)) {
                    o.onPick(i)
                    onClose()
                }
            }
        },
    )
    if (o.footnote != null) Footnote(o.footnote)
}

/** The site card, from the shield: the connection, the blocker for this site, its permissions. */
@Composable
fun SiteContent(
    model: BrowserModel,
    tab: Tab,
    onOptions: (Options) -> Unit,
    onClearData: () -> Unit,
    onSettings: () -> Unit,
) {
    val c = LocalColors.current
    val host = tab.host
    Row(Modifier.fillMaxWidth().padding(horizontal = Space.S4).padding(bottom = Space.S4), verticalAlignment = Alignment.CenterVertically) {
        SiteTile(host, tab.favicon, size = 44.dp)
        Spacer(Modifier.width(Space.S3))
        Column(Modifier.weight(1f)) {
            Txt(host, Type.Title, c.label)
            Spacer(Modifier.size(2.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                Glyph(if (tab.secure) Glyphs.Lock else Glyphs.Unlocked, c.secondaryLabel, size = 13.dp)
                Spacer(Modifier.width(4.dp))
                Txt(if (tab.secure) "Connection is secure" else "Connection isn’t secure", Type.Caption, c.secondaryLabel)
            }
        }
    }
    val levelOff = model.level == Blocker.Level.Off
    val on = model.blockerOn(host)
    Group(
        rows = listOf(
            @Composable {
                if (levelOff) {
                    ChoiceRow("Blocker", "Off", onSettings, icon = Glyphs.ShieldOff, note = "Turned off for every site in Settings.")
                } else {
                    SwitchRow(
                        "Blocker on this site",
                        on,
                        { model.setSiteBlocker(host, it) },
                        icon = if (on) Glyphs.ShieldOn else Glyphs.ShieldOff,
                        iconTint = if (on) c.shield else c.secondaryLabel,
                        note = when {
                            !on -> "Everything on this site loads."
                            tab.blocked == 0 -> "Nothing to stop on this page so far."
                            tab.blocked == 1 -> "1 ad or tracker stopped on this page."
                            else -> "${tab.blocked} ads and trackers stopped on this page."
                        },
                        onColor = c.shield,
                    )
                }
            },
            @Composable {
                SwitchRow(
                    "Keep the screen on",
                    host in model.screenOnSites,
                    { model.setScreenOn(host, it) },
                    icon = Glyphs.Sleep,
                    note = "While this site is open, the screen stays on.",
                )
            },
        ),
    )
    Gap(Space.S3)
    fun permissionRow(access: SiteAccess, icon: androidx.compose.ui.graphics.vector.ImageVector): @Composable () -> Unit = {
        val p = model.permission(host, access, tab.private)
        ChoiceRow(access.label, p.label, icon = icon, onClick = {
            onOptions(
                Options(
                    title = access.label,
                    options = Permission.entries.map { it.label },
                    chosen = p.ordinal,
                    footnote = if (tab.private) "Kept for $host until private tabs close." else "Remembered for $host.",
                ) { model.setPermission(host, access, tab.private, Permission.entries[it]) },
            )
        })
    }
    Group(
        rows = listOf(
            permissionRow(SiteAccess.Location, Glyphs.Location),
            permissionRow(SiteAccess.Camera, Glyphs.Camera),
        ),
    )
    Gap(Space.S3)
    Group(rows = listOf(@Composable { DestructiveRow("Clear this site’s data", onClearData) }))
}

/** The ⋯ menu: the page's own actions on top, then tabs, keeping pages, and Settings. */
@Composable
fun MenuContent(
    model: BrowserModel,
    tab: Tab,
    onClose: () -> Unit,
    onNewTab: (Boolean) -> Unit,
    onFind: () -> Unit,
    onLibrary: () -> Unit,
    onDownloads: () -> Unit,
    onSettings: () -> Unit,
    onBookmarked: (Boolean) -> Unit,
) {
    val context = LocalContext.current
    Row(
        Modifier.fillMaxWidth().padding(horizontal = Space.S3).padding(bottom = Space.S4),
        horizontalArrangement = Arrangement.SpaceEvenly,
    ) {
        PageAction(Glyphs.Back, "Back", enabled = tab.canGoBack) { tab.web?.goBack(); onClose() }
        PageAction(Glyphs.Forward, "Forward", enabled = tab.canGoForward) { tab.web?.goForward(); onClose() }
        if (tab.loading) {
            PageAction(Glyphs.Close, "Stop", enabled = !tab.blank) { tab.web?.stopLoading(); onClose() }
        } else {
            PageAction(Glyphs.Reload, "Reload", enabled = !tab.blank) { tab.web?.reload(); onClose() }
        }
        PageAction(Glyphs.Share, "Share", enabled = !tab.blank) {
            val send = Intent(Intent.ACTION_SEND).apply {
                type = "text/plain"
                putExtra(Intent.EXTRA_TEXT, tab.url)
                putExtra(Intent.EXTRA_SUBJECT, tab.title)
            }
            context.startActivity(Intent.createChooser(send, null))
            onClose()
        }
    }
    Group(
        rows = listOf(
            @Composable { SettingsRow("New tab", icon = Glyphs.Plus, onClick = { onNewTab(false) }) },
            @Composable { SettingsRow("New private tab", icon = Glyphs.Private, onClick = { onNewTab(true) }) },
        ),
    )
    Gap(Space.S3)
    val marked = !tab.blank && model.isBookmarked(tab.url)
    Group(
        rows = buildList<@Composable () -> Unit> {
            if (!tab.blank) {
                add {
                    SettingsRow(
                        if (marked) "Remove bookmark" else "Bookmark this page",
                        icon = if (marked) Glyphs.StarFilled else Glyphs.Star,
                        onClick = { onBookmarked(model.toggleBookmark(tab)) },
                    )
                }
            }
            if (!tab.blank) add { SettingsRow("Find on page", icon = Glyphs.Find, onClick = onFind) }
            add { NavRow("Bookmarks and history", onLibrary, icon = Glyphs.Clock) }
            add { NavRow("Downloads", onDownloads, icon = Glyphs.Download, note = Downloads.running.size.takeIf { it > 0 }?.let { if (it == 1) "1 downloading" else "$it downloading" }) }
            if (!tab.blank) {
                add {
                    SwitchRow("Desktop site", tab.desktop, {
                        tab.desktop = it
                        tab.desktopAgent(it)
                    }, icon = Glyphs.Desktop)
                }
            }
        },
    )
    Gap(Space.S3)
    Group(
        rows = buildList<@Composable () -> Unit> {
            // Where the dot on ⋯ leads.
            Updates.available?.let { update ->
                add {
                    SettingsRow(
                        "Install update",
                        icon = Glyphs.Update,
                        note = "Version ${update.version} is ready.",
                        onClick = {
                            Updates.install(context as android.app.Activity)
                            onClose()
                        },
                    )
                }
            }
            add { NavRow("Settings", onSettings, icon = Glyphs.Settings) }
        },
    )
}

@Composable
private fun PageAction(icon: androidx.compose.ui.graphics.vector.ImageVector, label: String, enabled: Boolean, onClick: () -> Unit) {
    val c = LocalColors.current
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        RoundButton(icon, label, onClick, visual = 52.dp, layer = Layer.Control, enabled = enabled, haptic = Haptic.Tap)
        Txt(label, Type.Caption, if (enabled) c.secondaryLabel else c.tertiaryLabel, align = TextAlign.Center)
    }
}
