---
name: melo-ui
description: A premium monochrome, glassy UI system for any kind of app, distilled from the open-source Melo music player. Use when designing, building, reviewing or explaining an app interface - screens and components, button and label placement, UI copy, liquid glass or frosted surfaces, colour taken from images or the canvas, transitions and haptics, UI performance, or app icon and brand art.
---

# Melo UI

A UI system for any kind of app, taken from Melo, an Android music player whose interface stays **neutral and monochrome** so the music artwork carries the colour. Everything here was read out of its source code (Kotlin, Jetpack Compose), not guessed from screenshots; numbers are the shipped values.

The idea in one line: **the chrome is quiet glass and grey type; the canvas behind it (in Melo the cover and the colour wash, in your app whatever image or colour the content carries) supplies the colour, and every component inherits that colour through the theme instead of choosing its own.**

This file is the one entry point. It routes each request to the reference guides it needs, so only those get opened, and it says how to translate Melo's music-specific parts for any other app.

## Step 1: Route the request

Match the request against **every** row below and open **every** guide a matching row names (a request often matches two or three rows). The principles and glossary further down apply to every route; read them whatever matches.

| The request is about… | Open |
|---|---|
| A whole screen, page or feature ("build a settings page", "design a player") | [foundations](references/foundations.md), [components](references/components.md), [layout and flows](references/layout-and-flows.md), [copy voice](references/copy-voice.md), then follow Step 2's build route, which opens the rest as its steps need them |
| One component: button, chip, row, card, list, sheet, menu, alert, switch, slider, search field, tab bar, mini player, player, queue | [components](references/components.md), [foundations](references/foundations.md) |
| Where things go: button and label placement, page order, navigation, user flows, onboarding, empty and loading states, tablet or responsive layout | [layout and flows](references/layout-and-flows.md) |
| Words: button labels, titles, settings text, errors, confirmations, empty states, toasts, onboarding copy, translations | [copy voice](references/copy-voice.md) |
| Glass: liquid glass, frosted or translucent surfaces, blur, refraction, the rim light, glass in CSS or another toolkit | [liquid glass](references/liquid-glass.md), [performance](references/performance.md) |
| Colour: colour from artwork or images, components following the canvas's colour group, accent or tint, gradients, themes, dark and light, contrast | [colour inheritance](references/color-inheritance.md), [foundations](references/foundations.md) (colour roles) |
| Motion: transitions, animation timing, springs, press feedback, the splash, haptics or vibration | [motion and haptics](references/motion-and-haptics.md) |
| Speed: jank, dropped frames, battery, recomposition, the cost of blur or live colour | [performance](references/performance.md) |
| Art: app icon, logo or mark, splash art, brand colours, store or README screenshots, colour pairs for tiles | [icon and art](references/icon-and-art.md) |
| Reviewing or critiquing an existing UI or a screenshot | The guides for whatever the UI contains, by the rows above, then Step 2's review route |
| Learning or explaining how Melo's UI works, with no build in mind | Step 2's learning route |

When the request names no topic ("make it feel like Melo"), take the whole-screen row.

Begin the answer with one line naming the guides you opened, so the reader sees what was applied.

