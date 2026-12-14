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
import app.dungaw.ui.Glyphs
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
fun SettingsPage(model: BrowserModel, open: Boolean, onBack: () -> Unit, onOptions: (Options) -> Unit, onClearHistory: () -> Unit) {
    PushedPage(open, onBack) {
        item { LargeTitle("Settings", Modifier.padding(bottom = Space.S2)) }
        item {
            Column(Modifier.widthIn(max = Size.PageMaxWidth)) {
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
                    rows = listOf(
                        @Composable {
                            Column(Modifier.padding(Space.S4)) {
                                Segmented(
                                    Blocker.Level.entries.map { it.label },
                                    model.level.ordinal,
                                    { model.chooseLevel(Blocker.Level.entries[it]) },
                                    Modifier.fillMaxWidth(),
                                )
                            }
                        },
                    ),
                )
                Footnote(model.level.note + if (model.allowedSites.isNotEmpty()) " Off for ${plural(model.allowedSites.size, "site")} you chose." else "")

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
                                note = "Paints the strip above the page in the site’s own colour.",
                            )
                        },
                        @Composable {
                            SwitchRow(
                                "Fold the bar while reading",
                                model.foldBar,
                                model::chooseFoldBar,
                                icon = Glyphs.Reader,
                                note = "Shrinks the address bar to the site’s name as you scroll down.",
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
                Group(
                    rows = listOf(
                        @Composable {
                            SettingsRow("Dungaw for Android", note = "A quieter window to the web.") {
                                Txt("0.1 prototype", Type.BodySmall, LocalColors.current.secondaryLabel)
                            }
                        },
                    ),
                )
            }
        }
    }
}

/** Bookmarks and history, searchable, in one page. Swipe a row away to remove it. */
@Composable
fun LibraryPage(model: BrowserModel, open: Boolean, onBack: () -> Unit, onOpen: (String) -> Unit, onRemoved: (String, () -> Unit) -> Unit) {
    var section by remember { mutableIntStateOf(0) }
    var query by remember { mutableStateOf("") }
    val context = androidx.compose.ui.platform.LocalContext.current
    PushedPage(open, onBack) {
        item { LargeTitle("Library", Modifier.padding(bottom = Space.S3)) }
        item {
            Column(Modifier.padding(horizontal = Space.S4)) {
                Segmented(listOf("Bookmarks", "History"), section, { section = it }, Modifier.fillMaxWidth())
                Spacer(Modifier.padding(top = Space.S3))
                SearchField(query, { query = it }, if (section == 0) "Search bookmarks" else "Search history")
                Spacer(Modifier.padding(top = Space.S2))
            }
        }
        val q = query.trim().lowercase()
        fun matches(url: String, title: String) = q.isEmpty() || title.lowercase().contains(q) || url.lowercase().contains(q)
        if (section == 0) {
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
                    model.removeBookmark(b)
                    onRemoved("Bookmark removed") { model.bookmarks.add(0, b) }
                }) { onOpen(b.url) }
            }
        } else {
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
                            onRemoved("Removed from history") { model.history.add(0, v) }
                        },
                    ) { onOpen(v.url) }
                }
            }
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

fun plural(n: Int, word: String) = if (n == 1) "1 $word" else "$n ${word}s"
