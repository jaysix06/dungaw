# Components

Each entry gives the component's **anatomy** (what it is made of, with sizes), its **placement** rules and its **behaviour**. All sizes are tokens from [foundations](foundations.md); all surfaces are the material from [liquid glass](liquid-glass.md).

Placement rules that hold for every component:

- **One filled thing per surface.** The primary action is the only solid fill (Play on a detail page, the forward button on an onboarding card). Everything else is glass, tonal or plain text.
- **Actions sit at the trailing end**; identity (artwork, icon, title) leads.
- **Touch target ≥ 48 dp**, even when the visual is 34 or 40 dp.
- **Text is one line with an ellipsis** in rows, titles and headers. Wrapping is for notes and body text only.
- **Long-press and right-click open the same menu.**

---

## Buttons

### Pill button (`MeloButton`)

| Style | Fill | Ink | Use |
|---|---|---|---|
| Primary | `primary` (white in dark, near-black in light; the cover's accent on artwork pages) | `onPrimary` | The one forward action |
| Tonal | `controlFill` drawn as light glass | `onSurface` | Secondary actions, settings actions |
| Outlined | same as Tonal | `primary` | The second of two actions |
| Text | none | `primary` | Quiet ways out: Skip, Cancel |

Anatomy: pill shape, height 56 (Large) or 48 (Medium), 16 dp side padding, optional 20 dp icon + 8 dp gap, label in `labelLarge` (15 sp semibold), one line. Disabled at 38% alpha. Pressed: scale 0.96 plus a pressed veil (onSurface 8%) over the fill.

Inside an alert's button row the same call becomes **a word, not a pill** (the iOS alert style): the confirm word semibold, the dismiss word regular, a destructive one in red.

### Round icon button (`MeloIconButton`)

48 dp target, 40 dp visible circle, 24 dp icon. With no colour given it is the page's glass (iOS's round bar buttons); with a colour it is a filled circle. Always has a content description.

### Play row (album, playlist, artist pages)

```
[ ⤮ Shuffle ]  [ 🔍 ]  [ ▶  Play            ]  [ ★ ]
   glass pill   circle   accent pill = half      optional
                        the row                  circle
```

- **Play** is a wide pill in the page's accent (with a 16% white sheen on its top 60%) and keeps **half the row**: the one solid thing.
- **Shuffle** is header glass and takes what is left; it names itself ("Shuffle") only when the Search circle isn't there to crowd it.
- **Search** opens in place: the circle widens into a field across the row while Shuffle and Play shrink to 60% and fade (spring 0.82 / 420). Back or ✕ folds it up and clears it.
- The row is capped at 600 dp on wide screens.
- Press response: the dent (sink and light turning over).

### Transport (the player)

