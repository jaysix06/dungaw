# Dungaw for Android (prototype)

A native Kotlin and Jetpack Compose prototype of Dungaw for Android phones (Android 10 and later). Pages are drawn by Android System WebView, the engine already on the phone, so the app carries no engine of its own. The release APK is about 2.4 MB.

## What's in it

- **One bar at the foot of the screen**, where the thumb is: back, the address capsule (shield · site · ⋯) and the tabs. Reading down a page folds it to the site's name; tapping the name opens it for typing.
- **Typing** shows suggestions from your own history and bookmarks only. Nothing is sent until you press Go.
- **Tabs overview**: the page shrinks into its card, and a card grows back into the page. Swipe a card away to close it (with Undo). Holding the tabs button opens a new tab.
- **Private tabs** get a WebView profile of their own (separate cookies and storage), which is deleted when the last one closes. On WebViews without profiles, they only stay out of history.
- **The shield**: a small built-in blocker stops requests to well-known ad and tracking hosts before they're sent (Off, Standard or Strict). The site card turns it off per site, and holds permissions and "Clear this site's data". The desktop app's uBlock lists aren't here yet.
- **The ⋯ menu**: back, forward, reload, share, new tab, new private tab, bookmark, desktop site, Library, Settings.
- **Library**: bookmarks and history, searchable, swipe to remove.
- **Settings**: search engine, blocker level, theme, site colours (the strip above the page wears the site's theme colour), fold the bar while reading, and clear history.

## Design

Built on the Melo UI system (`../melo-ui`): a monochrome grey ladder, one timing system (150, 220 and 320 ms, plus springs for anything that moves or lands), presses that always play out, and short haptics. Green belongs to the blocker alone. The selected tab sits on a soft plate, never an accent bar. Glass here is the light-glass recipe (fill, sheen, lit rim, hairline) without a live blur, because a WebView can't be recorded for glass to sample.

The type is Satoshi, as on the desktop. Its licence allows embedding but not handing the file out, so it isn't in git: the build copies it from `../src/Dungaw/Assets/Fonts` or fetches it from Fontshare (`buildSrc/src/main/kotlin/FetchSatoshi.kt`).

The launcher icon is the desktop icon's window as an adaptive icon. The launcher's mask becomes the window frame, with the dusk view behind and the arch and mullion in front (and a themed monochrome layer).

## Build

```powershell
cd android
gradle :app:assembleRelease
```

This uses AGP 9.2.1, Kotlin 2.5.0 and Compose BOM 2026.06.01, which compile against Android SDK 36. Newer Compose BOMs need SDK 37.1 and Gradle 9.6 or later. The wrapper names Gradle 9.4.1.

## Layout of the code

- `ui/theme`: tokens (space, corners, sizes), colour roles, type, motion
- `ui/components`: glass, press responses, buttons, switch, segmented control, grouped lists, sheet, alert, snackbar
- `browser`: the model (tabs, history, bookmarks, settings), WebView wiring, the blocker, and the screens (bar, tabs overview, sheets, pages)
