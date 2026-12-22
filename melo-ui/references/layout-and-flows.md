# Layout and flows

Where things go on a screen, how screens connect, and how the layout grows from a phone to a tablet or desktop window. Component anatomy lives in [components](components.md); sizes in [foundations](foundations.md).

## The vertical order of every page

Read top to bottom, a Melo page is always the same stack:

1. **Status-bar fade**: the page colour fading out over the clock. Nothing solid.
2. **Title line**: large title (or back button + title on a pushed page) with the page's own buttons trailing on the same line.
3. **Primary row**: the main action for this page (the play row, the search field, the filter chips).
4. **Content**: sections, each a header + shelf or list, 32 dp apart.
5. **Floating chrome**: mini player above the tab bar, both floating over the content at the bar gutter, never pushing it.
6. **Bottom padding** equal to the floating chrome's height, so the last row can scroll clear of it.

Why: the eye always finds identity at the top, the action just below, and the content after. The chrome floats so the page can run edge to edge under glass.

## Horizontal placement rules

| Thing | Goes | Why |
|---|---|---|
| Back | Top-left, round glass button | Where the thumb and the habit expect it |
| Collapse (player, sheets) | Top-left chevron pointing down | Says "this goes back down" |
| Page options (⋯ / ⚙ / ⋮) | Top-right | Second-tier actions stay out of the content |
| Profile picture | Top-right, last in the capsule | It is identity, not an action on this page |
| Primary action | The widest, only filled control in its row | One obvious next step |
| Secondary actions | Beside the primary, glass or tonal | Present but quiet |
| Row identity (art, icon) | Leading edge | Recognised before it is read |
| Row action (⋯, Play) | Trailing edge | Same column on every row, so the thumb learns it |
| Row value ("Dark Theme", "90%") | Trailing, grey, before the chevron | The answer sits beside the question |
| Destructive action | Last on the page, centred red word, set apart | Hard to hit by accident, easy to find on purpose |
| Alert buttons | Dismiss left, confirm right | Forward is to the right |
| Menus | Hung from their button, trailing edges aligned | The menu visibly comes from what you pressed |
| Times on a scrubber | Elapsed under the left end, total under the right | Each number sits where its end of the bar is |

## Labels next to controls

- **A setting's title says the thing, its note says the effect.** "Disable blur" / "Turns off the blur behind the player, lyrics and pages. Saves battery on older phones."
- **The current value is shown, not hidden behind a tap.** A choice row shows its value in grey at the end; a slider shows its number at the top right.
- **Section headers name the group in one or two words**, uppercase in Settings, bold sentence case elsewhere.
- **A footnote under a group** explains a consequence the rows can't fit ("Your home screen may take a moment to show the new icon.").
- **Icon-only buttons always carry a content description** worded as the action ("Play", "Open queue", "More options").

## Flows

### Opening something

Tap a card or row → the detail page slides in from the right (260 ms) wearing the item's palette → back slides it out to the right while the page beneath returns from a third of the way across. The page's colour lands while it slides, not after.

### Playing something

Tap Play / a row → the mini player appears above the tab bar with the song → tap or swipe it up → the full player rises, the app shrinking and blurring behind it → swipe down or the chevron → it settles back into the mini player. Nothing playing yet? Every part of the player shows a calm "Pick something to play" state, not an error.

### Choosing a setting

Choice row → a sheet with one grouped list and a checkmark on the current option → tap an option → it is chosen **and** the sheet closes. No Save button: every Settings change applies at once.

### Doing something destructive

Destructive row (red, last on the page) → alert titled with the action as a question ("Remove all downloads?"), a body that states the consequence with numbers, Cancel left, red confirm word ("Remove") right → done → a past-tense toast where there is something to confirm ("“%1$s” deleted"), with Undo where it can be undone.

### Long-press

Long-press (or right-click, or the ⋯ button) → the item lifts out, the app blurs, the menu hangs off its nearer edge → pick → the item settles back. The ⋯ button and the long-press open the **same** menu.

### Searching

Search tab → field at the top with recent searches below → type → suggestions update; the magnifier or Enter submits → results grouped with filter chips (Songs, Albums, Artists …) → ✕ clears and keeps the keyboard up, returning to recent searches. A segmented control picks the source where there is more than one.

### First run (onboarding)

1. **Consent**: what the app does with your data, "Agree and continue" as the one filled button, "Not now" as quiet text.
2. **Welcome**: real choices (theme, glass style) applied live behind the card, so you see what you're choosing.
3. **Tour**: one card per control, with a ring spotlight cut into a dimmed app around the real control, titled in the second person ("Your Speed Dial").
4. **Finish**: "Start listening".

Every step has one filled forward button and a quiet text way out ("Skip the tour"). Back steps back a card, never out of the flow. The tour can be replayed from Settings › About.

## Adaptive layout

**Lay out from the space you're given, never from the device.** Ask "how wide is my window (or my pane)?", never "is this a tablet?" or "is this landscape?". A phone in split screen is compact; a tablet split in half is medium; a foldable's inner screen is medium.

| Width class | Width | What changes |
|---|---|---|
| Compact | < 600 dp | Phone layout: floating dock, player as a sheet |
| Medium | 600–839 dp | Bars and mini player stop at 440 dp and centre; readable widths; square, capped player cover |
| Expanded | ≥ 840 dp | The player docks as a pane on the right, the pages and tab bar in a lane on the left |

Height has classes too (< 480, 480–899, ≥ 900 dp); a **short** window (phone on its side) is the one that puts the tab bar beside the mini player.

Rules:

- **One app, three shapes.** Every screen is shared; the classes change only how the app is put together, never which screens exist.
- **More, not bigger.** A wider window shows more cards and columns; it does not scale cards up. Shelf cards stay 150 dp; grids add columns at 140 dp minimum.
- **Readable widths cap text-heavy things**: bars 440, play row 600, lyrics 640, settings 720. The rest of the width is margin, centred.
- **Docked player pane**: 40% of the window, clamped 360–520 dp, only while the pages lane keeps at least 440 dp (otherwise the app falls back a class and the player stays a sheet). It arrives with a fade and a 24 dp slide in from the right. Each pane measures itself, so the pane lays out a phone-shaped player and the lane gets its own column counts. A setting ("Player beside pages") turns it off.
- **Change class without losing state.** Rotating or resizing across 840 dp crossfades with a slight scale (0.98 → 1); the song, position and queue scroll survive because their state lives above both presentations.
- **The cover is capped** (on detail pages at 60% of the height; on a medium player as a square capped both ways) and centred with a blurred fill at the sides.
- **Keyboard and mouse**: right-click = long-press; Space plays or pauses, Left and Right seek 10 s, Ctrl+Left and Ctrl+Right skip tracks (ignored while a text field has focus); horizontal wheel scrolls shelves; paging arrows appear on shelves.
- **Foldables**: half open with the fold across the window, the player puts the cover above the fold and the controls below it.
- **Try it before you build it.** Melo built two-pane Settings and Library and then removed them: they only appeared on very wide windows and made three cramped columns beside the player. Push navigation stayed everywhere.

## Loading and empty

- **The first page draws from cache while it refreshes**; the network never blanks a page that has something to show.
- **Skeletons match the real layout's metrics** so nothing jumps when content lands.
- **Empty sections are hidden** (header and all). A page that is wholly empty shows an invitation: a title and one line on how to fill it.
- **A 1.5 s grace** before showing "nothing playing" states, so a brief gap between songs doesn't flash an empty player.
