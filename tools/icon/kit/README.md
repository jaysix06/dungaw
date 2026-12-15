# Dungaw logo kit

![Dungaw logo board](dungaw-logo-board.png)

**The idea:** a window, faceted and warm, with honey light in a slate frame. *Dungaw* is Tagalog for looking out of a window, which is what a browser is for, so the mark is the window you look out of. The arch is cut into flat facets so it stays crisp, and every edge is rounded so it stays soft.

## Files

| Folder | What's in it |
|---|---|
| `svg/` | The masters. `dungaw-icon.svg` (app icon), `dungaw-icon-small.svg` (16–24 px cut), `dungaw-icon-flat.svg` (two flat colours), `dungaw-mark*.svg` (the window alone in honey, black or white), `dungaw-wordmark-*.svg`, and the horizontal and stacked lockups, each with a `-reversed` version for dark grounds. |
| `png/` | The app icon at 16–1024 px, the mark and the flat icon at 512 px, every lockup and wordmark at 2×, and a preview of the Android icon. |
| `web/` | `favicon.ico` (16, 32, 48), `favicon.svg`, `apple-touch-icon.png`, PNG and maskable icons, `site.webmanifest`, and `head.html` with the tags to paste into a page. |
| `dungaw-logo-board.png` | The presentation board. |

Where the icon ships:

- **Windows app and website:** `tools/icon/dungaw.svg` and `dungaw-small.svg` → `dotnet run tools/make-icon.cs` → `src/Dungaw/Assets/Dungaw.ico`, `Dungaw.png` and `site/assets/icon*.png`.
- **Android:** `res/drawable/ic_launcher_background.xml`, `ic_launcher_foreground.xml` and `ic_launcher_monochrome.xml`, used by the adaptive icon and by `WindowMark` in the app.

All of these are written by two scripts, so change the geometry or colours there and rebuild:

```
pip install fonttools uharfbuzz
python3 tools/icon/make-kit.py           # SVG masters, kit/svg, the Android drawables
node tools/icon/make-kit-renders.js      # kit/png, kit/web, the board (Playwright + Pillow)
dotnet run tools/make-icon.cs            # Dungaw.ico, Dungaw.png, site icons (on Windows)
```

## Colour

| Name | HEX | RGB | Use |
|---|---|---|---|
| Honey | `#F6CF6A` | 246 207 106 | Window, top of its gradient |
| Amber | `#E3A43E` | 227 164 62 | Window, foot of its gradient |
| Slate | `#304A5A` | 48 74 90 | Tile, top of its gradient |
| Deep slate | `#1A2A35` | 26 42 53 | Tile, foot; the wordmark on light grounds |
| Paper | `#F7F3EA` | 247 243 234 | Light ground |
| Flat honey | `#EDB654` | 237 182 84 | Window, where gradients can't print |
| Flat slate | `#24394A` | 36 57 74 | Tile, where gradients can't print |

Contrast: honey on slate is 6.2:1 to 6.8:1 across the gradients (6.5:1 flat), and deep slate on paper is 13.3:1, so both pass WCAG AA for text as well as graphics. For print, match the flat colours to a swatch book. These are screen values, and no CMYK or Pantone equivalents have been proofed.

## Type

The wordmark is **Inter Display SemiBold**, kerned and converted to outlines, so no file needs the font. Inter is under the SIL Open Font License, which allows logo use. Set the name with a capital D and the rest lower case: *Dungaw*.

## Using it

- **Clear space:** keep a margin of a quarter of the icon's width on every side, and the same between the icon and anything else in a lockup.
- **Minimum sizes:** the icon goes down to 16 px with the small cut (use it at 16–24 px; the regular icon from 32 px). The horizontal lockup goes down to 24 px tall, and the stacked one to 64 px tall.
- **Grounds:** the icon works on any ground. On light grounds use the ink lockup; on dark grounds and photos use the reversed one. Use the window alone (`dungaw-mark*.svg`) where a tile would be one shape too many, such as a header or a watermark.
- **One colour:** use the black or white mark, never the tile in one colour (its window would disappear).

Don't:

- Recolour the window or the tile outside this palette, or swap them (a slate window on a honey tile).
- Stretch, rotate, outline or add shadows or glows to the mark.
- Redraw the facets as a smooth arch, or drop the mullion or the transom above 24 px.
- Set the wordmark in another typeface, or rearrange the lockups.
- Put the icon on a busy photo without its tile.

## Notes

- **Trademark:** no clearance search has been done. Have one done before relying on the mark.
- The 2× PNGs are for screens; use the SVGs for print.
