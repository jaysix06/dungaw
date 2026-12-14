package app.dungaw.ui.theme

import kotlin.math.atan2
import kotlin.math.cbrt
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.sin
import kotlin.math.sqrt

/**
 * A colour in OKLCH: perceptual lightness [l] (0 to 1), chroma [c] (0 is grey; real colours
 * reach about 0.37) and hue [h] in degrees. Lightness steps look even, which is what lets a
 * palette be built by number and still look right in every hue.
 */
data class Oklch(val l: Double, val c: Double, val h: Double) {
    /** As 0xAARRGGBB, with chroma pulled in until the colour exists in sRGB. */
    fun toArgb(alpha: Int = 255): Int {
        var lo = 0.0
        var hi = c
        if (inGamut(l, hi, h)) return pack(l, hi, h, alpha)
        repeat(24) {
            val mid = (lo + hi) / 2
            if (inGamut(l, mid, h)) lo = mid else hi = mid
        }
        return pack(l, lo, h, alpha)
    }

    companion object {
        fun of(argb: Int): Oklch {
            val r = linear((argb shr 16 and 0xFF) / 255.0)
            val g = linear((argb shr 8 and 0xFF) / 255.0)
            val b = linear((argb and 0xFF) / 255.0)
            val l = cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b)
            val m = cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b)
            val s = cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)
            val ll = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s
            val aa = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s
            val bb = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s
            val h = Math.toDegrees(atan2(bb, aa)).let { if (it < 0) it + 360 else it }
            return Oklch(ll, hypot(aa, bb), h)
        }

        private fun rgb(l: Double, c: Double, h: Double): DoubleArray {
            val a = c * cos(Math.toRadians(h))
            val b = c * sin(Math.toRadians(h))
            val l3 = (l + 0.3963377774 * a + 0.2158037573 * b).pow(3)
            val m3 = (l - 0.1055613458 * a - 0.0638541728 * b).pow(3)
            val s3 = (l - 0.0894841775 * a - 1.2914855480 * b).pow(3)
            return doubleArrayOf(
                4.0767416621 * l3 - 3.3077115913 * m3 + 0.2309699292 * s3,
                -1.2684380046 * l3 + 2.6097574011 * m3 - 0.3413193965 * s3,
                -0.0041960863 * l3 - 0.7034186147 * m3 + 1.7076147010 * s3,
            )
        }

        private fun inGamut(l: Double, c: Double, h: Double) = rgb(l, c, h).all { it in -0.0005..1.0005 }

        private fun pack(l: Double, c: Double, h: Double, alpha: Int): Int {
            val (r, g, b) = rgb(l, c, h).map { (gamma(it.coerceIn(0.0, 1.0)) * 255 + 0.5).toInt().coerceIn(0, 255) }
            return (alpha shl 24) or (r shl 16) or (g shl 8) or b
        }

        private fun linear(v: Double) = if (v <= 0.04045) v / 12.92 else ((v + 0.055) / 1.055).pow(2.4)
        private fun gamma(v: Double) = if (v <= 0.0031308) v * 12.92 else 1.055 * v.pow(1 / 2.4) - 0.055
    }
}

/** WCAG relative luminance of 0xAARRGGBB, ignoring alpha. */
fun luminance(argb: Int): Double {
    fun ch(v: Int) = (v / 255.0).let { if (it <= 0.03928) it / 12.92 else ((it + 0.055) / 1.055).pow(2.4) }
    return 0.2126 * ch(argb shr 16 and 0xFF) + 0.7152 * ch(argb shr 8 and 0xFF) + 0.0722 * ch(argb and 0xFF)
}

/** WCAG contrast ratio between two opaque colours: 1 to 21. */
fun contrast(a: Int, b: Int): Double {
    val x = luminance(a)
    val y = luminance(b)
    return (max(x, y) + 0.05) / (min(x, y) + 0.05)
}

