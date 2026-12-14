package app.dungaw.ui.components

import androidx.compose.animation.AnimatedContent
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
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import app.dungaw.ui.Glyph
import app.dungaw.ui.Glyphs
import app.dungaw.ui.Haptic
import app.dungaw.ui.LocalHaptics
import app.dungaw.ui.theme.Corner
import app.dungaw.ui.theme.LocalColors
import app.dungaw.ui.theme.LocalReducedMotion
import app.dungaw.ui.theme.Motion
import app.dungaw.ui.theme.Size
import app.dungaw.ui.theme.Space
import app.dungaw.ui.theme.Type

/** The page's name, with the page's own buttons in a trailing slot on the same line. */
@Composable
fun LargeTitle(text: String, modifier: Modifier = Modifier, subtitle: String? = null, trailing: @Composable RowScope.() -> Unit = {}) {
    val c = LocalColors.current
    Row(modifier.fillMaxWidth().padding(horizontal = Space.S4), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Txt(text, Type.LargeTitle, c.label, Modifier.semantics { heading() })
            if (subtitle != null) {
                AnimatedContent(
                    subtitle,
                    transitionSpec = { fadeIn(tween(Motion.STANDARD)) togetherWith fadeOut(tween(Motion.FAST)) },
                    label = "subtitle",
                ) { Txt(it, Type.BodySmall, c.secondaryLabel) }
            }
        }
        trailing()
    }
}

/** A settings group's name in capitals, small and grey. */
@Composable
fun GroupHeader(text: String) {
    val c = LocalColors.current
    Txt(
        text.uppercase(),
        Type.Overline,
        c.secondaryLabel,
        Modifier.padding(start = Space.S4 + Space.S4, end = Space.S4, top = Space.S6, bottom = Space.S2).semantics { heading() },
    )
}

/** The side effect nobody would guess, under a group. Crossfades when it changes. */
@Composable
fun Footnote(text: String) {
    val c = LocalColors.current
    val reduced = LocalReducedMotion.current
    AnimatedContent(
        text,
        transitionSpec = { fadeIn(Motion.timed(Motion.STANDARD, reduced)) togetherWith fadeOut(Motion.timed(Motion.FAST, reduced)) },
        label = "footnote",
    ) {
        Txt(it, Type.Caption, c.secondaryLabel, Modifier.padding(start = Space.S8, end = Space.S8, top = Space.S2), maxLines = 4)
    }
}

/**
 * Rows each on their own segment: 20 dp outer corners at the group's ends, 4 dp between
 * rows and a 2 dp gap, so the group reads as one thing made of parts.
 */
@Composable
fun Group(modifier: Modifier = Modifier, rows: List<@Composable () -> Unit>) {
    // Over the wash, a veil: the colour shows through the group.
    val surface = LocalColors.current.let { if (LocalWashed.current && it.accent.alpha > 0f) it.surface.copy(alpha = 0.72f) else it.surface }
    val c = LocalColors.current
    Column(modifier.padding(horizontal = Space.S4), verticalArrangement = Arrangement.spacedBy(2.dp)) {
        rows.forEachIndexed { i, row ->
            val top = if (i == 0) Corner.Panel else Corner.Inner
            val bottom = if (i == rows.lastIndex) Corner.Panel else Corner.Inner
            val shape = RoundedCornerShape(top, top, bottom, bottom)
            Box(Modifier.fillMaxWidth().clip(shape).background(surface, shape)) { row() }
        }
    }
}

/**
 * A settings row: the icon in a fixed 30 dp slot so every row's text starts on one line,
 * the title, an optional note, and the trailing slot that decides what kind of row it is.
 */
