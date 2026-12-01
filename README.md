# Dungaw ᜇᜓᜅᜏ᜔

A small, quiet web browser for Windows.

*Dungaw* (du-NGAW) is Tagalog for looking out of a window, which is what a browser is for. The icon is ᜇᜓ, the Baybayin syllable *du*: the character *da* with a kudlit below it, the name's first syllable.

It follows the ideas of [Search](https://github.com/driceroland/Search), a minimal browser for the Mac, but it's a new program written for Windows. None of Search's code is used.

## What it is

Tabs down the left (or across the top), one field and the page. There's no toolbar, no start page, no account and nothing asking for your attention.

Pages are drawn by **WebView2**, the Microsoft Edge engine that's already part of Windows 11. So the app doesn't carry its own copy of Chromium. It stays small and starts quickly.

## What it does

- **A welcome, the first time.** A short tour on the first launch sets light or dark, the window's glass, the picture behind blank tabs, the search engine, Bitwarden and how much the blocker blocks. Each choice applies as you make it; Skip keeps what's chosen so far. Settings › About › Show the welcome again brings it back.
- **One field.** Type an address to go there, or words to search. Suggestions come from your own history only, and nothing you type is sent anywhere until you press Enter. Addresses are shown readably (`?q=café crème`, not `%20` escapes), except for escapes that change what the address means. It sits above the page, in the middle of the title bar (or at the top of the sidebar, in Settings › Appearance).
- **Tabs that stay out of the way.**
  - Pinned tabs shrink to their icon at the top. Drag a tab up among them to pin it, or a pin down among the tabs to unpin it.
  - Tabs from last time come back at launch but load nothing until you click them.
  - **Ctrl+K** lists your open tabs by name.
- **Private tabs** (Ctrl+Shift+N). Each one has its own cookies and leaves nothing behind when it closes: no history, no saved session, no way to reopen it.
- **A blocker that uses uBlock Origin's lists.**
  - It reads EasyList, EasyPrivacy, uBlock filters, uBlock filters – Privacy and Peter Lowe's list. You can add others by address.
  - Requests are stopped inside the engine's networking, before they are sent.
  - Ad elements are hidden with a stylesheet added before the page draws, so you never see them appear and disappear.
  - The blocker is on by default. The shield in the address field turns it off for one site.
- **Hide anything, for good** (Ctrl+Shift+H). Point at a cookie banner, a newsletter pop-up or a rail of "related" links and click: it's gone, and still gone on that site next time, before the page draws. ↑/↓ pick a bigger or smaller element. Ctrl+Shift+U lists what's hidden on the site, with Unhide.
- **Reading mode** (Ctrl+Alt+R) shows the article alone, with text size, font and width you choose. It uses Mozilla's Readability.
- **Video that follows you** (Ctrl+Shift+P): the page's video floats in a small window above everything, including other apps.
- **Spaces.** Separate sets of tabs and pins (Home, Work...), each with its own icon and colour, at the foot of the sidebar. Alt+1 to Alt+9 jumps to one; Ctrl+Alt+PageUp/PageDown steps through them, and so does a sideways swipe over the tabs (two fingers on a touchpad). Each comes back as you left it.
- **Two pages side by side.** Ctrl+Alt+\ splits the page with a new tab beside it, or drag a tab from the side onto the page. Drag the divider to resize; the outlined half has the keyboard, and Ctrl+Alt+←/→ switches halves. Pairs and widths come back after a restart. Right-click a tab to separate them.
- **Peek.** Shift+click a link to preview it over the page. Esc puts it away; Open as tab (Ctrl+Enter) keeps it.
- **Bookmarks** (Ctrl+D, or the star in the address field), searchable with Ctrl+Shift+O, in folders. They come up first in the address field's suggestions.
- **Downloads** in Dungaw's own panel (Ctrl+J): progress, open, show in folder, cancel, retry. A tab opened just for a download closes by itself and the download carries on.
- **Tabs that sleep.** A tab you haven't looked at for 30 minutes (Settings) lets go of its page and loads it again when you choose it; it's dimmed meanwhile. When Windows runs short of memory, the longest-unused tab sleeps straight away. Tabs playing sound or downloading never sleep.
- **The site card** (the shield in the address field): whether the connection is secure, the blocker for this site, **keep this site awake**, pop-ups, the permissions it has asked for (change any), and clearing just this site's cookies and data.
- **Permissions, asked in Dungaw's own words.** When a site wants your camera, microphone, location or notifications, a bar above the page asks; the answer is remembered for the site (for a private tab, only while it's open).
- **A wall behind the blank tab, if you like** (Settings › Blank tab). Pick a set background drawn in code (Dusk hills, Night sea, Aurora, Bloom), a colour, a gradient or a picture of your own, then a style to draw it in:
  - **Dithered**, the way the Zeron app dithers wallpapers: one sample per dot on the screen's own pixel grid; the colour at full value where its brightest channel passes a 4×4 Bayer threshold, otherwise 8% of it.
  - **Characters**: ASCII art from a few character sets, in the picture's colours or ink on paper.
  - **Pixelated**, **Halftone**, **Diffused** (Floyd–Steinberg), **Atkinson** and **Scanlines**.

  Each style shows a live preview, and dot size and contrast can be changed. The wall is drawn once at your screen's real pixel size and kept, so it costs nothing while you browse. It's off until you choose one. See `docs/wall-effects.png`.
