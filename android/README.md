# Dungaw for Android

Dungaw for Android phones (Android 10 and later), in native Kotlin and Jetpack Compose. Pages are drawn by Android System WebView, the engine already on the phone, so the app carries no engine of its own. The release APK is a few MB.

## What's in it

- **One bar at the foot of the screen**, where the thumb is: back, the address capsule (shield · site · ⋯) and the tabs. Once a page loads it tucks away to a small pill with the site's icon, so the page has the screen; a tap or a swipe up on the pill, or scrolling up, brings it back.
- **Typing** shows suggestions from your own history and bookmarks only. Nothing is sent until you press Go.
- **Tabs come back** after a restart, each with its back and forward pages, and load only when you open them. Private tabs are never kept.
- **Tabs overview**: the page shrinks into its card, and a card grows back into the page. Swipe a card away to close it (with Undo). Holding the tabs button opens a new tab. Links that open a new window open a new tab beside their page.
- **Private tabs** get a WebView profile of their own (separate cookies and storage), which is deleted when the last one closes. On WebViews without profiles, they only stay out of history.
- **The shield**: the desktop's blocker, ported to Kotlin, with the same lists (EasyList, EasyPrivacy, uBlock's and Peter Lowe's; Strict adds uBlock Annoyances and the EasyList Cookie List). They download on first run, refresh once a day and are never bundled. Requests are stopped before they're sent, generic and per-site hiding is in each page before it draws (document-start scripts), the scriptlets and YouTube's ad handling run as on the desktop, and tracking parameters such as `gclid` come off addresses. Android doesn't say what kind of thing a request is, so it's inferred from what the request accepts and its file name; rules that only name a type the guess misses don't apply. The site card turns it off per site, keeps the screen on for a site, holds its location and camera permissions, and clears its data.
- **Sites ask in Dungaw's words**: "Allow example.com to use your location?", with Block and Allow, above the bar. Android asks for its own permission only after Allow. Answers are remembered per site; a private tab's only while it's open.
- **The ⋯ menu**: back, forward, reload, share, new tab, new private tab, find on page, bookmark, Library, Downloads, desktop site, Settings.
- **Long-press a link or picture** to open it in a new or private tab, copy or share it, or download the picture.
- **Downloads** go to the phone's Downloads folder (no storage permission needed). They keep going in the background with a notification, can be paused and resumed where the server allows it, and are listed in Library with open, pause and retry. Files a page makes itself (`blob:` links) can't be saved yet.
- **Pull a page down** past its top to reload it. Pages that couldn't load, or whose certificate isn't valid, say so plainly; a bad certificate is never let through.
- **Full-screen video** covers everything and turns the phone the way the video fits.
- **The default browser**: Android lists Dungaw among its browsers (any http or https link, `APP_BROWSER`), and Settings › Default browser, or the welcome's last step, asks Android to make it the default. Once someone has said no twice Android stops asking, so the row opens Android's Default apps page instead. A link from another app opens in a new tab, and Back at its first page closes that tab and goes back to the app. "Search the web" from other apps and text shared to Dungaw open the same way (shared text opens its first link, or is searched for).
- **Welcome** on first launch: theme, search engine and blocker, each applied as you choose. Settings can bring it back.
- **Updates** from this repository's releases, tagged `android-v1.2.3`. Dungaw looks each time it's opened (asking GitHub only whether anything changed); a card offers a new version, downloads it and installs it through Android's package installer, which asks before installing. Each check is written to `updates.log` in the app's own folder, on the phone only.

## Design

Built on the Melo UI system (`../melo-ui`): a monochrome grey ladder, one timing system (150, 220 and 320 ms, plus springs for anything that moves or lands), presses that always play out, and short haptics. Green belongs to the blocker alone. The selected tab sits on a soft plate, never an accent bar. Glass here is the light-glass recipe (fill, sheen, lit rim, hairline) without a live blur.

**Site colours.** Dungaw takes on the colour of the site you're on: red black on YouTube in dark mode, red white in light. The colour comes from the page's `theme-color` when it is a real colour, or else from the most colourful part of the site's icon. A grey site stays grey. Every colour role is rebuilt in that hue (`ui/theme/SitePalette.kt`) and crossfades over 700 ms, and Dungaw's own pages get a slow wash of it. Text is checked to stay readable on every tint. Private tabs and error pages stay grey, a site's colour is remembered so it shows from the first frame, and Clear history forgets them. The Site colours switch in Settings turns it off.

The type is Satoshi, as on the desktop. Its licence allows embedding but not handing the file out, so it isn't in git: the build copies it from `../src/Dungaw/Assets/Fonts` or fetches it from Fontshare (`buildSrc/src/main/kotlin/FetchSatoshi.kt`).

## Building

```powershell
cd android
gradle :app:testDebugUnitTest
gradle :app:assembleDebug
```

This uses AGP 9.2.1, Kotlin 2.5.0 and Compose BOM 2026.06.01, which compile against Android SDK 36. Newer Compose BOMs need SDK 37.1 and Gradle 9.6 or later. The wrapper names Gradle 9.4.1.

## Releasing

Every version must be signed with the same key, or Android won't install it over the one before. Make the key once, keep it and its passwords somewhere safe (with a backup: losing it means people have to uninstall to update), and never commit it.

```powershell
keytool -genkeypair -v -keystore $HOME\dungaw-release.jks -alias dungaw -keyalg RSA -keysize 4096 -validity 36500
```

Then create `android/keystore.properties` (git ignores it):

```
storeFile=C:/Users/you/dungaw-release.jks
storePassword=…
keyAlias=dungaw
keyPassword=…
```

`tools/android-release.ps1` tests, builds and signs the APK, and checks it isn't signed with the debug key. With `-Version` it bumps the version first; with `-Publish` it creates the GitHub release `android-v<version>` with the APK attached. That release is never marked Latest, so the desktop's download link and updates keep pointing at the desktop release.

```powershell
powershell -File tools/android-release.ps1
powershell -File tools/android-release.ps1 -Version 1.0.1 -Publish
```

## Layout of the code

- `ui/theme`: tokens (space, corners, sizes), colour roles, type, motion
- `ui/components`: glass, press responses, buttons, switch, segmented control, grouped lists, sheet, alert, snackbar
- `browser`: the model (tabs, session, history, bookmarks, settings), WebView wiring, the screens (bar, tabs overview, sheets, pages, overlays, welcome) and updates
- `browser/shield`: the blocker, ported from the desktop's `Dungaw.Core/Shield` (unit-tested against the same cases). `Shield.kt` runs it: lists, page scripts, requests. The build copies `scriptlets.js` and the YouTube script out of the desktop's sources, so the two apps never drift apart
- `browser/downloads`: the download engine and its foreground service
