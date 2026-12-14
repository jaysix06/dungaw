package app.dungaw.browser

import android.text.format.DateUtils
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.items
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import app.dungaw.browser.downloads.Download
import app.dungaw.browser.downloads.DownloadState
import app.dungaw.browser.downloads.Downloads
import app.dungaw.browser.downloads.sizeLabel
import app.dungaw.ui.Glyph
import app.dungaw.ui.Glyphs
import app.dungaw.ui.components.Gap
import app.dungaw.ui.components.Layer
import app.dungaw.ui.components.NavRow
import app.dungaw.ui.components.RoundButton
import app.dungaw.ui.components.Snack
import app.dungaw.ui.theme.Corner
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.components.ChoiceRow
import app.dungaw.ui.components.DestructiveRow
import app.dungaw.ui.components.EmptyState
import app.dungaw.ui.components.Footnote
import app.dungaw.ui.components.Group
import app.dungaw.ui.components.GroupHeader
import app.dungaw.ui.components.LargeTitle
import app.dungaw.ui.components.Segmented
import app.dungaw.ui.components.SettingsRow
import app.dungaw.ui.components.SwitchRow
import app.dungaw.ui.components.Txt
import app.dungaw.ui.components.pressWash
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type

/** Settings: every change applies at once. */
@Composable
fun SettingsPage(
    model: BrowserModel,
    open: Boolean,
    onBack: () -> Unit,
    onOptions: (Options) -> Unit,
    onClearHistory: () -> Unit,
    onLicences: () -> Unit,
    onWelcome: () -> Unit,
) {
    PushedPage(open, onBack) {
        item { LargeTitle("Settings", Modifier.padding(bottom = Space.S2)) }
        item {
            Column(Modifier.widthIn(max = Size.PageMaxWidth)) {
                if (DefaultBrowser.available) {
                    val main = androidx.compose.ui.platform.LocalContext.current as app.dungaw.MainActivity
                    GroupHeader("Default browser")
                    Group(
                        rows = listOf(
                            @Composable {
                                if (DefaultBrowser.held) {
                                    SettingsRow(
                                        "Dungaw is the default",
                                        icon = Glyphs.Check,
                                        note = "Links from other apps open here. Change it in Android’s settings.",
                                        onClick = { DefaultBrowser.openSettings(main) },
                                    )
                                } else {
                                    NavRow(
                                        "Make Dungaw the default",
                                        { main.makeDefault() },
                                        icon = Glyphs.Globe,
                                        note = "Links from other apps will open here.",
                                    )
                                }
                            },
                        ),
                    )
                }

                GroupHeader("Search")
                Group(
                    rows = listOf(
                        @Composable {
                            ChoiceRow("Search engine", model.engine.label, icon = Glyphs.Search, onClick = {
                                onOptions(
                                    Options(
                                        "Search engine",
                                        Engine.entries.map { it.label },
                                        model.engine.ordinal,
                                        footnote = "What you type is sent only when you press Go.",
                                    ) { model.chooseEngine(Engine.entries[it]) },
                                )
                            })
                        },
                    ),
                )

                GroupHeader("Blocker")
                Group(
                    rows = buildList<@Composable () -> Unit> {
                        add {
                            Column(Modifier.padding(Space.S4)) {
                                Segmented(
                                    Blocker.Level.entries.map { it.label },
                                    model.level.ordinal,
                                    { model.chooseLevel(Blocker.Level.entries[it]) },
                                    Modifier.fillMaxWidth(),
                                )
                            }
                        }
                        if (model.level != Blocker.Level.Off) {
                            add {
                                val updated = Shield.lastUpdated
                                SettingsRow(
                                    "Update lists now",
                                    icon = Glyphs.Reload,
                                    note = when {
                                        Shield.building -> "Reading the lists…"
                                        updated == null -> "Downloading the lists. A short built-in list is used meanwhile."
                                        else -> "Updated " + DateUtils.getRelativeTimeSpanString(updated, System.currentTimeMillis(), DateUtils.MINUTE_IN_MILLIS) + ". They’re refreshed once a day."
                                    },
                                    onClick = { Shield.refresh(force = true) },
                                )
                            }
                        }
                    },
                )
                Footnote(
                    model.level.note +
                        (if (model.allowedSites.isNotEmpty()) " Off for ${plural(model.allowedSites.size, "site")} you chose." else "") +
                        (if (model.level != Blocker.Level.Off && Shield.skipped > 0) " ${plural(Shield.skipped, "rule")} Dungaw can’t use yet are skipped." else ""),
                )

                GroupHeader("Appearance")
                Group(
                    rows = listOf(
                        @Composable {
                            ChoiceRow("Theme", model.theme.label, icon = Glyphs.Moon, onClick = {
                                onOptions(Options("Theme", ThemeChoice.entries.map { it.label }, model.theme.ordinal) { model.chooseTheme(ThemeChoice.entries[it]) })
                            })
                        },
                        @Composable {
                            SwitchRow(
                                "Site colours",
                                model.siteColours,
                                model::chooseSiteColours,
                                icon = Glyphs.Globe,
                                note = "Dungaw takes on the colour of the site you’re on.",
                            )
                        },
                        @Composable {
                            SwitchRow(
                                "Tuck the bar away",
                                model.foldBar,
                                model::chooseFoldBar,
                                icon = Glyphs.Reader,
                                note = "Once a page loads, the address bar shrinks to a small pill. Tap it, swipe it up or scroll up to bring the bar back.",
                            )
                        },
                    ),
                )

                GroupHeader("Privacy")
                Group(
                    rows = listOf(
                        @Composable { DestructiveRow("Clear history", onClearHistory) },
                    ),
                )
                Footnote("Private tabs never add to history. Bookmarks stay when history is cleared.")

                GroupHeader("About")
                val activity = androidx.compose.ui.platform.LocalContext.current as android.app.Activity
                Group(
                    rows = buildList<@Composable () -> Unit> {
                        add {
                            SettingsRow("Dungaw for Android", note = "A quieter window to the web.") {
                                Txt(Updates.installed, Type.BodySmall, LocalColors.current.secondaryLabel)
                            }
                        }
                        val update = Updates.available
                        if (update != null) {
                            add {
                                SettingsRow(
                                    "Update to ${update.version}",
                                    icon = Glyphs.Update,
                                    note = when (Updates.state) {
                                        Updates.State.Downloading -> "Downloading…"
                                        Updates.State.Ready -> "Downloaded. Tap to install it."
                                        Updates.State.Failed -> "Couldn’t download it. Tap to try again."
                                        Updates.State.Installing -> "Installing…"
                                        Updates.State.InstallFailed -> "Couldn’t install it. Tap to see why."
                                        else -> "See what’s new and install it."
                                    },
                                    onClick = { Updates.showCard() },
                                ) {
                                    if (Updates.state == Updates.State.Downloading && Updates.total > 0) {
                                        Txt("${(Updates.done * 100 / Updates.total).toInt()}%", Type.BodySmall, LocalColors.current.secondaryLabel)
                                    }
                                }
                            }
                        } else {
                            add {
                                SettingsRow(
                                    "Check for updates",
                                    icon = Glyphs.Update,
                                    note = when {
                                        Updates.state == Updates.State.Checking -> "Checking…"
                                        Updates.checkFailed -> "Couldn’t check. Check your connection and try again."
                                        Updates.upToDate -> "You have the newest version. Dungaw also looks when you open it."
                                        else -> "Dungaw also looks when you open it."
                                    },
                                    onClick = { Updates.check(manual = true) },
                                )
                            }
                        }
                        add { NavRow("Licences", onLicences) }
                        add { NavRow("Show the welcome again", onWelcome) }
                    },
                )
                Gap(Space.S12)
            }
        }
    }
}

