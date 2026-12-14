package app.dungaw.browser

import app.dungaw.ui.theme.Oklch
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.sin
import kotlin.math.sqrt

/**
 * The site's own colour, for Dungaw to take on. It's the brand, not the page: YouTube's page
 * is white or black, but its mark is red. A grey site gives no colour, and stays grey.
 */
object SiteColour {
    /** Below this a colour reads as grey, and is never lifted into a colour. */
    const val GREY = 0.04
    /** A theme-color at least this colourful is taken as the site's own choice. */
    const val THEME = 0.06

    /** The site's colour: its theme-color if that's a real colour, else its icon's, else none. */
    fun seed(themeColor: Int?, iconAccent: Int?): Int? {
        themeColor?.let { if (Oklch.of(it).c >= THEME) return it or (0xFF shl 24) }
        return iconAccent
    }

    /**
     * The colour an icon is made of: among its opaque pixels, grouped by hue (neighbours
     * 15° either side counted together), the group with the best chroma × √share. The square
     * root keeps a speck from beating a colour the mark is built from; pale tints count half,
     * so a cream loses to a real colour. Null when the icon is grey.
     */
    fun iconAccent(pixels: IntArray): Int? {
        val buckets = 24
        val count = DoubleArray(buckets)
        val sumL = DoubleArray(buckets)
        val sumA = DoubleArray(buckets)
        val sumB = DoubleArray(buckets)
        var opaque = 0
        for (p in pixels) {
            if ((p ushr 24) < 200) continue
            opaque++
            val o = Oklch.of(p)
            if (o.c < GREY) continue
            val i = ((o.h / (360.0 / buckets)).toInt()).coerceIn(0, buckets - 1)
            val weight = if (o.l > 0.9) 0.5 else 1.0
            count[i] += weight
            sumL[i] += o.l * weight
            sumA[i] += o.c * cos(Math.toRadians(o.h)) * weight
            sumB[i] += o.c * sin(Math.toRadians(o.h)) * weight
        }
        if (opaque == 0) return null
        var best = -1
        var bestScore = 0.0
        for (i in 0 until buckets) {
            if (count[i] == 0.0) continue
            val near = count[i] + count[(i + 1) % buckets] + count[(i + buckets - 1) % buckets]
            val share = near / opaque
            if (share < 0.03) continue
            val chroma = hypot(sumA[i], sumB[i]) / count[i]
            val score = chroma * sqrt(share)
            if (score > bestScore) {
                bestScore = score
                best = i
            }
        }
        if (best < 0) return null
        val n = count[best]
        val chroma = hypot(sumA[best], sumB[best]) / n
        if (chroma < THEME) return null
        val hue = Math.toDegrees(atan2(sumB[best], sumA[best])).let { if (it < 0) it + 360 else it }
        return Oklch(sumL[best] / n, chroma, hue).toArgb()
    }
}
