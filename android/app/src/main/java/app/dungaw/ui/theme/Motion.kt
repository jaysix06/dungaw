package app.dungaw.ui.theme

import android.content.Context
import android.provider.Settings
import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.FiniteAnimationSpec
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.runtime.staticCompositionLocalOf

/**
 * One timing system. Fades and colour use one of three durations; anything a finger moves,
 * or that lands somewhere, uses a spring. With Android's Remove animations on, every spec
 * becomes a cut.
 */
object Motion {
    /** A control reacting to a touch: press states, toggles, icon swaps. */
    const val FAST = 150
    /** Something appearing or changing in place: fades, colour, text swaps. */
    const val STANDARD = 220
    /** Something large arriving: a page, a sheet's content. */
    const val EMPHASISED = 320
    /** A page sliding in. Exits are shorter than entrances. */
    const val PAGE_IN = 260
    const val PAGE_OUT = 200

    /** Quick out of the blocks, long gentle landing (CSS `ease`). */
    val Ease = CubicBezierEasing(0.25f, 0.1f, 0.25f, 1f)
    val Emphasized = CubicBezierEasing(0.2f, 0f, 0f, 1f)
    val Decelerate = CubicBezierEasing(0.05f, 0.7f, 0.1f, 1f)
    val Exit = CubicBezierEasing(0.4f, 0f, 1f, 1f)

    /** A pressed control shrinking and coming back: firm, no wobble. */
    fun <T> press(): FiniteAnimationSpec<T> = spring(dampingRatio = 0.8f, stiffness = 650f)
    /** Something moving into place: a pill, a page, a sheet. */
    fun <T> move(): FiniteAnimationSpec<T> = spring(dampingRatio = 1f, stiffness = 500f)
    /** A sheet or card arriving, with the faintest settle. */
    fun <T> arrive(): FiniteAnimationSpec<T> = spring(dampingRatio = 0.86f, stiffness = 420f)
    /** A playful landing with a small overshoot. */
    fun <T> bounce(): FiniteAnimationSpec<T> = spring(dampingRatio = 0.6f, stiffness = 420f)
    /** A thumb travelling between segments (the selection pill's travel spring). */
    fun <T> travel(): FiniteAnimationSpec<T> = spring(dampingRatio = 0.94f, stiffness = 280f)
    fun <T> soft(): FiniteAnimationSpec<T> = spring(dampingRatio = 1f, stiffness = Spring.StiffnessMediumLow)

    fun <T> timed(ms: Int, reduced: Boolean, delay: Int = 0, easing: androidx.compose.animation.core.Easing = Ease): FiniteAnimationSpec<T> =
        if (reduced) snap() else tween(ms, delay, easing)

    fun <T> sprung(spec: FiniteAnimationSpec<T>, reduced: Boolean): FiniteAnimationSpec<T> =
        if (reduced) snap() else spec

    /** Android's Remove animations: the animator scale set to off. */
    fun reducedMotion(context: Context): Boolean =
        Settings.Global.getFloat(context.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) == 0f
}

val LocalReducedMotion = staticCompositionLocalOf { false }
