package app.dungaw.ui.theme

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.lerp
import kotlin.math.min
import kotlin.math.roundToInt

/**
 * Dungaw in a site's colour: every role of [base] rebuilt in [seed]'s hue, so each component
 * follows without knowing. Dark is the hue at near-black ("red black"), light the hue at
 * near-white ("red white"). Text stays near-white or near-black, with second-line text
 * stepped until it reads at 4.5 : 1. The filled buttons, the blocker's green and the
 * destructive red keep their own colours. A grey seed, or none, gives [base] back unchanged.
 */
fun tinted(base: DungawColors, seed: Int?): DungawColors {
    if (seed == null) return base
    val s = Oklch.of(seed)
    if (s.c < GREY) return base
    val h = s.h
    // How much colour a role may take: a muted seed tints less than a vivid one.
    fun c(most: Double, share: Double) = min(most, s.c * share)
    fun ok(l: Double, chroma: Double, alpha: Float = 1f) = Color(Oklch(l, chroma, h).toArgb((alpha * 255).roundToInt()))

    return if (base.dark) {
        val background = ok(0.15, c(0.045, 0.5))
        val surface = ok(0.215, c(0.040, 0.45))
        val label = ok(0.975, c(0.008, 0.1))
        base.copy(
            background = background,
            surface = surface,
            surfaceHigh = ok(0.265, c(0.038, 0.42)),
            surfaceHighest = ok(0.315, c(0.035, 0.4)),
            label = label,
            secondaryLabel = readable(0.68, c(0.030, 0.3), h, step = 0.02, on = listOf(background, surface)),
            tertiaryLabel = label.copy(alpha = 0.32f),
            separator = ok(0.33, c(0.030, 0.3)),
            barFill = ok(0.215, c(0.060, 0.55), 0.90f),
            popupFill = ok(0.205, c(0.045, 0.45), 0.97f),
            glassEdge = ok(0.80, c(0.12, 0.6), 0.14f),
            glassRim = ok(0.88, c(0.09, 0.5), 0.40f),
            accent = ok(s.l.coerceIn(0.62, 0.78), min(s.c, 0.17)),
        )
    } else {
        val background = ok(0.955, c(0.022, 0.3))
        val surface = ok(0.993, c(0.008, 0.1))
        base.copy(
            background = background,
            surface = surface,
            surfaceHigh = ok(0.925, c(0.022, 0.3)),
            surfaceHighest = ok(0.865, c(0.025, 0.3)),
            label = ok(0.20, c(0.012, 0.1)),
            secondaryLabel = readable(0.52, c(0.035, 0.3), h, step = -0.02, on = listOf(background, surface)),
            tertiaryLabel = ok(0.20, c(0.012, 0.1), 0.32f),
            separator = ok(0.87, c(0.025, 0.3)),
            barFill = ok(0.98, c(0.040, 0.4), 0.94f),
            popupFill = ok(0.972, c(0.028, 0.3), 0.98f),
            glassEdge = ok(0.50, c(0.10, 0.5), 0.10f),
            accent = ok(s.l.coerceIn(0.45, 0.58), min(s.c, 0.20)),
        )
    }
}

/** Below this chroma a seed is grey, and Dungaw stays grey. */
const val GREY = 0.04

/** Starts at lightness [l] and steps by [step] until it reads at 4.5 : 1 on every colour in [on]. */
private fun readable(l: Double, chroma: Double, h: Double, step: Double, on: List<Color>): Color {
    var tone = l
    while (true) {
        val argb = Oklch(tone, chroma, h).toArgb()
        val ok = on.all { contrast(argb, it.toArgbInt()) >= 4.5 }
        if (ok || tone !in 0.05..0.97) return Color(argb)
        tone += step
    }
}

private fun Color.toArgbInt(): Int =
    ((alpha * 255 + 0.5f).toInt() shl 24) or ((red * 255 + 0.5f).toInt() shl 16) or ((green * 255 + 0.5f).toInt() shl 8) or (blue * 255 + 0.5f).toInt()

/** Every role [t] of the way from [a] to [b]: one value moves the whole palette. */
fun lerp(a: DungawColors, b: DungawColors, t: Float): DungawColors {
    if (t <= 0f) return a
    if (t >= 1f) return b
    fun m(x: Color, y: Color) = lerp(x, y, t)
    return DungawColors(
        dark = if (t < 0.5f) a.dark else b.dark,
        background = m(a.background, b.background),
        surface = m(a.surface, b.surface),
        surfaceHigh = m(a.surfaceHigh, b.surfaceHigh),
        surfaceHighest = m(a.surfaceHighest, b.surfaceHighest),
        label = m(a.label, b.label),
        secondaryLabel = m(a.secondaryLabel, b.secondaryLabel),
        tertiaryLabel = m(a.tertiaryLabel, b.tertiaryLabel),
        separator = m(a.separator, b.separator),
        controlFill = m(a.controlFill, b.controlFill),
        selectedFill = m(a.selectedFill, b.selectedFill),
        pressedFill = m(a.pressedFill, b.pressedFill),
        primary = m(a.primary, b.primary),
        onPrimary = m(a.onPrimary, b.onPrimary),
        shield = m(a.shield, b.shield),
        destructive = m(a.destructive, b.destructive),
        scrim = m(a.scrim, b.scrim),
        barFill = m(a.barFill, b.barFill),
        popupFill = m(a.popupFill, b.popupFill),
        glassEdge = m(a.glassEdge, b.glassEdge),
        glassRim = m(a.glassRim, b.glassRim),
        glassSheen = m(a.glassSheen, b.glassSheen),
        shadow = m(a.shadow, b.shadow),
        // From no colour, the accent arrives in its own hue rather than out of black.
        accent = when {
            a.accent.alpha == 0f -> b.accent.copy(alpha = b.accent.alpha * t)
            b.accent.alpha == 0f -> a.accent.copy(alpha = a.accent.alpha * (1 - t))
            else -> m(a.accent, b.accent)
        },
    )
}
