# Liquid glass, frost and solid

Melo's surfaces are one material in three styles the user picks in Settings › Appearance › App style. A component never draws its own background; it asks for **the material** and gets whichever style is active.

| Style | Look | Cost |
|---|---|---|
| **Liquid Glass** (default) | The page under it, saturated, blurred and bent at the edges by a lens, under a thin tinted fill, with a lit rim and a soft shadow | Highest |
| **Frost** | A heavy, even blur under a dense veil of the theme colour, a hairline, no rim light, no lens | Medium |
| **Solid** | An opaque fill and a hairline | None |

Capability fallbacks (automatic): blur needs `RenderEffect` (Android 12, API 31), so below that **every style draws as Solid**. The lens and the clear glass need AGSL runtime shaders (Android 13, API 33); below that Glass keeps its blur and fill and loses only the lens. Battery saver can switch off cross-window blur, which drops popups to their opaque slab.

## The anatomy of a glass surface

Drawn bottom to top:

1. **Shadow**: a soft drop shadow so the surface lifts off the page.
2. **Backdrop**: the recorded page under the surface's shape, run through effects in this order:
   1. **colour controls**: saturation (user setting, default 0.9, range 0 to 2);
   2. **blur**: user radius (default **10 dp**, max 32 dp);
   3. **lens** (API 33+): refraction height 24 dp, refraction amount 24 dp, with depth effect and **chromatic aberration** (the bent edge splits into seven colour samples from red to purple, as a real lens fringes).
3. **Fill**: the glass's tint layer (formula below).
4. **Highlight / rim**: a 0.5 dp line, white at 50%, *added* (Plus blend) so it brightens what is under it, angled at 45° so the top-left and bottom-right corners glow and the sides fade.
5. **Content**: ink in pure white or `#111111`. Never a tinted grey on glass.

The backdrop is sampled at **one third resolution** (`backdropScale = 0.33`, and the blur radius and lens sizes are scaled to match). The blur hides the upscale, and the cost drops to about a ninth.

### The fill formula

The fill is computed so a faint bar and a dense menu take on the same *amount* of colour:

```
theme       = dark ? #121212 : #FAFAFA
density     = (1 − transparency) / 0.4          // 1 at the 60% reference, 0 at 100%
fill        = theme at alpha 0.4 × density
fill       += tint at alpha 0.28 × density      // the glass tint, saturation scaled by (saturation / 1.5)
fill       += black at alpha darkness × 0.85 × density   // dark theme only
if carriesText: fill = fill over (theme at 55% dark / 65% light)   // a floor, so labels stay legible
```

Defaults: **transparency 0.9, blur 10 dp, saturation 0.9, darkness 0.3, tint = the playing song**. Tint choices: Playing song, White, Black, Blue `#3D7BFF`, Purple `#9B5CFF`, Pink `#FF4F9A`, Orange `#FF8A3D`, Green `#34C77B`.

`carriesText` is the important switch: anything that text is read straight off (menus, sheets, popup cards) gets the floor; bars carrying only icons don't.

`underlay`: a menu over a scrim samples the page *under* the scrim, so the scrim colour is laid into its fill too. The menu then reads as the dimmed page seen through glass, not a clear hole cut in the dimming.

### Frost and Solid values

- **Frost**: blur 24 dp (at one third resolution), fill = surface colour at 65% (dark) / 60% (light), 0.5 dp edge in white 10% (dark) or black 8% (light).
- **Solid**: `surfaceContainer` (or `#1C1C1E` / `#F2F2F7` where the ground is known), same 0.5 dp edge, clipped to the shape so press shading stays inside.
- **Control film** (switch tracks, slider tracks, page buttons) in each style: Glass = see-through tint + sheen + light rim + milky thumb; Frost = tint on a matte veil (black 32% / white 62%) + hairline, no sheen; Solid = tint on an opaque ground (`#2C2C2E` / `#E9E9EE`) + hairline + white thumb.

### The fixed glass colours

| Name | Value | Use |
|---|---|---|
| Edge | white 10% (dark) / black 8% (light), 0.5 dp | Any surface's hairline |
| Sheen | white 22% → 4% at 35% → transparent, top to bottom | Light along a surface's top edge |
| Indicator | white 14% / black 8% | The selected pill under an item on glass |
| Menu scrim | black 32% / white 45% | The dim behind a menu or alert |
| Ink | white / `#111111` | Text and glyphs on glass |

## How the backdrop works (the architecture)

