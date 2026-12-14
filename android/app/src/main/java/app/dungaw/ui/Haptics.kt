package app.dungaw.ui

import android.os.Build
import android.view.HapticFeedbackConstants
import android.view.View
import androidx.compose.runtime.staticCompositionLocalOf

/** What a touch meant. The shape of the buzz is this file's business, and none lasts long. */
enum class Haptic { Tick, Tap, Select, ToggleOn, ToggleOff, Expand, Reject }

/**
 * Plays through the view's own haptic feedback, so the system's touch-feedback setting is
 * respected and no vibrate permission is needed.
 */
class Haptics(private val view: View) {
    fun play(h: Haptic) {
        val api = Build.VERSION.SDK_INT
        val constant = when (h) {
            Haptic.Tick -> if (api >= 34) HapticFeedbackConstants.SEGMENT_FREQUENT_TICK else HapticFeedbackConstants.CLOCK_TICK
            Haptic.Tap -> HapticFeedbackConstants.VIRTUAL_KEY
            Haptic.Select -> if (api >= 34) HapticFeedbackConstants.SEGMENT_TICK else HapticFeedbackConstants.KEYBOARD_TAP
            Haptic.ToggleOn -> if (api >= 34) HapticFeedbackConstants.TOGGLE_ON else HapticFeedbackConstants.CONTEXT_CLICK
            Haptic.ToggleOff -> if (api >= 34) HapticFeedbackConstants.TOGGLE_OFF else HapticFeedbackConstants.CLOCK_TICK
            Haptic.Expand -> if (api >= 34) HapticFeedbackConstants.GESTURE_THRESHOLD_ACTIVATE else HapticFeedbackConstants.CONTEXT_CLICK
            Haptic.Reject -> if (api >= 30) HapticFeedbackConstants.REJECT else HapticFeedbackConstants.LONG_PRESS
        }
        view.performHapticFeedback(constant)
    }
}

val LocalHaptics = staticCompositionLocalOf<Haptics> { error("No haptics") }