/** Bookmarks, history and downloads, searchable, in one page. Swipe a row away to remove it. */
@Composable
fun LibraryPage(
    model: BrowserModel,
    open: Boolean,
    section: Int,
    onSection: (Int) -> Unit,
    onBack: () -> Unit,
    onOpen: (String) -> Unit,
    onSnack: (Snack) -> Unit,
) {
    var query by remember { mutableStateOf("") }
    val context = androidx.compose.ui.platform.LocalContext.current
    PushedPage(open, onBack) {
        item { LargeTitle("Library", Modifier.padding(bottom = Space.S3)) }
        item {
            Column(Modifier.padding(horizontal = Space.S4)) {
                Segmented(listOf("Bookmarks", "History", "Downloads"), section, onSection, Modifier.fillMaxWidth())
                Spacer(Modifier.padding(top = Space.S3))
                SearchField(query, { query = it }, when (section) { 0 -> "Search bookmarks"; 1 -> "Search history"; else -> "Search downloads" })
                Spacer(Modifier.padding(top = Space.S2))
            }
        }
        val q = query.trim().lowercase()
        fun matches(url: String, title: String) = q.isEmpty() || title.lowercase().contains(q) || url.lowercase().contains(q)
        when (section) {
            0 -> {
                val marks = model.bookmarks.filter { matches(it.url, it.title) }
                if (marks.isEmpty()) {
                    item {
                        EmptyState(
                            if (q.isEmpty()) "Keep the pages you return to" else "No bookmarks match",
                            if (q.isEmpty()) "Choose Bookmark this page from the ⋯ menu to keep it here." else "Try other words, or look in History.",
                            Modifier.fillMaxWidth().padding(top = 96.dp),
                        )
                    }
                }
                items(marks, key = { "b" + it.url }) { b ->
                    PageRow(b.title, hostOf(b.url), Modifier.animateItem().swipeAway {
                        val at = model.bookmarks.indexOf(b)
                        model.removeBookmark(b)
                        onSnack(Snack("Bookmark removed", undo = { model.restoreBookmark(b, at) }))
                    }) { onOpen(b.url) }
                }
            }
            1 -> {
                val visits = model.history.filter { matches(it.url, it.title) }
                if (visits.isEmpty()) {
                    item {
                        EmptyState(
                            if (q.isEmpty()) "Where you’ve been shows here" else "Nothing in history matches",
                            if (q.isEmpty()) "Pages you open in ordinary tabs are listed here. Private tabs leave nothing." else "Try other words.",
                            Modifier.fillMaxWidth().padding(top = 96.dp),
                        )
                    }
                }
                var lastDay = ""
                visits.forEach { v ->
                    val day = dayLabel(context, v.time)
                    if (day != lastDay) {
                        lastDay = day
                        item(key = "d$day") { GroupHeader(day) }
                    }
                    item(key = "h" + v.url) {
                        PageRow(
                            v.title.ifBlank { hostOf(v.url) },
                            hostOf(v.url) + " · " + DateUtils.formatDateTime(context, v.time, DateUtils.FORMAT_SHOW_TIME),
                            Modifier.animateItem().swipeAway {
                                model.removeVisit(v)
                                onSnack(Snack("Removed from history", undo = { model.restoreVisit(v) }))
                            },
                        ) { onOpen(v.url) }
                    }
                }
            }
            else -> {
                val list = Downloads.items.filter { matches(it.url, it.name) }
                if (list.isEmpty()) {
                    item {
                        EmptyState(
                            if (q.isEmpty()) "Files you download show here" else "No downloads match",
                            if (q.isEmpty()) "They’re saved to the Downloads folder on this phone." else "Try other words.",
                            Modifier.fillMaxWidth().padding(top = 96.dp),
                        )
                    }
                }
                items(list, key = { "f" + it.id }) { d ->
                    DownloadRow(
                        d,
                        Modifier.animateItem().swipeAway {
                            val finished = d.state == DownloadState.Done
                            Downloads.remove(d)
                            onSnack(Snack(if (finished) "Removed from the list. The file stays in Downloads." else "Download cancelled"))
                        },
                    ) {
                        when (d.state) {
                            DownloadState.Done -> if (!Downloads.open(context, d)) onSnack(Snack("No app on this phone opens this file"))
                            DownloadState.Running -> Downloads.pause(d)
                            DownloadState.Paused, DownloadState.Failed -> Downloads.resume(d)
                        }
                    }
                }
            }
        }
    }
}