- **Your own shortcuts** (Settings › Shortcuts): every command, with its keys editable (two per command if you like) and clashes pointed out. Changes apply at once, in pages too.
- **Chrome extensions.**
  - Choose Extensions from the ⋮ menu beside the space's name and paste a Chrome Web Store link (or the extension's id). Dungaw downloads the extension, checks that its CRX3 signature matches the extension's id before unpacking anything, and keeps the same id it has in Chrome.
  - Pin the ones you use; their popup opens in a small panel. Turn them off or remove them from the same menu.
  - Developing one? Choose Load a folder…, then Reload after each change.
  - Extensions run on WebView2's own support for them. Most work, but not every Chrome feature is there.
- **Bitwarden.** Add it from ⋮ › Extensions with its store link (https://chromewebstore.google.com/detail/bitwarden-password-manager/nngceckbapebfimnlniiiahkandclblb), pin it, and sign in from its popup. For passkeys, set Bitwarden as a passkey provider in its Windows desktop app (Settings › Passkey provider); Windows then offers your Bitwarden passkeys when a site in Dungaw asks for one.
- **Light, dark, or the same as Windows**, for the window and the pages.
- **History** (Ctrl+Y), searchable, with a way to remove entries or clear it all.
- **Passwords and form entries** are saved by the engine, encrypted for your Windows account, but never for private tabs.

### What the blocker doesn't do yet

It skips rules that need more than blocking or hiding:

- scriptlets (`##+js(...)`)
- procedural hiding (`:has-text()` and similar)
- HTML filtering
- `$redirect`, `$removeparam` and `$csp`

Settings shows how many rules were skipped. With the default lists that's about 7,600, out of roughly 140,000.

Like uBlock, it respects the lists' own exceptions. EasyList turns off generic hiding on `localhost` and other local addresses, so check hiding on a real host name (see Testing below).

## What leaves your computer

| What | Where it goes |
|---|---|
| The pages you open, and their icons | The sites themselves |
| Filter lists, once a day | easylist.to, ublockorigin.github.io, pgl.yoyo.org (and any list you add) |
| A check for a newer version, once a day | GitHub Releases for this repository (installed copies only) |
| Anything else | Nowhere. There is no account, server, telemetry or crash reporting |

History, open tabs, settings, site icons and the downloaded lists are small files in `%LOCALAPPDATA%\Dungaw\`. The engine's own data (cookies, cache, saved passwords) is kept in `%LOCALAPPDATA%\Dungaw\WebView\`.

## Keyboard

| | |
|---|---|
| Ctrl+L address · Ctrl+K switch tab · Ctrl+T new tab · Ctrl+W close · Ctrl+Shift+T reopen | Alt+Left / Alt+Right back, forward · Ctrl+Tab / Ctrl+Shift+Tab next, previous tab · Ctrl+1 to Ctrl+8 jump · Ctrl+9 last tab |
| Ctrl+Shift+N private tab · Ctrl+Shift+D duplicate · Ctrl+Shift+C copy address | Ctrl+Shift+S tabs on the left or along the top · Ctrl+S fold the sidebar away |
| Ctrl+Y / Ctrl+H history · Ctrl+, settings · Ctrl+F find · Ctrl+R / F5 reload | Esc puts away whatever is open · middle-click a tab to close it |
| Ctrl+Alt+R / Ctrl+Shift+R reading mode · Ctrl+Shift+P float the video | Ctrl+Shift+H hide something · Ctrl+Shift+U what's hidden here |
| Ctrl+Shift+V paste and go · Ctrl+F5 / Shift+F5 reload from origin | Ctrl+[ / Ctrl+] back, forward |
| Ctrl+D bookmark · Ctrl+Shift+O bookmarks · Ctrl+J downloads | Alt+1 to Alt+9 spaces · Ctrl+Alt+PageUp/PageDown previous, next space |
| Ctrl+Alt+\ split · Ctrl+Alt+←/→ other half · Ctrl+Alt+Shift+U separate | Shift+click a link to peek · Ctrl+Enter keep it as a tab |

Ctrl+W on a pinned tab unpins it first, so a pin is never lost by accident.

## Installing

Download `DungawBrowser-win-Setup.exe` from the [latest release](https://github.com/jaysix06/dungaw/releases/latest) and run it. It installs for your Windows account only, with no admin prompt, into `%LOCALAPPDATA%\DungawBrowser`, and adds Desktop and Start menu shortcuts. It needs Windows 10 (version 2004) or later on an x64 PC.

The installer isn't code-signed yet, so Windows SmartScreen may say it "protected your PC". Choose **More info**, then **Run anyway**.

**Updates** happen on their own. Once a day Dungaw checks for a newer release, downloads it in the background (usually a small delta), and uses it the next time you open it. A green dot on the settings gear means one is ready; Settings also has **Restart to update**. Nothing restarts on its own. Each check is written to `updates.log` in the data folder, on your computer only.

**Uninstalling** from Windows' Installed apps removes the app and its shortcuts. Your history, tabs and settings in `%LOCALAPPDATA%\Dungaw` stay, in case you reinstall. Delete that folder to remove them too.

`DungawBrowser-win-Portable.zip` runs without installing, but doesn't update itself.

## Building it

You need Windows 10 (19041) or later and the .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`). Visual Studio isn't needed.

