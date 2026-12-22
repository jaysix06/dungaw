# Performance

Glass, live colour and springy motion are expensive. Melo keeps them smooth with a handful of habits. Each is listed as **the rule**, **why**, and **how Melo does it**, so you can carry the idea to any toolkit.

The one-line summary: **compute colour once, record the background once, animate in the draw phase, and let decoration stop when nobody is looking.**

## 1. Animate in the draw phase, not in composition

**Rule:** a value that changes every frame (scroll offset, sheet progress, a press scale, a blend fraction) is *read* inside a draw or layout lambda, never in the composable body.

**Why:** reading it in the body recomposes the whole subtree every frame. Reading it in `graphicsLayer { }`, `drawBehind { }`, `offset { }` or a `() -> Float` lambda only redraws.

**How:** press scales use `graphicsLayer { scaleX = s.value }`; the sheet's theme state (`SheetThemeState`) works out its expansion-dependent colours inside `graphicsLayer`; glass takes its tint as a lambda; the lifted selection pill moves with a layout-only placement, never a recomposition.

## 2. Blend a whole scheme with one animation

**Rule:** when the page palette changes, animate **one fraction** and lerp every colour from it.

**Why:** animating each colour role separately is dozens of state objects ticking; Melo's batch lerp dropped from 68 state reads to none per frame.

**How:** one `Animatable(0f → 1f)`; each role = `lerp(old.role, new.role, fraction)` read where it's drawn.

## 3. Record the background once; let every glass share it

**Rule:** one recorded backdrop (the app layer) and one for full-screen overlays (the screen layer). Every glass surface samples one of them; nothing inside a recorded layer samples that same layer.

**Why:** each extra recording is another full-screen render. A glass surface that samples its own parent feeds back into itself.

**How:** `layerBackdrop` on the page root; glass bars, sheets and menus draw from it with `drawBackdrop`. Pages showing a WebView pause recording (a WebView can't be recorded) and use a plain cut instead of a transition.

## 4. Sample small, blur small

**Rule:** blurred glass samples its backdrop at a third of the resolution; only the clear glass, which refracts sharp detail, samples at full size.

**Why:** a blur at 33% resolution costs about a ninth of the pixels and looks the same once blurred.

**How:** `RESOLUTION_SCALE = 0.33f` for the blurred glass styles (and the detail page's folded header), `backdropScale = 1` for clear liquid glass.

## 5. Quantise animated blur and cache the effects

**Rule:** an animated blur radius moves in even steps (2 px), and each step's `RenderEffect` is built once and reused.

**Why:** a new blur effect object per frame is garbage and GPU setup. Steps of 2 px are invisible in motion.

**How:** the app blurring behind the player: `quantizedBlurPx` → `BlurEffectCache.get(px)`, up to 120 px.

## 6. Precompute the big backgrounds off the main thread

**Rule:** full-screen colour backgrounds are made once per cover and scaled up, never blurred live.

**Why:** a live full-screen blur of a moving cover is the single most expensive thing a music app could draw.

**How:** the player's artwork field shrinks the cover to a **48 × 48** texture, blurs it once off the main thread, caches it (`LruCache`, 64 entries) and only scales it up on screen. The mesh backdrop does the same with its palette.

## 7. Read colour once, at 128 px, and cache it by URL

**Rule:** colour extraction runs on a 128 × 128 copy of the image, off the main thread, and its result is cached by the image's URL.

**Why:** quantising a full-size cover on every visit is wasted work; the colours of a 128 px copy are the same colours.

**How:** seed and accent caches of 128 entries each (`ArtworkPalette`), a page-seed cache of 128 (`DetailPageChrome`), and a scheme cache of 256 (`ColorSchemeProcessor`). Palettes are `@Immutable` so Compose can skip unchanged readers.

## 8. Let decoration rest

**Rule:** ambient motion runs at a low step rate, pauses while the user is touching, and stops when it can't be seen.

**Why:** the eye reads a slow drift at 8 frames a second just as well as at 60, and a scroll deserves every frame.

**How:** the colour wash moves its radial-gradient blobs (gradients, no blur) every **120 ms**, holds still for **1.5 s** after any touch (`AmbientHold`), and stops entirely while the player covers the pages, while the app is in the background, or under a WebView. The mesh backdrop drifts and then **settles**, so a long listen isn't a long animation.

## 9. Draw controls plainly

**Rule:** small controls that appear many times a page draw their glass look with ordinary shapes and gradients, not with a backdrop.

**Why:** forty switches each sampling a backdrop is forty extra blur passes per frame of scroll.

**How:** switches, sliders and the segmented control's track are frosted film: gradient fills, a rim, a milky thumb.

## 10. Make skeletons the same shape as content

**Rule:** a loading placeholder uses the very same size functions as the thing it stands for.

**Why:** when the content lands, nothing shifts, so there's no relayout jank and no visual jump.

**How:** skeleton rows share their width functions with real rows; the shimmer gradient is built once in `drawWithCache`.

## 11. Images: hardware bitmaps at the size you draw

**Rule:** request images at the size they're drawn, keep them as hardware bitmaps, and only ask for software bitmaps when you need to read pixels.

**Why:** hardware bitmaps live on the GPU and never cost a copy at draw time; oversized decodes waste memory.

**How:** art requests sized to the drawn size, capped at **2048 px**; `allowHardware(false)` only for colour extraction; crossfades done natively by the image loader instead of by recomposition. A held item's lift captures its bitmap once.

## 12. Animate what's cheap

**Rule:** prefer animating transforms (scale, translation, alpha) and redrawing the rest.

**How:** the segmented control draws its labels twice (one colour under the thumb, one outside) and clips between them, rather than animating each label's colour.

## Escape hatches

Always give the user, and slow devices, a way out:

| Escape | Effect |
|---|---|
| Disable blur setting | No blur behind the player, lyrics or pages ("Saves battery on older phones.") |
| Solid surface style | No backdrop sampling at all |
| Below API 31 | Solid automatically (no `RenderEffect`) |
| Below API 33 | No clear liquid glass (no AGSL shaders) |
| Remove animations (system) | Motion falls to the reduced 90 ms fade; the colour wash and mesh hold still |
| Big tablet screens | Cap the blur radius and size the blurred layers to the pane, not the window (a 3200 × 2136 screen is a lot of pixels to blur) |

## A checklist before you ship a screen

- Every per-frame value is read in a draw or layout lambda.
- Glass on this screen samples the shared backdrop, and nothing samples itself.
- Blurred glass uses the reduced backdrop scale.
- Any background derived from artwork is computed once, off the main thread, and cached.
- Ambient motion pauses on touch and stops when hidden.
- Skeletons and real content share their size functions.
- The screen still looks finished with blur off, in Solid, and with animations removed.
