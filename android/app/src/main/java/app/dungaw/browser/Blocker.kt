package app.dungaw.browser

/**
 * The prototype's blocker: requests to well-known ad and tracking hosts are stopped inside
 * the WebView's networking, before they're sent. The desktop app reads uBlock Origin's
 * lists; this one carries a short list of its own, enough to make the shield real.
 */
object Blocker {
    enum class Level(val label: String, val note: String) {
        Off("Off", "Pages load everything they ask for."),
        Standard("Standard", "Stops ads and trackers from well-known hosts."),
        Strict("Strict", "Also stops cookie notices and share buttons from other sites."),
    }

    private val standard = setOf(
        "doubleclick.net", "googlesyndication.com", "googleadservices.com", "google-analytics.com",
        "googletagmanager.com", "googletagservices.com", "adservice.google.com", "adnxs.com",
        "criteo.com", "criteo.net", "taboola.com", "outbrain.com", "scorecardresearch.com",
        "amazon-adsystem.com", "ads-twitter.com", "analytics.twitter.com", "connect.facebook.net",
        "hotjar.com", "quantserve.com", "moatads.com", "adsrvr.org", "pubmatic.com",
        "rubiconproject.com", "openx.net", "casalemedia.com", "smartadserver.com", "teads.tv",
        "media.net", "bat.bing.com", "clarity.ms", "yieldmo.com", "3lift.com", "sharethrough.com",
        "indexww.com", "bidswitch.net", "adform.net", "chartbeat.com", "newrelic.com", "nr-data.net",
    )

    private val strict = standard + setOf(
        "cookielaw.org", "onetrust.com", "cookiebot.com", "consensu.org", "quantcast.com",
        "trustarc.com", "usercentrics.eu", "addthis.com", "sharethis.com", "platform.twitter.com",
    )

    /** Whether a request to [host], made by a page on [pageHost], is stopped at [level]. */
    fun blocks(host: String, pageHost: String, level: Level): Boolean {
        val list = when (level) {
            Level.Off -> return false
            Level.Standard -> standard
            Level.Strict -> strict
        }
        val rule = list.firstOrNull { host == it || host.endsWith(".$it") } ?: return false
        // A site is never blocked on its own pages.
        return !(pageHost == rule || pageHost.endsWith(".$rule"))
    }
}