```powershell
dotnet build src/Dungaw
dotnet run --project src/Dungaw
dotnet test tests/Dungaw.Tests
```

The icon is drawn by `tools/make-icon.ps1`. Run it again after changing the drawing.

The build is unpackaged and self-contained. The folder it produces runs as is, with no installer and no separate runtime.

## Releasing

The version lives in `Directory.Build.props`. Installers and updates are made with [Velopack](https://velopack.io), whose `vpk` tool is pinned in `dotnet-tools.json`.

```powershell
powershell -File tools/release.ps1                          # build the installer for the current version
powershell -File tools/release.ps1 -Version 0.2.0 -Publish  # bump, build and publish to GitHub Releases
```

`-Publish` uses your `gh` login. It downloads the previous release first so the new one includes a small delta update, then uploads everything in `artifacts/releases` as a published release tagged `v0.2.0`. Installed copies pick it up within a day.

To try an update before publishing it, build two versions into `artifacts/releases`, then start the installed app with `DUNGAW_UPDATE_SOURCE` set to that folder.

## How it's put together

- `src/Dungaw.Core/` holds everything that doesn't need a window, so it can be tested with plain `dotnet test`:
  - `Shield/`: the filter-list parser (`FilterParser`), the request matcher (`NetworkMatcher`, about 8 µs per request against the full lists), element hiding (`CosmeticFilters`), and downloading and caching the lists (`FilterLists`)
  - `Address/Omnibox.cs`: decides whether the field holds an address or a search
  - `Store/`: history, the saved session, settings
- `src/Dungaw/` is the window, built with WinUI 3 and WebView2:
  - `MainWindow`: the layout, the one field and the shortcuts
  - `Tabs/Pages.cs`: one WebView2 per tab, created the first time the tab is shown
  - `Shield/ShieldService.cs`: connects the blocker to every request and page
  - `Panels/`: the Ctrl+K switcher, history and settings
  - `Updates/Updater.cs`: the daily update check, through Velopack (`Program.cs` hands install and update events to Velopack before anything else starts)
  - `Design.xaml`: every colour as a light/dark pair, in one place

## Testing the blocker by hand

Start the app with `DUNGAW_TEST_PAGES` set to `tests/pages` and open `https://pages.dungaw.test/blocker.html`. WebView2 serves that folder under that name, without using the network. With the shield on, every row should be green.

```powershell
$env:DUNGAW_TEST_PAGES = "$PWD\tests\pages"; dotnet run --project src/Dungaw -- https://pages.dungaw.test/blocker.html
```

## License

MIT, see [LICENSE](LICENSE). The filter lists the blocker downloads are their authors' work, under their own licences (EasyList: GPLv3 / CC BY-SA; uBlock's lists: GPLv3). They are fetched at run time, not shipped with the app. Reading mode bundles Mozilla's [Readability.js](https://github.com/mozilla/readability) 0.6.0 (Apache-2.0; its license is beside it in `src/Dungaw/Pages/Scripts`). The window is set in [Satoshi](https://www.fontshare.com/fonts/satoshi) by Indian Type Foundry, from Fontshare, under the ITF Free Font License, which allows embedding it in an app but not sharing the file itself. So it isn't in this repository: the first build downloads it from Fontshare into `src/Dungaw/Assets/Fonts`, license beside it.
