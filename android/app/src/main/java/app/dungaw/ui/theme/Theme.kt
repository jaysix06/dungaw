package app.dungaw.ui.theme

import android.app.Activity
import androidx.compose.foundation.text.selection.TextSelectionColors
import androidx.compose.foundation.text.selection.LocalTextSelectionColors
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.core.view.WindowCompat
import app.dungaw.ui.Haptics
import app.dungaw.ui.LocalHaptics

@Composable
fun DungawTheme(dark: Boolean, content: @Composable () -> Unit) {
    val colors = if (dark) DarkColors else LightColors
    val context = LocalContext.current
    val view = LocalView.current
    val reduced = remember { Motion.reducedMotion(context) }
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
