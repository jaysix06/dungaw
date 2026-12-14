package app.dungaw.browser

/** The blocker's three settings, as the welcome and Settings offer them. */
object Blocker {
    enum class Level(val label: String, val note: String) {
        Off("Off", "Pages load everything they ask for."),
        Standard("Standard", "Stops ads and trackers with EasyList, EasyPrivacy and uBlock’s lists, and takes tracking out of addresses."),
        Strict("Strict", "Also hides cookie banners, sign-up nags and other annoyances."),
    }
}
