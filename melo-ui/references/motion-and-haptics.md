# Motion and haptics

What makes Melo's transitions feel premium is not any single animation. It is that **everything moves on a handful of shared timings**, so the whole app feels like one thing moving; that **anything a finger touches answers at once**; and that **anything that lands, lands on a spring**.

## The rules

1. **Fades and colour changes use one of three durations. Anything a finger moves, or that lands somewhere, uses a spring.**
2. **Read the motion as physical.** Pressed things sink; lifted things overshoot slightly as they come off the page; things that arrive decelerate into place; things that leave go faster than they came.
3. **Exits are shorter than entrances.** A page fades out in 100 ms but in over 160 ms; a menu springs open but closes in a 150 ms tween.
4. **Every animation has a cut.** With Android's Remove animations on, each spec becomes an instant change (or a ≈ 90 ms crossfade where a jump would be confusing). Loops (shimmer, colour blobs, mesh drift) hold still.
5. **Colour never cuts.** A palette, a tint or a page colour always crossfades, and a new song's colour waits until it has been read so nothing flashes.
6. **A press always plays out.** A quick tap is a press and a release a frame apart; an animation driven by `isPressed` would barely move. Melo drives press motion from the *press events*, so the push-in completes even on the shortest tap and the release waits for it.

## Timing tokens

### App tokens (`ui/theme/MeloMotion`)

| Token | Value | Used for |
|---|---|---|
| **Fast** | 150 ms | A control reacting to a touch: press states, toggles, icon swaps, chip colours |
| **Standard** | 220 ms | Something appearing or changing in place: fades, colour, text swaps |
| **Emphasised** | 320 ms | Something large arriving: a page's palette, a sheet's content, the player backdrop |
| **Easing** | `cubic-bezier(0.25, 0.1, 0.25, 1)` | iOS's default curve: quick out of the blocks, long gentle landing. (It is exactly CSS `ease`.) |
| **Press spring** | damping 0.8, stiffness 900 | A pressed control shrinking and coming back: firm, no wobble |
| **Move spring** | no bounce (1.0), stiffness 500 | Something moving into place: a pill, a page, a sheet |
| **Bounce spring** | damping 0.6, stiffness 420 | A playful landing with a small overshoot: selection pill, like button |

### Layout tokens (`sharedUi/MeloMotion`, for changes of shape)

| Token | Value | Used for |
|---|---|---|
| Emphasized | 380 ms, `cubic-bezier(0.2, 0, 0, 1)` | A pane growing or shrinking, the player docking |
| Decelerate | 280 ms, `cubic-bezier(0.05, 0.7, 0.1, 1)` | Something arriving on screen |
| Exit | 90 ms, linear | The out half of a fade-through |
| Standard | 250 ms, `cubic-bezier(0.2, 0, 0, 1)` | Small state changes |
| Page slide | 340 ms, emphasized easing | Navigating between pages in a lane |
| Pane spring | damping 0.9, stiffness 380 | A split following a window resize, settling without overshoot |
| Reduced | 90 ms | What every spec shortens to with reduced motion |

## Catalogue of transitions

### Pages

- **Tab switch**: the new page slides in from the side of its tab (direction by tab order) over 220 ms; the old one slides out the other way over 220 ms. Easing `(0.2, 0, 0, 1)`.
- **Push a detail page**: slides in over 260 ms from the full slide distance; the page underneath moves only a third of that distance (parallax) and fades out in 100 ms. The new page fades in over 160 ms after a 30 ms delay, so the slide leads and the fade follows.
- **Back** reverses the direction. **Predictive back** lets the gesture drive the transition and springs back on an undone swipe.
- **WebView pages cut in and out**: their surface redraws on every frame of an alpha or offset animation and flickers.
- **Changes of window shape animate** (rotation, resize, docking the player); nothing pops.

### Palettes and colour

| What | Duration |
|---|---|
| A page warming into its artwork colours | 320 ms (Emphasised) |
| Now-playing tint after a skip | 260 ms |
| Bars taking a page's colour (Frost/Solid) | 380 ms (the page's way in) |
| Chrome glyphs turning white ↔ dark over a cover | 320 ms |
| Player sheet's whole colour scheme | one spring (stiffness medium-low), all roles lerped together |
| Colour wash blobs | 900 ms |
| Vibrant page colour | 900 ms |
| Player artwork background | 900 ms fade from the old field to the new |
| Player mesh colours | 1400 ms; blobs drift ≈ 0.45 of a turn over 8 s after a skip, then stop |