/** A download: its name, where it's got to, and the one control that fits its state. */
@Composable
private fun DownloadRow(d: Download, modifier: Modifier, onClick: () -> Unit) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val source = remember { MutableInteractionSource() }
    val known = d.total > 0
    val progress = if (known) (d.received.toFloat() / d.total).coerceIn(0f, 1f) else 0f
    val of = if (known) "${sizeLabel(d.received)} of ${sizeLabel(d.total)}" else sizeLabel(d.received)
    val subtitle = when (d.state) {
        DownloadState.Running -> if (d.speed > 0) "$of · ${sizeLabel(d.speed)}/s" else of
        DownloadState.Paused -> "Paused · $of"
        DownloadState.Done -> listOf(sizeLabel(d.total), d.host).filter { it.isNotEmpty() }.joinToString(" · ")
        DownloadState.Failed -> "Couldn’t finish. Tap to try again."
    }
    Row(
        modifier
            .fillMaxWidth()
            .heightIn(min = 68.dp)
            .padding(horizontal = Space.S2)
            .pressWash(source, c.pressedFill)
            .clickable(source, indication = null, role = Role.Button) {
                haptics.play(Haptic.Tap)
                onClick()
            }
            .padding(horizontal = Space.S2, vertical = Space.S2),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(Size.SiteTile).background(c.controlFill, RoundedCornerShape(Corner.Card)), contentAlignment = Alignment.Center) {
            Glyph(Glyphs.File, c.label, size = Size.IconSmall)
        }
        Spacer(Modifier.width(Space.S3))
        Column(Modifier.weight(1f)) {
            Txt(d.name, Type.Body, c.label)
            Txt(subtitle, Type.BodySmall, if (d.state == DownloadState.Failed) c.destructive else c.secondaryLabel)
            if (d.state == DownloadState.Running || d.state == DownloadState.Paused) {
                Spacer(Modifier.height(6.dp))
                Box(Modifier.fillMaxWidth().height(3.dp).background(c.controlFill, RoundedCornerShape(2.dp))) {
                    Box(
                        Modifier
                            .fillMaxWidth(if (known) progress else 0.15f)
                            .height(3.dp)
                            .background(if (d.state == DownloadState.Running) c.label else c.tertiaryLabel, RoundedCornerShape(2.dp)),
                    )
                }
            }
        }
        val action = when (d.state) {
            DownloadState.Running -> Glyphs.Pause to "Pause"
            DownloadState.Paused -> Glyphs.Play to "Resume"
            DownloadState.Failed -> Glyphs.Reload to "Try again"
            DownloadState.Done -> null
        }
        if (action != null) {
            Spacer(Modifier.width(Space.S2))
            RoundButton(action.first, action.second, onClick, visual = 36.dp, layer = Layer.Control, haptic = Haptic.Tick)
        }
    }
}

