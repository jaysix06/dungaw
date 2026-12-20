# Foundations: tokens

Every measurement, colour job and type role in Melo is named once. A screen takes its values from here, so a row, a card or a heading lines up with every other one in the app, and changing a token moves all of them together.

The greys follow the iOS system ladder (the one Apple Music is drawn in). The type follows the iOS text styles. The structure (roles, tokens, springs) is Material 3 / Compose.

## Spacing

A 4 dp ladder. Every gap is one of these.

| Token | Value | Used for |
|---|---|---|
| Space1 | 4 | Tiny nudges, space between a title and its note |
| Space2 | 8 | Gap between items in a shelf or grid (`ItemGap`), section header to content (`HeaderGap`), icon to label |
| Space3 | 12 | Artwork to text in a row (`RowArtGap`), between a settings icon and its title |
| Space4 | 16 | **Page gutter** and **bar gutter** (left and right inset of all content and floating bars) |
| Space5 | 20 | Alert content side padding |
| Space6 | 24 | |
| Space8 | 32 | Gap above a section header, between one shelf and the next (`SectionGap`) |
| Space12 | 48 | |

Rules:

- **The gutter is shared.** Floating bars (tab bar, mini player, top-bar controls) sit at the same 16 dp inset as the page content, so their edges line up with the content scrolling under them.
- A divider under a row with artwork starts at the text, clear of the art: `gutter + 56 + 12`.
- A numbered row's number column is 24 dp, with a gutter on either side so the number has equal space each way.

## Corners: the larger the surface, the rounder

| Token | dp | Surface |
|---|---|---|
| CornerTiny | 4 | Skeleton text lines |
| CornerSmall | 6 | Small artwork |
| CornerArtwork | 8 | Covers in rows and cards. Artwork stays "sharp-ish". |
| CornerControl | 10 | Small controls |
| CornerCard | 12 | Cards, discovery tiles, list rows |
| CornerRow | 14 | Press wash of a row |
| CornerTile | 16 | Press wash of a card, tiles |
| CornerGroup | 18 | Hero cards |
| CornerPanel | 20 | Panels, outer corner of grouped lists |
| CornerDock | 22 | The tab-bar dock |
| CornerPopup | 24 | Popup cards |
| CornerMenu | 26 | Menus |
| CornerSheet | 28 | Bottom sheets (top corners), alerts |
| Pill | 50% | Buttons, chips, search pills, selection pill |
| Circle | | Artists, round icon buttons, play/pause |

Grouped (segmented) lists: each row is its own surface. The group's outer corners are 20 dp, the corners between rows 4 dp, with a 2 dp gap between rows and 12 dp between groups. A group of one row is round all round.

## Sizes

| Token | dp | Notes |
|---|---|---|
| ControlSize | 48 | **Minimum touch target, always**, whatever the glyph inside |
| ControlVisual | 40 | The visible circle of an icon button inside its 48 dp target |
| ButtonLarge | 56 | Large pill button height |
| ButtonMedium | 48 | Medium pill button height |
| Chip pill | 34 | Drawn small, but still takes 48 dp of touch |
| Search field | 46 | 11 dp corners (rounded rectangle), or a pill among round glass controls |
| ArtTiny / ArtCompact / ArtList / ArtHero | 40 / 48 / 56 / 64 | Artwork sizes |
| RowMinHeight | 72 | A song row: 56 artwork plus 8 above and below |
| Settings row | 52 min | Icon slot 30 dp so every row's text starts on one line |
| ShelfCardWidth | 150 | A phone shows two whole cards and the edge of a third: the row says "I scroll" without showing half a card |
| GridCardMinWidth | 140 | Library grid fits as many as this allows |
| Hero card | 70% of row, max 320 | Ratio 0.92 (a touch taller than wide) so the next one peeks in |
| Track column | 88% of row, max 400 | Sideways pages of song rows |
| Icons | 16 / 20 / 24 / 32 | Small / medium / default / large |
| Hairline | 0.5 | Dividers and surface edges. The artwork outline is 1 dp. |
| Sheet grabber | 36 × 5 | Pill, 8 dp above, 12 dp below |

Readable widths (content is centred and capped; the leftover space becomes margin or a second pane):

| Content | Max width |
|---|---|
| Floating bars (tab bar, mini player) | 440 |
| Detail page play row | 600 |
| Lyrics | 640 |
| Settings page | 720 |
| Menu | 220 to 280 |
| Alert | 320 |

## Typography