### Presses

| Response | Spec | Where |
|---|---|---|
| **Scale** (`meloPress`) | 0.96 while pressed, spring 0.8 / 650 | Buttons, chips, artwork tiles |
| **Press wash** | rounded fill (onSurface 12%) bleeding 6 dp past a card (8 dp past a row), 16 / 14 dp corners; in 90 ms, out 240 ms | Cards and rows: nothing moves, the wash shows the hit area |
| **Dent** | sinks to 94% in 90 ms while its light turns over (flat black 16% veil); springs back damping 0.55, stiffness medium-low | Play pill, header buttons: a dome pushed into a dish |
| **Bounce** | glyph squashes to 66% over 170 ms, then springs back with damping 0.3 so the overshoot past full size is plainly visible | Tab-bar icons |
| **Pulse** | a radial glow swelling out to 1.45× the button's half-width (starting at 55% of that) over 620 ms, alpha 0.32 fading quadratically, drawn behind the button so it spills past the edges; a new press restarts it | Transport buttons |
| **Pressed veil** | `pressedFill` (8%) laid over a filled button while the finger is down | Filled buttons, alert words |

### Controls

- **Switch**: the thumb travels on a spring (0.78 / 700). Pressed, it stretches to 1.18× *from the edge it is leaving*, so the stretch reads as reaching across, and its milky fill clears to 55%. It buzzes when it flips (but not on its first appearance, so switches scrolling into view stay quiet).
- **Slider**: 5 dp frosted track; the glass-capsule thumb swells to 1.22× (spring 0.6 / 800) and clears to 60% while held. A haptic tick at each step crossed, like a detent; no tick marks drawn.
- **Selection pill and segmented control**: lift, travel, squash and land; see [liquid glass](liquid-glass.md#the-lifted-selection-pill-tab-bar-and-segmented-control).
- **Chip on the wash**, when chosen: snaps to 0.88 and springs back (medium bouncy); its fill fades in over 240 ms. Let go, it only loses its fill.
- **List row in selection mode**: scales to 0.98, a 2 dp accent border grows in over 180 ms, a numbered badge marks its order.
- **Play / pause**: one glyph that *folds* between the two. The triangle is drawn as two halves; each half has the same four corners as one pause bar, so the change is those corners travelling while their rounding grows into the bars' capsule ends (spring 0.85, stiffness medium-low). The seam down the triangle's middle stays sharp so it never shows as notches.
- **Like**: played from the tap, never from the liked state changing (so a song that arrives already liked, a status that loads late, or a skip never sets it off). Over 1100 ms: the heart pops in filled and red, scaling 0 → 1.2 → 1 in the first half; a ring of eight short rays (rotated 22.5° off vertical so none lands in the heart's notch, alternate rays shorter) grows to 1.4× and fades; the red brightens as it lands, then eases back to the ordinary monochrome ink. **The resting liked state is never red.** The favourite star does the same in yellow.

### Popups and sheets

| Popup | In | Out |
|---|---|---|
| Menu hung off a button | grows from the button on a spring (0.74 / 520) | 150 ms, fast-out-linear-in, back into the button |
| Alert | springs in at the centre (0.8 / 600) | |
| Held menu (long-press) | the held tile lifts off its page onto a plate (0.72 / 420, under-damped: the small overshoot is the tile coming off the page), the app behind blurs | 230 ms back to where it was held |
| Reduced motion | held menu: 140 ms fade, nothing moves | 110 ms |

The **held menu** shows the tile *exactly as it was drawn*: on the hold, the item's drawing is recorded once into a bitmap on the next frame. The menu goes under the tile by preference, over it when the tile is low on screen, and the tile climbs only when neither fits. It hangs off the tile's nearer edge.

### The player

- **Mini player ↔ full player**: one expansion fraction from 0 to 1, read only in draw and layout, drives the sheet, the cover's size, the mini player fading and the pages behind blurring (the radius rises to 120 px as it opens, in 2 px steps whose blur effects are cached).
- **Bars fold** as you scroll: the tab bar narrows into a circle the mini player's height, at its start edge, with the mini player docking beside it; a tap opens it back out.
- **Docked player on a tablet**: arrives with a fade and a 24 dp slide from the right (Decelerate). Growing to full screen, a clip edge slides over a player already laid out at full size (380 ms Emphasized) while the pages beneath sink to 97% and dim by 25%.

### Brand moments

- **Splash**: the M's two peaks rise from the baseline one after the other, like a level meter (each scaleY 0 → 1 over 560 ms with an overshooting curve `(0.3, 1.45, 0.55, 1)`, the second 150 ms after the first), then a band of light sweeps across once both stand (480 ms). Total 1070 ms, run by the system off the app's main thread so it stays smooth while the app starts.
- **Launch iris**: the black splash then opens from the M outward on a soft round edge (140 dp feather) over 700 ms, while the M grows 25% and fades, and the app shows through.
- **Pull to refresh** is the M again: the peaks stretch up as you pull with a light sweeping across, rise and fall in turn like a level meter while refreshing, and spring back with one last gleam.

### Loading

- **Skeletons** are laid out to the same metrics as the real rows and cards (shared width functions), so nothing jumps when data lands. A highlight band half the block's width sweeps across in 1400 ms, linear, travelling from fully off one edge to fully off the other, which leaves a beat of flat grey between passes. Text placeholders use ragged widths (68%, 46%, 58% …) so a run of rows reads as text, not a barcode.
- A **nothing playing** placeholder waits 1.5 s before showing, so a quick skip or a slow load never flashes it.

## Implementation patterns (Compose)

```kotlin
// 1. Take every spec from the tokens, with the reduced-motion cut built in.
val bg by animateColorAsState(target, MeloMotion.fast(), label = "chip")

// 2. Read animated values in the draw phase, so a frame of motion is a redraw, not a recomposition.
Modifier.graphicsLayer { val s = scale.value; scaleX = s; scaleY = s }
Modifier.drawBehind { if (pulse.value < 1f) drawCircle(...) }

// 3. Drive press motion from interactions, so the push-in completes on a quick tap.
LaunchedEffect(source) {
    source.interactions.collect { i ->
        when (i) {
            is PressInteraction.Press -> pushIn = launch { scale.animateTo(0.66f, tween(170)) }
            is PressInteraction.Release, is PressInteraction.Cancel -> launch {
                pushIn?.join(); scale.animateTo(1f, spring(dampingRatio = 0.3f))
            }
        }
    }
}

// 4. Animate a whole palette with one value, not one animation per colour.
val t = remember { Animatable(1f) }
LaunchedEffect(target) { from = current; t.snapTo(0f); t.animateTo(1f, spring(stiffness = Spring.StiffnessMediumLow)) }
val scheme by remember { derivedStateOf { lerpColorScheme(from, target, t.value) } }
```

## Haptics

Haptics name **what a touch meant**, not what it should feel like. A screen calls `haptics.play(Haptic.Select)`; the shape of the buzz is the haptics module's business.

| Haptic | Meaning | Rhythm |
|---|---|---|
| Tick | Something repeating under a finger: a drag crossing a tab, a slider step | The lightest single beat (anything firmer becomes a rattle when it fires ten times) |
| Tap | A plain button press with no state behind it: More, Download, Menu | Single beat |
| Select | A discrete choice landing: a tab, a filter chip, the end of a scrub | Single firm beat |
| ToggleOn | Switching something on | A light lead-in *rising* into a firm beat |
| ToggleOff | Switching it off | The same pair mirrored, so it falls away |
| SkipNext | Forward through the queue | An accelerating triplet |
| SkipPrevious | Backward | The triplet reversed (the pair is legible because they mirror) |
| Resume | Playback starting | Swells into the beat that lands |
| Pause | Playback stopping | Lands first, then releases |
| Expand | Something growing to fill the screen (mini player opening) | |
| Slam | Something heavy landing | A full-strength beat with a low one under it, like a thud |

Rules:

- **Brief**: the longest pattern is three beats under 65 ms. A haptic that outlasts the finger stops reading as a response and starts reading as the phone ringing.
- **Only short primitives** (click, tick, low tick). The platform's rises, falls and thuds run 80 to 500 ms: too long.
- **Best available, degrade gracefully**: composed primitives (API 30+), then a waveform with amplitudes, then a plain on/off waveform (where a three-beat pattern drops to its two outer beats so it stays under ≈ 80 ms).
- **Respect both switches**: the system's touch feedback setting and the app's own Haptics setting.
- **Compose's own feedback types are mapped** to these rhythms, so every control asking for a platform type gets the richer pattern.
