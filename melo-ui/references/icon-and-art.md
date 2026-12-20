# Icon and art direction

How Melo's mark, app icons, splash and overall art are made, and how to make your own in the same spirit. The M itself is Melo's identity: learn from it, draw your own.

## The art direction in one paragraph

**The interface is monochrome; colour belongs to the music.** Covers and artist photos keep their full colour (with a faint 1 dp outline so a white cover doesn't melt into a white page), and everything around them is grey until the cover's colour flows into it ([colour inheritance](color-inheritance.md)). The brand's own colour appears in very few places: the icon, the splash, and the colour wash when nothing is playing. Restraint is the reference: Melo names Nothing OS for its restraint and its dotted type, as a mood, not a source to copy.

## The mark

Melo's mark is an **M drawn as two soft peaks, the second overlapping the first**: a sound wave, a pair of hills, a level meter.

| Property | Melo's choice | Why it works |
|---|---|---|
| Shape | Two rounded peaks; the left one taller and leaning, the right one lower and overlapping it | Reads as an M at 16 px, and as motion (a wave) at 512 px |
| Construction | One filled path made only of quadratic curves; no strokes, no hard corners | Scales cleanly; soft corners match the app's rounded UI |
| Fill | A **vertical gradient**, pale at the top to saturated at the bottom | The pale top reads as light hitting the crest; the saturated base gives it weight |
| Ground | Near-black with a **whisper of the mark's hue** | Pure black looks flat next to a coloured mark; a tinted black makes the pair feel lit by the same light |
| Master | `design/melo-mark.svg` (256 × 256 viewBox), plus a 512 px PNG on Melo's black | One vector source; every icon, splash and header copy is generated from it |

### Colourways

Each launcher icon is the same mark with its own gradient and its own tinted black:

| Colourway | Gradient top → bottom | Background |
|---|---|---|
| Mint (default) | `#CBE4D8` → `#8FE3BC` | `#05060A` |
| Ice Blue | `#D0E3F1` → `#80BDEB` | `#010410` |
| Amethyst | `#D6CBE8` → `#AA8CE4` | `#030309` |
| Emerald | `#6FD3A2` → `#2DB774` | `#FEF8EF` (warm cream: the one light icon) |
| Monochrome | `#FFFFFF` → `#E4E4E6` | `#000000` |

The pattern behind the numbers: **the top stop is the hue at low chroma and high tone (almost white, just tinted); the bottom stop is the same hue at medium chroma.** The background is the hue at a tone of about 2–4%. Emerald inverts it: a deep, saturated green on cream.

The README's launcher renders go further: the M as **pearlescent 3D glass**, a soft highlight on its upper-left, the colour deepest at the tips. That is the marketing render; the shipped icon stays the flat gradient so it reads at small sizes.

### Where the mark appears

| Place | Form |
|---|---|
| Launcher icon | Adaptive icon: background colour layer + mark foreground + a **monochrome layer** for themed icons |
| Notification | The plain white M, no gradient (Android draws notification icons as a silhouette) |
| Splash | The M rising in the colour of the icon you launched from |
| Home's title | The mark itself is the title |
| Beside a written title | A small M on Home's own pages; elsewhere only while refreshing, where pull to refresh animates it |
| Onboarding welcome | The mark heads the welcome card |
| Lyrics share card, headers | The same shape, tinted to fit what's behind it |
| Ambient colour with nothing playing | The colour wash takes the icon's colour |

## The splash: the M rises

The system splash plays an animated vector (it runs off the app's main thread, so it stays smooth while the app starts), 1070 ms in all:

1. **0 ms**: the left peak springs up from the baseline (scale Y 0 → 1 over 560 ms, with an overshoot curve `(0.3, 1.45, 0.55, 1)`).
2. **150 ms**: the right peak follows, the same way. Together they read as a level meter jumping.
3. **560 ms**: a slanted white band of light sweeps across the mark once (480 ms), as the fill brightens (200 ms).
4. The last frame is the "lit" M, in the colour of the chosen icon. When the app has drawn its first frame, the splash opens into it through an **iris**: a feathered circle growing from the mark (700 ms) to reveal the app.

The lesson: one short, physical gesture (rise, catch the light, open) that's over before the user has to wait for it, and that hands over to the app instead of cutting.

## Type in the identity

- **Doto**, a dotted (dot-matrix) variable font, is the identity face: the wordmark only, bold, bundled with its OFL licence.
- The interface uses one sans family in regular, medium, semibold, bold and heavy (Melo bundles SF Pro Display; for your own product pick a family whose licence covers app bundling, such as Inter).
- No stretched text, no remote fonts, no all-caps body copy.

## Marketing and store art

Melo's README screenshots follow a template you can reuse:

- A **dark background tinted with a hue**, often a soft gradient.
- A **big bold headline** in two to four words ("Make it yours").
- A **grey one-sentence subtitle** that lists what's inside ("App icons, themes, Liquid Glass and settings for everything else.").
- The real UI on a phone frame, showing real covers so the colour comes from the music.

## Colour pairs for tiles

Mood and genre tiles use a **deep background with a pale ink of the same hue**, so the label is legible without falling back to white:

| Tile | Background | Ink |
|---|---|---|
| Energy | `#147A35` | `#E2F6A2` |
| Relax | `#087FAE` | `#B4E9FF` |
| Chill | `#0C706B` | `#A6F0E6` |
| Party | `#A82B68` | `#FFB8DC` |
| Sleep | `#39216F` | `#C9B6FF` |

Rule: same hue family, background at a low tone and medium chroma, ink at a high tone and low chroma. Check the pair reaches 4.5:1.

## Make your own mark in this style

1. **One idea, two shapes.** Pick a letter or object that two overlapping soft forms can draw. *Done when* it reads at 16 × 16 px in one flat colour.
2. **Draw it with curves only.** No strokes, no sharp corners; build it as one filled path. *Done when* the SVG has a single path and no stroke attributes.
3. **Give it light.** A vertical gradient from a near-white tint of your hue (top) to the hue at medium chroma (bottom). *Done when* the gradient reads as light from above, not as two colours.
4. **Tint the black.** Background at 2–4% tone with a trace of the hue. *Done when* the background looks black next to pure black but warmer or cooler.
5. **Make the variants.** Adaptive foreground and background layers (Android's 108 dp canvas, mark inside the central 66 dp safe zone), a monochrome layer, a white silhouette for notifications, and two or three colourways if users can choose. *Done when* each variant has been seen on a real home screen, light and dark wallpapers.
6. **Animate it once.** A splash gesture under about a second that ends on the static mark. *Done when* it plays from a cold start without a stutter.

For the craft of drawing and testing the mark itself, the `logo-design` skill covers briefs, optical refinement and test sheets.

## Licence

Melo is GPL-3.0. Its ideas, patterns and numbers are free to learn from; copying its code brings the GPL with it, and the M mark and the Melo name are its identity, so draw your own.
