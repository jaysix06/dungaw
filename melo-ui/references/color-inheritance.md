# Colour inheritance: how components follow the canvas

Melo's chrome has no colour of its own. Colour comes from the **canvas** (the playing song's cover, an album's cover, the colour wash) and reaches every component by one of a few routes. No component looks at a cover and picks a colour for itself; they all take a finished palette, so every artwork page is tinted by the same recipe and every text colour on it is already known to be readable.

This file covers: reading colour off artwork, the palettes built from it, the seven routes by which components inherit it, the guards that keep it readable, and where the colour comes from in an app with no images.

## 1. Reading colour off a cover

Two readers, for two jobs.

### The seed (for whole palettes)

1. Load the cover at **128 × 128**, software bitmap (pixels must be readable), off the main thread.
2. Quantise to at most 128 colours (Material's Celebi quantiser).
3. If the cover is mostly neutral (at least 92% of it at chroma 8 or less, at most 3% above chroma 18, mean chroma 9 or less) and its average colour is near grey, the seed is that grey. **Grey stays grey.**
4. Otherwise score every quantised colour in **HCT** (hue, chroma, tone: Material You's perceptual colour space): its share of the image (with hue neighbours ±15° counted together), its chroma against a target of 48, and how close it is to a *representative* average of the cover's colourful pixels. Excessively saturated outliers are penalised.
5. Refine the winner toward the local pixels of its hue, then cache it by URL (an LRU of 128). A cover seen before is tinted on its first frame.

### The accent swatch (for the one accent colour)

1. Run Android's Palette over the cover for 24 swatches, **with its filters cleared**. The default filter throws away near-black and near-white, which is everything there is on a dark or monochrome sleeve.
2. Drop swatches darker than HSL lightness 0.16 (unless that is all there is; then take the brightest).
3. Pick the swatch with the highest `chroma × √population`. Chroma makes a colour read as a colour; the square root keeps a speck from beating a colour the sleeve is made of. Swatches paler than lightness 0.80 count half, so a cream loses to a real colour.
4. Make it an accent: saturation into 0.55 to 1.0 (but a swatch under 0.12 saturation is left grey), lightness into **0.62 to 0.78 in dark** mode, **0.30 to 0.44 in light**. Now it reads on the theme background.

## 2. The palettes built from it

### Artwork palette (album, playlist and artist pages)

Built from the seed in HCT so lightness is perceptual. Below chroma 8 the page stays grey.

| Slot | Dark | Light | Job |
|---|---|---|---|
| background | tone 10, chroma ≤ 18 | tone 96, chroma ≤ 10 | The page: the cover's hue, nearly black or nearly white |
| elevated | tone 20, chroma ≤ 16 | tone 89, chroma ≤ 14 | Raised things: glass buttons, chips, the shuffle pill |
| onBackground | tone 98, chroma ≤ 4 | tone 10, chroma ≤ 6 | Titles |
| onBackgroundVariant | from tone 72 | from tone 42 | Second-line text, pushed until it reads |
| accent | from tone 80, chroma ≤ 56 | from tone 40 | Play, icons, links, pushed until it reads |
| onAccent | `#111111` if accent luminance > 0.4, else white | | The Play label |
| divider | onBackground at 14% | | Hairlines |

"Pushed until it reads" is `readableOn`: start at the given tone and step 2 tones away from the background until the contrast is at least **4.5 : 1** (WCAG AA).

The detail page (album, playlist, artist) uses a richer variant, the **page palette**, from three reads of the cover: the dominant swatch, the vibrant swatch and the **edge band** (the cover's bottom 18%). The page *wash* is taken from the edge band, so the page reads as the artwork's blur carrying on below it. In dark: background = dominant at lightness 0.13, wash = edge at 0.14 to 0.24, elevated = dominant at 0.22, accent = vibrant at 0.62 to 0.78, text white and white 80%, divider white 12%. Light mirrors it at lightness 0.91 / 0.78 to 0.90 / 0.83 / 0.30 to 0.44 with black text. The cover's top band (10%) is measured too, to choose white or dark glyphs for the back button over it.

### Now-playing tint

The playing song's accent swatch (section 1), provided at the app root. It is null while nothing plays, so each component keeps its own colour then. On a skip **the last song's colour holds until the new cover has been read**, then crossfades over 260 ms. The whole app wears this one colour for the playing song: the colour wash, the selected tab, the mini player's progress, the glass tint.

### Colour wash (the "Colour background" setting)

Three soft radial blobs drift behind every page:

- **primary**: the now-playing tint (or, with nothing playing, the colour of the app icon the user picked)
- **primary dimmed** to 70%
- **secondary**: the cover's most common colour; with no cover, the *companion* of primary (hue turned 28°, value × 0.8)

Each blob's HSV value is held between **0.6 and 0.85** so a pale cover never washes the page out under its text and a dark cover still leaves some colour. Alpha 0.30, radius 48% of the screen's long side, each on its own Lissajous path (whole-number speeds, so the loop joins up) over a **36 s** cycle. Colour changes crossfade over 900 ms. See [performance](performance.md) for how it stays cheap.

### Player backgrounds

Two choices, both read from the cover:

- **Artwork colour field**: the cover at 120 px is averaged into an 8 × 8 grid (saturation × 1.12, lightness floor 0.045), mirrored and shifted by a per-song seed so it isn't a literal blur of the cover, upsampled to a 48 × 48 texture with smoothstep, and blurred with three box passes (which approximate a Gaussian and melt the grid's seams). It is computed once off the main thread, cached, and scaled up to the screen. The scrim follows the cover's brightness so the white controls always read: black at `0.22 + 0.38 × lum` at the top, `0.10 + 0.30 × lum` at 35%, `0.22 + 0.38 × lum` at 60%, `0.34 + 0.40 × lum` at the bottom. A dark cover keeps its colour almost untouched; a bright one is dimmed just enough.
- **Mesh**: four colours picked from the swatches (colourful ones first, at most one neutral, missing slots fanned out by turning the hue 24° at a time), each *tuned* (saturation × 1.35, lightness 0.28 to 0.58, so no cover gives a muddy mesh), drawn as radial blobs over a base of the first colour at lightness 0.12, blurred 64 dp, scaled 1.3× so the blur's clamped edges never show, with a 14% → 42% black scrim. Colours crossfade over 1.4 s. On a skip the blobs drift a little under half a turn over 8 s, then stop.

### Vibrant theme

The whole app in the accent's hue: page = accent with saturation 0.45 to 0.88 and value × 0.22 (held between 0.086 and 0.164), so the page is plainly that colour and white text still reads. Surfaces are lifted toward white by fixed steps (surface 5%, surfaceVariant 12%, outline 18%, second-line text 70%). Changes ease over 900 ms.

## 3. The seven routes components inherit by

This is the answer to "how does a component's colour follow the canvas?". Use the first route that fits; most components need none of the others.

### Route 1: the tinted theme (`tintedBy`)

On an artwork page the page palette is laid over the whole Material colour scheme. Every component already on the page reads its usual role and gets the cover's colour without knowing about it.

| Role | Becomes |
|---|---|
| primary / onPrimary | accent / dark ink once the accent's luminance passes 0.18, else white |
| primaryContainer | `lerp(wash, accent, 0.28)` |
| background, surface | wash |
| surfaceVariant, secondaryContainer | elevated |
| onSurfaceVariant | onBackgroundVariant |
| surfaceContainerLowest … Highest | `lerp(wash, onBackground, 0.02 / 0.05 / 0.08 / 0.11 / 0.14)` |
| outline / outlineVariant | onBackgroundVariant at 50% / divider |

The container ladder is the important trick: the same five-step grey ladder as the base theme, rebuilt by mixing the page colour toward its text colour. A card on a red album is a slightly lighter red, never grey.

The player sheet animates its whole scheme the same way when the song changes: **one** progress value from 0 to 1 on a spring, with every role lerped from the old scheme to the new, instead of 30-odd separate colour animations.

### Route 2: the page accent cascade

Chrome that sits *on* the page (the selected tab, mini-player progress, a chip on the wash) asks `pageAccent()`, which answers in order:

1. the colour wash's accent, while the wash is on;
2. else the now-playing tint;
3. else the theme's primary.

This stops a page sitting on a red wash with a white tab: two unrelated colours on one screen.

### Route 3: glass samples the canvas

The wash is drawn **inside** the recorded layer the glass bars sample, so the tab bar and mini player pick up its colour by blurring it. Nothing has to pass the colour along. The liquid-glass lens and the clear-glass rim also brighten and saturate whatever is under their edge, so a glass edge automatically takes the colour of the backdrop beneath it (see [liquid glass](liquid-glass.md)).

### Route 4: the veil

A card or grouped list on a page over the wash uses a *veil* instead of a solid fill: black (dark) or white (light) at **35%** in Glass, the frost fill in Frost, and its own opaque fill in Solid (where the wash stops at the card's edge). Sheets, dialogs and menus keep their own fills.

### Route 5: the ambient rim

A floating surface over the wash (the mini player) catches the wash's light on its edge: a 1.25 dp stroke in a vertical gradient from the accent mixed 40% toward white (20% in light) at 85% alpha at the top, to the accent at 50% at the bottom, over a faint fill of the accent at 10% (8% light). It reads as glass whose rim saturates what lies under it.

### Route 6: page chrome accent

In the Frost and Solid styles (which can't show the page through themselves), the bars at the foot of the screen take the colour of the page on top. Each page registers its colour by owner on a stack; the top one wins and a page only takes back what it put there. The bar's fill and ink ease to the page's colour over **380 ms** (the length of the page's way in). The bar's quieter roles are derived: `surfaceVariant = lerp(fill, ink, 0.14)`, `onSurfaceVariant = lerp(fill, ink, 0.78)`, `outline = lerp(fill, ink, 0.24)`. If white must read on a colour, darken it 4% at a time, keeping its hue, until white is at 4.5 : 1.

Liquid Glass is left alone here: it already shows the page through itself.

### Route 7: chrome tone

A strip of chrome that may sit on ground of either brightness (the back and menu buttons over a cover) gets its own small theme: white glyphs on dark ground, near-black on light, whatever the app's theme. The tone comes from the measured brightness of the cover's top band, and a change crossfades over 320 ms so the icons *turn* rather than cut. The header glass under those glyphs lerps between its light and dark forms on the same value: fill white 62% ↔ black 30%, sheen 22% ↔ 10%, rim top white 85% ↔ 30%.

### Smaller inheritors

- **Skeletons** on a page of its own colour take tones of that page (`LocalSkeletonTones`), not the theme's grey.
- **Glass tint** defaults to "Playing song": the glass fill takes a 28% wash of the now-playing tint.
- **Wash chips**: unselected, glass with the wash showing through; selected, the page accent laid on as more glass at 86% (solid in Solid), with ink black or white by the accent's lightness.

## 4. Guards

- **Grey stays grey.** Anywhere saturation is raised to a floor, skip colours below 0.12 saturation (HSL) or chroma 8 (HCT). HSL's grey has hue 0, so lifting it invents red or maroon.
- **Contrast is computed, never eyeballed.** Second-line text and accents are stepped until 4.5 : 1. White-on-accent flips to dark ink past luminance 0.18 (page) or 0.4 (artwork palette) or 0.5 (chips).
- **Palettes settle.** A cover read before is tinted from the first frame (caches by URL). A cover seen for the first time starts in the theme's greys and warms into its colours over 320 ms (a cut with reduced motion).
- **Hold the last colour.** During a skip, keep the previous song's colours until the next cover is decoded; never flash back to the default.
- **Artwork itself is never tinted.** Covers, artist photos and playlist art keep their original colours; only the interface around them changes.

## Recipe: make a new component follow the canvas

1. Draw it with roles only (`primary`, `surfaceContainer`, `label`, `separator` …). On an artwork page Route 1 already tints it.
2. If it sits on the main pages over the wash, give it `pageCardColor(...)` (Route 4) or the page's glass, and take its accent from `pageAccent()` (Route 2).
3. If it floats over the pages, give it the material (`meloGlass`) and let it sample (Route 3); add `ambientRim` if it should catch the wash's light (Route 5).
4. If it sits on artwork of unknown brightness, wrap it in the chrome-tone theme (Route 7).
5. Check it on a red cover, a pale yellow cover, a black cover and a grey cover.

## An app with no images

The routes above never care where the seed came from; they only need one colour. When the app's content carries no images (a to-do list, a banking app, a dashboard), give them a seed from one of these, in this order of preference:

1. **The colour of the item itself**, where items have one: a project's label colour, a calendar's colour, a category colour. The item's detail page then wears that colour exactly as an album page wears its cover's.
2. **A colour the user picks.** Melo's own precedent is its *Glass tint* setting: a short list (white, black, blue, purple, pink, orange, green) plus a "follow the content" option. Offer the same: a few named colours, and "follow the content" where there is content to follow.
3. **The brand colour**, the same way Melo's colour wash takes the app icon's colour when nothing is playing.

Then run the seed through the same pipeline: build the palette in HCT, keep it grey below chroma 8, step text to 4.5 : 1, and let every component inherit through the routes. With no seed at all, the app is simply the grey ladder and its fixed semantic colours, which is a complete, finished look on its own, not a fallback.

Category tiles (folders, topics, filters) use the paired colours from [icon and art](icon-and-art.md#colour-pairs-for-tiles): a deep background with a pale ink of the same hue.