Typeface: **SF Pro Display**, bundled (regular, medium, semibold, bold, heavy), so there is no network font request. (SF Pro is Apple's font; for your own app choose a family whose licence allows bundling, such as Inter, and keep the same five weights.) The identity font **Doto** (a rounded dot-matrix face) is used for the wordmark only. Font padding is switched off, so text boxes are exactly their line height.

The rule: **big text is bold and drawn slightly tight; small text sits at neutral spacing so it stays readable.** Each role has one job, so a page title, a section header or a row title is the same size on every screen.

| Role | Size / line (sp) | Weight | Tracking | Job |
|---|---|---|---|---|
| displayLarge | 38 / 44 | Bold | −0.6 | Rare hero numbers |
| headlineLarge | 34 / 41 | Bold | −0.4 | **The large page title**: Home, Library, Search |
| headlineMedium | 28 / 34 | Bold | −0.3 | A page or sheet title when it isn't the large one ("Next up") |
| headlineSmall | 22 / 28 | Bold | −0.25 | **Section header** ("Recently played") |
| titleLarge | 20 / 25 | Bold | −0.2 | A heading inside a section or card |
| titleMedium | 17 / 22 | SemiBold | −0.2 | A row's or card's title, the Play label |
| titleSmall | 15 / 20 | SemiBold | −0.1 | Emphasised small text |
| labelLarge | 15 / 20 | SemiBold | −0.1 | **Button labels**, chip labels |
| bodyLarge | 16 / 22 | Regular | −0.1 | Running text, list-row title, settings-row title |
| bodyMedium | 14 / 19 | Regular | 0 | A row's second line, values at a row's end |
| bodySmall | 12 / 16 | Regular | 0 | Settings-row notes, footnotes, captions |
| labelMedium | 13 / 18 | Medium | 0 | Settings section headers (UPPERCASE, +0.6 tracking) |
| labelSmall | 11 / 13 | SemiBold | +0.1 | Badges |

Off-scale sizes, each matching a role where one exists: Badge 11, Caption 12, Label 13, Body 14, Emphasis 15, BodyLarge 16, Title 17, Heading 20, LyricLine 30, Display 34.

Rules: no stretched text, no all-caps body copy (all caps only for the small settings section headers), no remote fonts.

## Colour roles

Melo keeps the whole interface monochrome. Every Material role is set explicitly so Material's default lavender never leaks into a sheet. **The primary role is the accent; it is white in dark mode and near-black in light mode**, and on artwork pages it is replaced by the cover's accent.

### The grey ladder

| Role | Dark | Light | Meaning |
|---|---|---|---|
| background | `#000000` | `#EDEDED` | The page. Light is a soft grey so cards and sheets stand off it. |
| surface | `#0D0D0F` | `#F7F7F9` | Base surface |
| surfaceVariant / surfaceContainer | `#1C1C1E` | `#F2F2F7` | One step up: grouped rows, sheets in dark |
| surfaceContainerHigh | `#2C2C2E` | `#E5E5EA` | Two steps up |
| surfaceContainerHighest | `#3A3A3C` | `#D1D1D6` | Three steps up |
| onSurface | `#FAFAFA` (white) | `#111111` | Main text |
| onSurfaceVariant | `#8E8E93` | `#6E6E73` | Second-line text |
| outline | `#2C2C2E` | `#E5E5EA` | Control outlines |
| outlineVariant | `#38383A` | `#D1D1D6` | Hairlines |
| primary / onPrimary | white / `#111111` | `#111111` / white | The accent and the ink on it |
| error | neutral grey | neutral grey | Errors are said in words; destructive actions use the explicit red below |

### Named jobs (use these names in code)

Material's names say *where* a colour sits; these say *what it is for*, so a second line of text, a hairline or a pressed fill is the same everywhere without each screen picking its own alpha.

| Job | Value | For |
|---|---|---|
| `label` | onSurface | Titles, anything the eye lands on first |
| `secondaryLabel` | onSurfaceVariant | A row's second line, metadata, captions |
| `tertiaryLabel` | onSurface at 32% | Placeholders, disabled rows, timestamps |
| `separator` | outlineVariant | Hairlines between rows |
| `controlFill` | onSurface at 10% | Behind chips, search fields, round icon buttons, tonal buttons |
| `selectedFill` | onSurface at 18% | The chosen option among several |
| `pressedFill` | onSurface at 8% | A pressed row or button |
| `groupedBackground` | surfaceContainerLowest | The page behind grouped lists |
| `groupedSurface` | surfaceContainer | The groups on it |
| `artworkOutline` | onSurface at 12% | A 1 dp line around every cover, so a black cover on a black page still reads as a square |

### Opacity roles

| Name | Alpha |
|---|---|
| Disabled | 0.38 |
| Tertiary | 0.50 |
| Scrim | 0.60 |
| Secondary | 0.70 |
| Divider | 0.12 |

### Fixed semantic colours (the only literal hex a component may use)

| Colour | Dark | Light | Rule |
|---|---|---|---|
| Destructive red | `#FF453A` | `#FF3B30` | Sign out, delete, remove. A touch deeper in light so it keeps contrast. |
| Switch on | `#30D158` | `#34C759` | The system green, whatever the accent |
| Like flash | `#FF2D55` → `#FF7A93` | same | Only *during* the like animation. A liked heart rests in the monochrome ink. |
| Favourite star | `#FFCC00` → `#FFE680` | same | Only during the star animation |
| Brand accent | `#8FE3BC` (mint) | same | A fresh install's accent; the user can change it |

## Theming plumbing (Compose)

Composition locals carry the state every component reads:

| Local | Carries |
|---|---|
| `LocalMeloDarkTheme` | Dark or light |
| `LocalReducedMotion` | Android's Remove animations |
| `LocalMeloSurface` | The material and its sliders (style, transparency, blur, saturation, tint, darkness) |
| `LocalAppBackdrop` / `LocalPopupBackdrop` | The recorded pages / the whole screen, for glass to sample. Null where sampling is impossible. |
| `LocalNowPlayingTint` | The playing song's accent, or null |
| `LocalAmbientBackground` / `LocalAmbientAccent` | Whether the colour wash is on, and its accent |
| `LocalMeloGrouped` | "I'm a row inside a grouped list": draw flat |
| `LocalSkeletonTones` | Placeholder colours for a page of its own colour |

The status and navigation bars are made transparent and their icon colour is chosen from the luminance of what is under them (dark icons above luminance 0.55).