**Other toolkits.** The guides name Compose APIs. For web, SwiftUI, Flutter or anything else, carry over the tokens, rules and numbers and translate the API; [liquid glass](references/liquid-glass.md#porting-to-the-web) has a CSS port.

## Using it for any app

The guides describe a music player because that is where the system was found, but the system itself is general. Every route above applies to any kind of app once the music names are translated. Do this whenever the app being built is not a music player:

1. **Copy patterns, not features.** Take a component because the app has the job it does, never because Melo has it. A shopping app gets an action row and an "up next" list; it gets no lyrics strip, shuffle or equaliser.
2. **Keep the numbers, rename the parts.** Tokens, timings, materials and placement rules carry over unchanged; only the component's name and contents change.
3. **Rewrite the example copy in the app's own domain, using the same formulas.** "Remove all downloads?" becomes "Delete 3 projects?"; "Couldn’t translate these lyrics. Check your connection and try again." becomes "Couldn’t sync your notes. Check your connection and try again."
4. **Find the canvas.** Whatever image the app's content carries plays the cover's part. If the content has no images, see [an app with no images](references/color-inheritance.md#an-app-with-no-images).

### Translating Melo's parts

| In Melo | In any app | For example |
|---|---|---|
| Album cover, artist photo (the **canvas**) | The item's hero image | Product photo, recipe photo, article header, profile picture, property photo |
| Album, playlist or artist page | Any item's detail page, wearing the colour of its image | Product, recipe, contact, project, listing |
| Play row: Shuffle · Search · **Play** · ★ | The page's action row: one filled primary action keeping half the row, quieter glass actions beside it | **Buy** with Save and Share; **Start** with Preview; **Book** with Message |
| Song row | Any list row: image leading, title and subtitle, state and ⋯ trailing | An email, a file, an order, a contact |
| Shelf and Speed Dial | A home of horizontal shelves and a quick-access grid | Recent documents, favourite places, continue watching |
| Now playing (the **now-playing tint**, the **colour wash**) | The one thing that is *active right now*, and its colour washed behind every page | The order out for delivery, the running workout, the open project |
| Mini player above the tab bar | A persistent bar for that one live thing, shown only while something is live | A timer, a call, an upload, a delivery, navigation |
| Full player | The focus view of the live thing, opened from its bar | Full-screen timer, call screen, turn-by-turn view |
| Transport: previous · **play/pause** · next | The live thing's main controls in fixed positions, the main one large and round | Pause and resume a workout, end a call, skip a step |
| Toggle dock: shuffle, repeat, like | A capsule of two to four on/off settings for the live thing | Mute, speaker, video; auto-advance, favourite |
| Lyric strip | A one-line live detail that opens the full view | The next step, a live score, the arrival time |
| Queue | Any ordered "up next" list the user can reorder and swipe away, with Undo | A cart, a task list, an itinerary, a reading list |
| Like heart | Favourite or save | Wishlist, star, bookmark |
| Quality badge, file caption ("FLAC · 44.1 kHz · 1626 kbps") | A small factual badge or metadata line joined by middle dots | "Pro", "Verified"; "PDF · 2.4 MB · 12 pages" |
| The five stable tabs | The app's three to five top destinations, in a fixed order | Home, Search, Orders, Account |
| Settings for crossfade, equaliser, lyrics | The app's own settings, built from the same row kinds (switch, choice, slider, action, destructive) | Notifications, privacy, units, sync |

The rule that holds in every app, music or not: **glass belongs to the chrome and the popups; the page's own content sits flat on the page or on a veiled card.** Dense content (tables, dashboards, long reading) therefore stays as legible as Melo's lists.

## The principles

1. **The content is the colour** (in Melo, the music). Interface surfaces use a grey ladder (black page, then `#1C1C1E`, `#2C2C2E`, `#3A3A3C`). Images always keep their original colours. Colour reaches the chrome only by being *read off the content's image*, or, with no image, from the one colour the app or the user chose.
2. **Colour flows down; it is never picked per component.** A page lays its palette over the whole theme, and every row, button and divider on it inherits.
3. **Every surface is one of three materials:** Liquid Glass (default), Frost or Solid. The user chooses which. Each component asks for "the material" and gets whichever style is active, with an automatic fallback to Solid on old devices.
4. **One timing system.** Three durations (150 / 220 / 320 ms), one easing curve, three springs. Anything a finger moves uses a spring. Android's *Remove animations* turns every animation into a cut.
5. **Named once.** Every size, gap, corner, colour job and duration is a token. A screen never writes its own `dp` or hex.
6. **Plain words.** Sentence case, the verb first, the consequence stated, one spelling throughout (Melo's newer copy is British), real typographic marks (’ … › ·).
7. **More, not bigger.** Wide windows get more columns and panes. Covers, type and touch targets keep their phone size, and text stays inside a readable width.
8. **Respond to everything, briefly.** Every press gets a visual answer (a dent, a wash, a bounce) and a short haptic rhythm. No haptic lasts longer than 65 ms.

## Glossary (the words this skill thinks in)

| Term | Meaning |
|---|---|
| **Canvas** | Whatever sits behind the chrome and gives it colour: the colour wash, an album cover, a page palette, the player's blurred cover. |
| **Seed** | The one colour read off a cover (HCT colour space, scored for population and colourfulness). Palettes are built from it. |
| **Accent / tint** | The cover's single most colourful swatch, made legible on the theme background. The *now-playing tint* is the playing song's accent. |
| **Colour wash** (colour background) | Three slow, soft colour blobs drawn behind every page in the playing song's accent. |
| **Veil** | The translucent fill a card takes over the wash (black or white at 35%), so the colour shows through. |
| **Material** | The user's surface style: **Glass**, **Frost** or **Solid**. |
| **Backdrop** | The pages, recorded into one graphics layer so glass above them can blur and bend them. |
| **Lens** | The refraction at a glass edge: content near the rim is pulled outward, like the thick edge of real glass. |
| **Rim / highlight** | The 0.5 dp light along a glass edge, brightest at the 45° corners. |
| **Sheen** | A white vertical gradient across the top third of a surface (22% fading to 0). |
| **Film** | The thin frosted fill a control is drawn in (switch track, slider, header buttons). |
| **Ink** | The text and glyph colour on a surface. On glass it is pure white or `#111111`, never a tinted grey. |
| **Chrome** | Bars, buttons and headers around the content, as opposed to the content itself. |
| **Hairline** | A 0.5 dp line: dividers, surface edges, artwork outlines. |
| **Gutter** | The 16 dp left and right inset that every page's content and every floating bar share. |
| **Press wash / dent / bounce / pulse** | The four press responses: a rounded fill that bleeds past an item; a button sinking with its light turning over; a glyph squashing then overshooting; a glow swelling out from a button. |
| **Lift / landing** | The selection pill's motion: it rises off the bar as a lens while travelling and comes down flat where it lands. |
| **Cut** | What an animation becomes when Remove animations is on: an instant change (or a ~90 ms fade). |
| **Settle / warm into** | A palette starts in the theme's greys and eases into the cover's colours once they are read. |
| **Grey stays grey** | A grey cover must give a grey page. Never raise the saturation of a neutral colour (HSL grey has hue 0, so boosting it invents red). |

## Step 2: Do the work

Take the route that fits the request.

### Build route

For anything being made. Work through these in order; a step is done when its check holds. Open a guide when its step needs it, if Step 1 hasn't already.

1. **Name the layer.** Decide which of these the thing is: *content on a page* (rows, cards), *a control on a page* (chips, page buttons), *chrome floating over the pages* (tab bar, mini player, top bar), *a popup* (menu, alert, sheet) or *chrome over artwork* (player buttons, detail-page header). Done when you can name one layer.
2. **Pick its material** from the layer, using the table in [liquid glass](references/liquid-glass.md#which-material-for-which-layer). Done when the component asks for the material and never hard-codes a fill.
3. **Take colours from roles**, not hex: `label`, `secondaryLabel`, `separator`, `controlFill`, `pressedFill`, `primary` and so on ([foundations](references/foundations.md#colour-roles)). If the component lives on an artwork page, check that it inherits through the tinted theme ([colour inheritance](references/color-inheritance.md)). Done when the only literal colours are the fixed semantic ones (destructive red, switch green, like red).
4. **Take sizes from tokens:** gutter, gaps, corner for its size, a 48 dp touch target ([foundations](references/foundations.md)). Done when no ad hoc `dp` remains.
5. **Place it** by the placement rules in [components](references/components.md) and [layout and flows](references/layout-and-flows.md). Done when the primary action is the single filled thing, actions sit at the trailing end, and the flow has a clear way back.
6. **Write its words** by [copy voice](references/copy-voice.md). Done when every label is sentence case, verb-first, and any error or confirmation states what happened and what to do next.
7. **Give it motion and haptics** from the token tables ([motion and haptics](references/motion-and-haptics.md)). Done when every press has a response, every animation has a reduced-motion cut, and anything moved by a finger uses a spring.
8. **Check performance** against [performance](references/performance.md). Done when animated values are read in the draw or layout phase and no glass samples the layer it is drawn into.
9. **Run the fallback matrix.** Done when the component looks right in all of these: Glass, Frost and Solid; dark and light; colour wash on and off; an artwork page with a dark cover, a bright cover and a grey cover; Remove animations on; a 34-character label in German; a tablet-width window.

A request that only touches one topic (just the copy, just the motion) runs only the steps for that topic.

### Review route

Hold the UI against the eight principles and against every rule in the guides Step 1 opened. Report each finding with the rule it breaks, the guide it comes from, and the fix; most severe first (broken flow or unreadable text before spacing nits). Done when every element on the screen has been checked against the opened guides, and the fallback matrix from build step 9 has been run in your head or on the device.

### Learning route

Teach in this order, in plain words, using the glossary's terms: [foundations](references/foundations.md), [components](references/components.md), [layout and flows](references/layout-and-flows.md), [copy voice](references/copy-voice.md); then the three deep dives, [colour inheritance](references/color-inheritance.md), [liquid glass](references/liquid-glass.md) and [motion and haptics](references/motion-and-haptics.md); finish with [performance](references/performance.md) and [icon and art](references/icon-and-art.md). A question about one topic gets that topic's guide, not the whole tour.

## Where Melo lives in its code

For anyone opening the repository (github.com/aarush-io/melo): tokens in `app/.../ui/theme/` (`MeloLayout`, `MeloMotion`, `MeloColors`, `ArtworkPalette`, `Type`), glass in `app/.../ui/glass/` (vendored Kyant0/backdrop plus `MeloGlass.kt`), shared pieces in `sharedUi/`, components in `app/.../presentation/components/`, the written design notes in `design/MELO.md` and `design/TABLET.md`. Where the design notes and the code disagree (the notes list older type sizes), the code is right and this skill follows the code.

Melo is GPL-3.0. Learning its patterns and numbers is free; copying its source into your project brings the GPL with it. Its M mark and name are its own: build your own mark with the same principles ([icon and art](references/icon-and-art.md)).