@Composable
fun SettingsRow(
    title: String,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
    iconTint: Color? = null,
    note: String? = null,
    titleColor: Color? = null,
    onClick: (() -> Unit)? = null,
    source: MutableInteractionSource = remember { MutableInteractionSource() },
    trailing: @Composable RowScope.() -> Unit = {},
) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    Row(
        modifier
            .fillMaxWidth()
            .heightIn(min = Size.SettingsRow)
            .pressWash(source, c.pressedFill, corner = 0.dp)
            .then(
                if (onClick != null) {
                    Modifier.clickable(source, indication = null, role = Role.Button) {
                        haptics.play(Haptic.Tap)
                        onClick()
                    }
                } else {
                    Modifier
                },
            )
            .padding(horizontal = Space.S4, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (icon != null) {
            Box(Modifier.size(Size.IconSlot), contentAlignment = Alignment.CenterStart) {
                Glyph(icon, iconTint ?: c.label, size = 22.dp)
            }
            Spacer(Modifier.width(Space.S3))
        }
        Column(Modifier.weight(1f)) {
            // Two lines, so a long title still reads whole at the largest font sizes.
            Txt(title, Type.Body, titleColor ?: c.label, maxLines = 2)
            if (note != null) {
                Spacer(Modifier.size(2.dp))
                Txt(note, Type.Caption, c.secondaryLabel, maxLines = 3)
            }
        }
        Row(verticalAlignment = Alignment.CenterVertically, content = trailing)
    }
}

/** A choice row: the current value in grey before the chevron. */
@Composable
fun ChoiceRow(title: String, value: String, onClick: () -> Unit, icon: ImageVector? = null, note: String? = null) {
    val c = LocalColors.current
    SettingsRow(title, icon = icon, note = note, onClick = onClick) {
        Spacer(Modifier.width(Space.S2))
        Txt(value, Type.BodySmall, c.secondaryLabel, Modifier.widthIn(max = 150.dp))
        Spacer(Modifier.width(Space.S1))
        Chevron()
    }
}

/** A switch row: the whole row flips it. */
@Composable
fun SwitchRow(
    title: String,
    checked: Boolean,
    onChange: (Boolean) -> Unit,
    icon: ImageVector? = null,
    iconTint: Color? = null,
    note: String? = null,
    onColor: Color? = null,
) {
    val haptics = LocalHaptics.current
    val source = remember { MutableInteractionSource() }
    val pressed = rememberPress(source)
    SettingsRow(
        title,
        modifier = Modifier.toggleRow(checked, source, onChange, haptics::play),
        icon = icon,
        iconTint = iconTint,
        note = note,
        source = source,
    ) {
        Spacer(Modifier.width(Space.S3))
        DSwitch(checked, onColor = onColor, pressed = pressed.value > 0.5f)
    }
}

/** A navigation row: opens a page. */
@Composable
fun NavRow(title: String, onClick: () -> Unit, icon: ImageVector? = null, note: String? = null) {
    SettingsRow(title, icon = icon, note = note, onClick = onClick) { Chevron() }
}

/** The destructive row: a centred red word, set apart at the page's end. It always asks first. */
@Composable
fun DestructiveRow(title: String, onClick: () -> Unit) {
    val c = LocalColors.current
    val haptics = LocalHaptics.current
    val source = remember { MutableInteractionSource() }
    Box(
        Modifier
            .fillMaxWidth()
            .heightIn(min = Size.SettingsRow)
            .pressWash(source, c.pressedFill, corner = 0.dp)
            .clickable(source, indication = null, role = Role.Button) {
                haptics.play(Haptic.Tap)
                onClick()
            },
        contentAlignment = Alignment.Center,
    ) {
        Txt(title, Type.Body, c.destructive, align = TextAlign.Center)
    }
}

/** An option in an options sheet, with a check on the chosen one. */
@Composable
fun OptionRow(title: String, chosen: Boolean, note: String? = null, onClick: () -> Unit) {
    val c = LocalColors.current
    SettingsRow(title, note = note, onClick = onClick) {
        if (chosen) Glyph(Glyphs.Check, c.label, size = Size.IconSmall)
    }
}

/** A page that's wholly empty invites: a title and one line on how to fill it. */
@Composable
fun EmptyState(title: String, body: String, modifier: Modifier = Modifier) {
    val c = LocalColors.current
    Column(modifier.padding(horizontal = Space.S8), horizontalAlignment = Alignment.CenterHorizontally) {
        Txt(title, Type.TitleLarge, c.label, align = TextAlign.Center, maxLines = 2)
        Spacer(Modifier.size(Space.S2))
        Txt(body, Type.BodySmall, c.secondaryLabel, align = TextAlign.Center, maxLines = 4)
    }
}

@Composable
fun Gap(dp: androidx.compose.ui.unit.Dp) = Spacer(Modifier.size(dp))