@Composable
private fun PageRow(title: String, subtitle: String, modifier: Modifier, onClick: () -> Unit) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val source = remember { MutableInteractionSource() }
    Row(
        modifier
            .fillMaxWidth()
            .heightIn(min = 64.dp)
            .padding(horizontal = Space.S2)
            .pressWash(source, c.pressedFill)
            .clickable(source, indication = null, role = Role.Button) {
                haptics.play(Haptic.Tap)
                onClick()
            }
            .padding(horizontal = Space.S2, vertical = Space.S2),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        SiteTile(subtitle.substringBefore(' '), null)
        Spacer(Modifier.width(Space.S3))
        Column(Modifier.weight(1f)) {
            Txt(title, Type.Body, c.label)
            Txt(subtitle, Type.BodySmall, c.secondaryLabel)
        }
    }
}

private fun dayLabel(context: android.content.Context, time: Long): String = when {
    DateUtils.isToday(time) -> "Today"
    DateUtils.isToday(time + DateUtils.DAY_IN_MILLIS) -> "Yesterday"
    else -> DateUtils.formatDateTime(context, time, DateUtils.FORMAT_SHOW_DATE or DateUtils.FORMAT_NO_YEAR)
}

fun plural(n: Int, word: String) = if (n == 1) "1 $word" else "%,d %ss".format(n, word)