Previous and Next are fixed, never moving targets, either side of a **large white circular Play/Pause**, which morphs between its two glyphs. Below it a glass **toggle dock** holds Shuffle, Repeat and Like as segments of one capsule, hairlines between inactive segments (an active segment's own fill marks its edge).

---

## Chips

### Filter chip (`MeloChip`)

34 dp pill inside a 48 dp target, 16 dp side padding, `labelLarge`. Unselected: `controlFill` (or page glass outside the Glass style); label medium weight. Selected: `primary` fill, `onPrimary` ink, semibold. Colours change over 150 ms. Haptic *Select*. Semantics: a tab.

### Wash chip (Home's mood chips over the colour wash)

A 12 dp rounded rectangle (14 × 8 dp padding, 15 sp semibold). Unselected: page glass, the wash showing through. Selected: the page accent laid on as more glass at 86% (opaque in Solid), ink black or white by the accent's lightness, and a dip to 0.88 that springs back.

---

## Headings

### Large title (`MeloLargeTitle`)

The page's name in `headlineLarge` (34 sp bold), at the gutter, 8 dp under the status bar, marked as a heading, one line. The page's own buttons go in a **trailing slot centred on the title's line**. A long title **shrinks to fit** beside the buttons (down to about 55% of its size) rather than running under them. On Home the title is the brand mark itself; a small M rides beside a written title on Home's own pages, and elsewhere appears only while the page refreshes (pull to refresh animates it).

Top-right buttons on a main tab sit together in **one glass capsule**: history, the page's options (⋯ or ⚙), and the profile picture last.

### Section header (`MeloSectionHeader`)

`headlineSmall` (22 sp bold), at least 48 dp tall. If the section opens a full list, **the whole header is the button**, shown by a quiet grey chevron right after the title (not a separate "See all" button). Optional subtitle in `bodyMedium` grey. Optional trailing slot for an action (a sort toggle).

Spacing: 32 dp above a section, 8 dp between header and content. Empty sections are hidden, header and all.

### Settings section header

The group's name **in uppercase**, `labelMedium` medium weight, +0.6 tracking, grey, inset to the gutter, 8 dp above and below. An optional footnote under the group in `bodySmall` grey explains it.

---

## Rows

### Song row (`MeloListRow`)

```
[ art 56 ]  12  Title (bodyLarge, label)            [ trailing ]
                Subtitle (bodyMedium, secondary)
```

- 72 dp minimum; artwork 56 dp with 8 dp corners (a **circle for artists**), 1 dp artwork outline; a video thumbnail is 16:9 at the same height instead of a cropped square.
- **Flat**: no card, no rim. A pressed wash only while held, inset 8 dp from the page sides and rounded 14 dp.
- Trailing, in order from inside out: a state indicator (playing bars, download state), then the ⋯ menu at the far end. A round Play button where the row is a search result.
- Tap plays or opens; long-press (or right-click) lifts the row into its menu.
- **Selection mode**: tap toggles; the selected row scales to 0.98, gets a 2 dp accent border and a numbered badge in its top-right corner giving its order.
- A playing row is tinted with a rounded fill (the queue's current song).
- Divider, where used, starts at the text: `gutter + 56 + 12`.

### Queue row

A drag handle (≡) leads, then the artwork, title and artist, and ⋯ at the end. The current song has no handle and sits on a rounded highlighted fill with the playing indicator before its ⋯. Swipe to dismiss with an undo.

### Settings row (`SettingsRow`)

```
[ icon in 30 dp slot ]  12  Title (bodyLarge)              [ trailing ]
                            Note (bodySmall, grey)
```

52 dp minimum, 16 dp side padding, 10 dp vertical. The icon slot is a fixed 30 dp so every row's text starts on the same line; the icon is plain (no coloured tile). The trailing slot decides the row's kind:

| Kind | Trailing | Tap |
|---|---|---|
| Navigation | grey chevron (20 dp, 60% alpha) | Opens a page |
| Switch | the switch | **The whole row flips it** |
| Choice | current value in grey (`bodyMedium`, max 150 dp, ellipsis) + chevron | Opens an options sheet |
| Slider | value in grey at the top right ("90%", "10 dp"); slider on its own line below the title | Drag |
| Action | a tonal word button ("Connect") | The button acts; the row may open details |
| Two actions | both under the text, end-aligned, equal widths: tonal then outlined | |
| Destructive | a centred red word, the row set apart at the page's end | Asks first |
| Account | 48 dp round picture, name in `titleMedium` semibold, what it is in grey ("Spotify"), chevron | Opens the account |

A disabled row dims to 38%. In Settings search, matching ignores case and accents (so "theme" finds "Thème"), and a group whose title matches shows whole.

---

## Surfaces and containers

### Card (`MeloCard`)

A quiet, rimmed surface with **no elevation**: the page card colour (the veil over the wash), a barely-there top gradient (onSurface 2.5% → 0), and a 0.75 dp rim in a vertical gradient (onSurface 16% → 5.5% → 9%), so the top edge catches light. 12 dp corners (20 for panels). Inside a grouped list it draws flat: the group does the grouping.

### Grouped list (`MeloGroupedList`)

Rows each on their own segment: 20 dp outer corners at the group's ends, 4 dp between rows, 2 dp gaps. Rows hidden by a search take no segment, so the group reshapes itself.

### Shelf

A sideways row of cards that **snaps to a card**, never stopping mid-card; content padding = the gutter. Card width 150 dp (two whole cards and the edge of a third). Lead shelves use hero cards (70% of the row, max 320 dp, a touch taller than wide at a 0.92 ratio, so the next card peeks in) and paging columns of song rows (88%, max 400 dp, column gap = gutter so the previous page ends at the screen edge). On a desktop window the shelf gains paging arrows and horizontal wheel scrolling.

### Bottom sheet (`MeloBottomSheet`)

28 dp top corners, a 36 × 5 grabber, content padded above the gesture bar. In Glass and Frost it is the app's material over the menu scrim; in Solid it is the raised grey (dark) or white (light) over a 40% black scrim. Short sheets skip the half-open stop.

**Options sheet** (`SettingsOptionsSheet`): centred title, one grouped list, a **checkmark on the chosen option**, an optional note under it. Choosing selects and closes.

### Menu (`MeloMenuPopover`)

220 to 280 dp wide, 26 dp corners, hung off the button it belongs to with **trailing edges aligned**. A button in the upper half of the screen gets a menu hanging down from its top; lower down the menu settles over the button from below. Rows can be grouped into segments (20 / 4 dp corners) with 12 dp between groups. Taps between rows land on the panel, not the scrim.

### Alert (`MeloAlertDialog`)

```
┌────────────────────────────┐
│        [ icon ]            │
│     Title (17 sp, semi)    │   centred
│   Message (15 sp, grey)    │   centred
├──────────────┬─────────────┤   hairlines
│    Cancel    │   Remove    │   words, 52 dp tall
└──────────────┴─────────────┘
```

Max 320 dp, 28 dp corners, padding 20 / 22 / 20 / 18. **Dismiss on the left, confirm on the right**; the confirm word semibold, red when destructive. Opens over a blurred, dimmed app (18 dp).

### Held menu (long-press)

The pressed tile lifts out of its page onto a plate at its exact size and look, the app behind blurs, and the actions hang off the tile's nearer edge. A tap on the lifted tile can preview it.

---

## Controls

### Switch (`MeloSwitch`)

A wide capsule with a pill-shaped thumb, in frosted film (plain drawing, no backdrop, so a page full of them scrolls freely). On = the system green at 78% (see-through enough to stay glass). Off = a faint film (white 16% / black 9%). Thumb: milky white (84% / 90%) with a bead-of-glass gradient and a 70% white rim. A settings switch shows a check or a cross in its thumb.

### Slider (`MeloSlider`)

A 5 dp frosted track filled with the accent up to the value, and a milky glass capsule thumb. Material's slider underneath, so steps, semantics and keyboard behave normally; only the drawing changes.

### Segmented control (`MeloSegmentedControl`)

For two to four choices (search sources, settings with a few states). A frosted track with 4 dp padding, 2 dp between segments, an 8 dp-corner white thumb carrying dark labels; the thumb lifts 6 dp past the track while it moves. Unavailable options are dimmed and a drag let go over them springs back.

### Search field (`SearchField`)

46 dp tall, 11 dp corners (or a pill among round glass controls), the page's field fill. The **magnifier is the submit button** (enabled once there is text). The hint is one line with an ellipsis. A ✕ appears once there is text; clearing **keeps focus and the keyboard up**, because emptying the field is how you get back to recent searches.

---

## Chrome

### Tab bar (the dock)

Five stable tabs (Home, Explore, Search, Library, Podcasts) in a floating rounded dock (22 dp corners), at the bar gutter, max 440 dp wide and centred on tablets. The selected tab has its **filled icon**, the selection pill behind it, its label and selected semantics. Tab icons bounce on press. Dragging along the bar carries the pill across tabs with a tick at each. A tap on Search while it's open focuses the field; holding Search opens it with the keyboard up from any tab. Scrolling folds the bar to a circle of the current tab beside the mini player. In landscape the bar shows icons only (64 dp per tab).

### Mini player

Sits above the tab bar at the same gutter and max width. Artwork, title, controls; a thin progress line (2 dp on glass, 2.5 dp plain) in the song's colour, brightened until it reads as light (saturation at least 45%, brightness at least 80%), with a soft glow rising 16 dp above it; an ambient rim when the colour wash is on. Swipe up (or tap) to open the full player.

### Full player (top to bottom)

1. Top bar: collapse chevron (left), "Now Playing", then Cast, Queue and ⋯ (right), as glass circles.
2. The cover (square card or full-bleed, by setting; capped and centred on tablets).
3. Title (bold) and artist (grey) left-aligned; the lyrics button at the right of the same block.
4. A one-line lyric strip that opens the lyrics.
5. Scrubber, with elapsed time under its left end, total under its right, and the quality badge ("Lossless") centred between them.
6. Transport: Previous · Play/Pause · Next.
7. The toggle dock: Shuffle | Repeat | Like.
8. A caption of the file: "FLAC · 44.1 kHz · 1626 kbps".

### Page top bar

On a main tab: the large title with its capsule. On a pushed page (`MeloPageScaffold`): a back button and the title ride up with the content as it scrolls (not a filled bar), and a **status-bar fade** (the page colour from 85% to 0 over the status bar plus 28 dp, falling off quadratically) keeps content from running hard into the clock while still letting the colour wash show. The iOS-style collapsing variant shrinks the large title into a small one on a see-through bar with a hairline.

### Detail page (album, playlist, artist)

The cover at the top (at most 60% of the screen's height, centred with a blurred fill at the sides on wide screens), a round glass **back** button top-left and the **⋮ menu** top-right over it (glyph colour chosen from the cover's top band), the title and metadata, the play row, then the action buttons (download, add, share …) in the order the user set in Settings › Album and playlist pages, with the rest in the ⋮ menu. The whole page wears the cover's palette.

### Queue sheet

"Next up" in `headlineMedium` with a count under it ("6 tracks lined up."), a glass chip on the right naming where the music comes from ("Late Night Drive"), the rows, and at the foot a floating dock: a capsule of Shuffle, Repeat and Sleep timer beside a separate ⋯ circle.

---

## Feedback and state

- **Skeletons**: grey blocks at the exact sizes of what they stand for (52 dp art, ragged text lines of 14 and 11 dp, a 7 dp gap), with the shimmer sweep. A skeleton and its real component share the same width functions.
- **Like heart**: monochrome at rest; the red only lives in the animation.
- **Quality badge**: a small waveform glyph and a word ("Lossless").
- **Download indicator**: reflects what is already on the device.
- **Empty states**: a title and a body that names the way to fill it, in the page's own type; no illustration needed.
- **Snackbar**: a short past-tense result, with Undo where it can be undone.
