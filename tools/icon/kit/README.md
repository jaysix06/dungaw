# Dungaw logo kit

![Dungaw logo board](dungaw-logo-board.png)

**The idea:** a faceted window, graphite on near-white, with the light falling across it from the top left. *Dungaw* is Tagalog for looking out of a window, which is what a browser is for, so the mark is the window you look out of. The arch is cut into flat facets so it stays crisp, and every edge is rounded so it stays soft.

## Files

| Folder | What's in it |
|---|---|
| `svg/` | The masters. `dungaw-icon.svg` (app icon), `dungaw-icon-small.svg` (16–24 px cut), `dungaw-icon-light.svg` (flipped, for light grounds), `dungaw-icon-flat.svg` (two flat colours), `dungaw-mark*.svg` (the window alone in graphite, black or white), `dungaw-wordmark-*.svg`, and the horizontal and stacked lockups, each with a `-reversed` version for dark grounds. |
| `png/` | The app icon at 16–1024 px, the mark, the flipped icon and the flat icon at 512 px, every lockup and wordmark at 2×, and a preview of the Android icon. |
| `web/` | `favicon.ico` (16, 32, 48), `favicon.svg`, `apple-touch-icon.png`, PNG and maskable icons, `site.webmanifest`, and `head.html` with the tags to paste into a page. |
| `dungaw-logo-board.png` | The presentation board. |

Where the icon ships:

- **Windows app and website:** `tools/icon/dungaw.svg`, `dungaw-small.svg` and `dungaw-light.svg` → `dotnet run tools/make-icon.cs` → `src/Dungaw/Assets/Dungaw.ico`, `Dungaw.png`, `Dungaw-light.png` (shown inside the window in light mode) and `site/assets/icon*.png`.
- **Android:** `res/drawable/ic_launcher_background.xml`, `ic_launcher_foreground.xml` and `ic_launcher_monochrome.xml`, used by the adaptive icon and by `WindowMark` in the app, which takes `mark_light_background.xml` and `mark_light_foreground.xml` in light mode.

The shapes come from a Canva drawing, `tools/icon/dungaw-canva.png`; its black and white became the greys below. All of these files are written by scripts, so change the geometry or colours there and rebuild:

```
python3 tools/icon/make-kit.py           # SVG masters, kit/svg, the Android drawables
node tools/icon/make-kit-renders.js      # kit/png, kit/web, the board (Playwright)
dotnet run tools/make-icon.cs            # Dungaw.ico, Dungaw.png, site icons (on Windows)
```

## Colour

| Name | HEX | RGB | Use |
|---|---|---|---|
| White | `#FFFFFF` | 255 255 255 | Tile, top left of its gradient |
| Mist | `#DADADE` | 218 218 222 | Tile, bottom right |
| Ash | `#5C5C60` | 92 92 96 | Window, top left of its gradient |
| Graphite | `#212124` | 33 33 36 | Window, bottom right; the wordmark on light grounds |
| Paper | `#F4F4F6` | 244 244 246 | Light ground |
| Flat graphite | `#39393C` | 57 57 60 | Window, where gradients can't print |
| Flat mist | `#EDEDEF` | 237 237 239 | Tile, where gradients can't print |

On light grounds the tile and the window swap colours.

Contrast: the window on its tile is 6.7:1 at the lit corner and 11.5:1 at the far one (9.8:1 flat), and graphite on paper is 14.6:1, so all pass WCAG AA for text as well as graphics. For print, match the flat colours to a swatch book. These are screen values, and no CMYK or Pantone equivalents have been proofed.

## Type

The wordmark is **Inter Display SemiBold**, kerned and converted to outlines, so no file needs the font. Inter is under the SIL Open Font License, which allows logo use. Set the name with a capital D and the rest lower case: *Dungaw*.

## Using it

- **Clear space:** keep a margin of a quarter of the icon's width on every side, and the same between the icon and anything else in a lockup.
- **Minimum sizes:** the icon goes down to 16 px with the small cut (use it at 16–24 px; the regular icon from 32 px). The horizontal lockup goes down to 24 px tall, and the stacked one to 64 px tall.
- **Grounds:** on dark grounds and photos use the icon and the reversed lockup. On light grounds use the flipped icon (`dungaw-icon-light.svg`) and the ink lockup, which carries it, since a near-white tile fades into a white page. Use the window alone (`dungaw-mark*.svg`) where a tile would be one shape too many, such as a header or a watermark.
- **One colour:** use the black or white mark, never the tile in one colour (its window would disappear).

Don't:

- Recolour the window or the tile outside this palette, or use the flipped icon on a dark ground.
- Stretch, rotate, outline or add shadows or glows to the mark.
- Redraw the facets as a smooth arch, or drop the mullion or the transom above 24 px.
- Set the wordmark in another typeface, or rearrange the lockups.
- Put the icon on a busy photo without its tile.

## Notes

- **Trademark:** no clearance search has been done. Have one done before relying on the mark.
- The 2× PNGs are for screens; use the SVGs for print.