Real glass needs to see what is behind it. Compose cannot read pixels under a view, so Melo **records** them:

1. At the app root, the pages (with the window colour painted under them) are drawn into a graphics layer: the **app backdrop**. A second recording of the *whole screen* (pages, bars and player) is the **screen backdrop**.
2. Bars floating over the pages (tab bar, mini player, top controls) draw the app backdrop through their shape and effects.
3. Menus and sheets open in windows of their own, so they sample the **screen backdrop**. A menu opened from Now Playing then has the player under its glass, not the pages the player covers.
4. **Nothing inside the recorded layer samples it.** A surface cannot blur the layer it is drawn into, so inside the pages `LocalAppBackdrop` is set to null and page-level controls use **light glass**: the glass fill, highlight and hairline with no blur or lens.
5. A surface can **export** itself as a backdrop: the tab bar records its own glass so the selection pill above it can refract the bar.
6. Recording pauses on WebView pages (sign-in): recorded, the WebView's surface draws twice and blinks.
7. The colour wash is drawn inside the recorded layer, so every glass bar picks up its colour by sampling ([colour inheritance](color-inheritance.md#route-3-glass-samples-the-canvas)).

Melo vendors Kyant0's `backdrop` library (v2.0.0) as source, with one addition: the `backdropScale` resolution parameter.

## Which material for which layer

| Layer | Use | Why |
|---|---|---|
| Chrome floating over the pages (tab bar, mini player, top-bar capsule) | `meloGlass(shape)` / `meloBarMaterial` | It can sample the recorded pages |
| A control lying on a page (Home chips, round page buttons, tonal buttons) | `meloPageGlass` → light glass inside pages | Nothing inside the pages can sample them |
| Popups: menu, alert, sheet, popup card | `meloPopupPanel` / `meloGlass(carriesText = true, underlay = scrim)` over the screen backdrop | Text is read off it |
| Chrome over artwork (player buttons and dock) | **clear liquid glass** | The cover's colour should come through whole |
| Detail-page header buttons over a cover | **header glass** film | A cheaper film that follows the chrome tone |
| A chosen chip on glass | `glassAccentFill(shape, fill)` | Colour laid on as *more glass*, not paint |
| Content (rows, cards) | No glass. Flat, or the veil over the wash | Glass is for chrome; content stays calm |

## Popups

A popup panel picks the richest option available:

1. **Over the recorded screen** (Glass or Frost, API 31+): the app's own material with `carriesText` and the scrim as underlay, so Liquid Glass bends and blurs the page under every menu.
2. **Frosted without a recording**: the window behind blurred by the system's cross-window blur (menus 14 dp, alerts 18 dp, a held item's menu further), under a translucent slab (`#1C1C1E` at 72% dark / `#F6F6F7` at 78% light) with a faint sheen (white 7% to 0 at 40%).
3. **Opaque slab** (Solid, old Android, blur switched off): the slab at full opacity with a 24 dp shadow at 30% black. (A shadow would show through a frosted slab, so only the opaque one casts one.)

The menu's own colours are tuned for a panel floating over pages, not borrowed from page roles: dark fill `#1C1C1E`, rim white 10%, label white, secondary label white 70%, separator white 10%, pressed wash white 10%; light fill `#F6F6F7`, rim black 6%, label `#1A1A1A`, secondary 55%, separator black 9%, pressed black 7%.

The popup draws its own scrim and drops the system's dim; the window blur is scaled by the open progress so it comes and goes with the panel.

## Clear liquid glass (the player's buttons)

Over the player's artwork the buttons are almost clear: an AGSL port of the css-liquid-glass look, whose refraction profile was measured from Apple's controls. Per pixel, from the shape's signed distance (`depth` in from the edge, `R` = corner radius):

1. **Refraction**: the centre samples 1:1. From 61% of the way out, sampling steps inward smoothly to about 0.49 R, then a steep lip near the rim pulls content from deep inside out to the edge, softly capped. On a long pill the straight run tilts a little too (20%), so its long edges bend.
2. **Fold band**: the outer 39% of the radius is brightened × 1.08 and saturated × 1.3.
3. **Edge light**: a thin ring (≈ 0.9 units wide, fading over ≈ 2.6) lit at the "caps" (top right and bottom left, `glint = ½ + ½·cos 2(θ − 45°)`) and darker elsewhere. The lit part is exposed and saturated (×3.1 sat on light ground, ×2.0 on dark); the unlit part less so. A specular wash is added on the lit caps (13% light ground, 38% dark).
4. **Caustic** (light ground only): a soft ring of the outline shrunk to 86% and dropped 12 units, strongest top-right and bottom-left, like light bundled under a lens.
5. **Shadow**: radius 17 dp, offset 14 dp down, colour `#13252F`, about 21% on light ground and none on dark.

Settings: blur under it 10 dp in Glass (so the middle stays nearly 1:1) and 20 dp in Frost (cover reads as colour only), **full resolution** (`backdropScale = 1`: there is next to no blur to hide an upscale, and the rim light is a pixel or two wide). Everything is measured against a 60 dp reference pill, scaled 0.6 to 1.4, so a tall panel doesn't get a thumb-thick rim.

Because the rim brightens and saturates whatever is under it, **a button's edge takes the colour of the cover beneath it**: inheritance for free.

Without AGSL, or without the recorded backdrop, the same buttons use a frosted fill with a sheen along the top and a hairline rim.

## The lifted selection pill (tab bar and segmented control)

The selected tab sits on a flat pill. When the selection changes, the pill **lifts off the bar as a lens**, travels, and **lands flat**. Its physics (ported from liquid_glass_easy):

| Part | Spring | Effect |
|---|---|---|
| Travel | stiffness 280, damping 31.4 | Carries the pill to the new tab; retargets mid-flight keeping velocity |
| Lift (width) | stiffness 250, damping 19 (ratio ≈ 0.6) | Inflates past the bar and overshoots |
| Lift (height) | stiffness 250, damping 22.1 (ratio ≈ 0.7) | Width overshoots a shade further than height |
| Material | stiffness 1000, damping 63.3 (critically damped) | The glass is on almost as soon as it's touched |

The sequence:

1. A tap lifts the pill at once; it stays lifted for the whole journey.
2. While travelling, its drawn position is sampled every frame and differentiated twice. Acceleration becomes **squash and stretch** (width × (1 + d), height × (1 − d), d capped at ±12% so it stays inside the bar): it stretches wide and flat as it launches, squashes narrow and tall as it brakes, and is undeformed at constant speed.
3. At 92% of the way there the lift is released: it deflates where it stands, dipping slightly under rest size and coming back.
4. The glass sheds in order: **rim and shadow first** (gone by 55% of the landing), refraction after.
5. When nothing glass is left, the pill is pixel-for-pixel the flat pill, so the swap needs no crossfade.

A finger can pick the pill up and drag it; it ticks a haptic at each tab and settles on the tab it is let go over. With reduced motion it simply appears on the new tab.

The **segmented control** uses the same physics for its thumb. In Glass the lifted thumb is a bead of clear glass that magnifies the labels under it by 14% (lens 8 dp / 10 dp). Each label is drawn twice, once in the theme colour and once in black 87%, masked by how much of the white thumb covers it, so the label's colour change under the moving thumb is a redraw, not an animation.

## Light glass recipe (for a control inside a page)

```kotlin
// Glass style: the glass's own fill, light and hairline. No blur, no lens.
Modifier
    .clip(shape)
    .background(meloGlassFill(dark, carriesText), shape)   // the fill formula above
    .then(HighlightElement(shape, Highlight.Default))      // 0.5 dp rim, 45°, Plus blend
    .border(0.5.dp, Color.White.copy(alpha = 0.10f), shape)
// Frost: clip + frostFill + 0.5 dp edge.   Solid: clip + surfaceContainer + 0.5 dp edge.
```

## Porting to the web

The same layers map to CSS:

```css
.glass {
  background: rgb(18 18 18 / 0.10);           /* fill: 0.4 × density at transparency 0.9 */
  backdrop-filter: saturate(0.9) blur(10px);  /* colour controls, then blur */
  border: 0.5px solid rgb(255 255 255 / 0.10);
  box-shadow: inset 0 0.5px 0 rgb(255 255 255 / 0.5), 0 8px 24px rgb(0 0 0 / 0.18);
}
.glass::before {                               /* sheen */
  content: ""; position: absolute; inset: 0; border-radius: inherit;
  background: linear-gradient(rgb(255 255 255 / 0.22), rgb(255 255 255 / 0.04) 35%, transparent);
  pointer-events: none;
}
```

The lens has no CSS equivalent; an SVG `feDisplacementMap` filter applied through `backdrop-filter: url(#lens)` approximates it in Chromium. Keep the fallback ladder: test `CSS.supports('backdrop-filter', 'blur(1px)')` and draw Solid when it fails, and offer a Solid style for low-end devices.
