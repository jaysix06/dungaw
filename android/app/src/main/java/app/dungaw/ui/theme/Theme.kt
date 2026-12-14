package app.dungaw.ui.theme

import android.app.Activity
import androidx.compose.foundation.text.selection.TextSelectionColors
import androidx.compose.foundation.text.selection.LocalTextSelectionColors
import androidx.compose.animation.core.Animatable
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.core.view.WindowCompat
import app.dungaw.ui.Haptics
import app.dungaw.ui.LocalHaptics

/**
 * Dungaw's colours, in the site's colour when there's a [seed] (see [tinted]). A new seed, or
 * a switch between light and dark, moves the whole palette at once on one value over 700 ms,
 * from wherever it was; with Remove animations on it cuts.
 */
@Composable
fun DungawTheme(dark: Boolean, seed: Int? = null, content: @Composable () -> Unit) {
    val context = LocalContext.current
    val view = LocalView.current
    val reduced = remember { Motion.reducedMotion(context) }
    val target = remember(dark, seed) { tinted(if (dark) DarkColors else LightColors, seed) }
    var from by remember { mutableStateOf(target) }
    var to by remember { mutableStateOf(target) }
    val progress = remember { Animatable(1f) }
    LaunchedEffect(target) {
        if (target == to) return@LaunchedEffect
        from = lerp(from, to, progress.value)
        to = target
        progress.snapTo(0f)
        progress.animateTo(1f, Motion.timed(700, reduced))
    }
    val colors = lerp(from, to, progress.value)
    val haptics = remember(view) { Haptics(view) }
    if (!view.isInEditMode) {
        SideEffect {
            val window = (view.context as Activity).window
            WindowCompat.getInsetsController(window, view).isAppearanceLightNavigationBars = !dark
        }
    }
    CompositionLocalProvider(
        LocalColors provides colors,
        LocalReducedMotion provides reduced,
        LocalHaptics provides haptics,
        LocalTextSelectionColors provides TextSelectionColors(
            handleColor = colors.label,
            backgroundColor = colors.label.copy(alpha = 0.22f),
        ),
        content = content,
    )
}
