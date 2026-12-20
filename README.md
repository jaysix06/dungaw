# Dungaw ᜇᜓᜅᜏ᜔

A minimal, quiet web browser for Windows.

[![Build and test](https://github.com/jaysix06/dungaw/actions/workflows/build.yml/badge.svg)](https://github.com/jaysix06/dungaw/actions/workflows/build.yml)

*Dungaw* (du-NGAW) is Tagalog for looking out of a window, which is what a browser is for. The icon is that window: a faceted arch in graphite on a near-white tile (inside the app, light mode flips the two).

It follows the ideas of [Search](https://github.com/driceroland/Search), a minimal browser for the Mac, but it's a new program written for Windows. None of Search's code is used.

## What it is

Tabs in a sidebar (or across the top), one address bar and the page. There's no toolbar, no start page, no account and nothing asking for your attention.

Pages are drawn by **WebView2**, the Microsoft Edge engine that comes with Windows. So the app doesn't carry its own copy of Chromium. It stays small and starts quickly.

## What it does

- **A welcome, the first time.** A short tour on the first launch brings in your bookmarks from other browsers and sets light or dark, the window's ground, the wall behind blank tabs, the search engine, Bitwarden and the blocker (Off, Standard or Strict). Each choice applies as you make it; Skip keeps what's chosen so far. It's a pane of glass over light falling through a window, or a solid pane where Windows' transparency effects are off. After an update that adds something to it, it shows once more. Settings › About and updates › The welcome › Show it again brings it back.
- **One address bar.** Type an address to go there, or words to search. Suggestions come from your open tabs, bookmarks and history, and, while you type words rather than an address, from your search engine: what you type is sent to it as you type, as in other browsers. Settings › Search suggestions turns that off, and private tabs never send it. Addresses are shown readably (`?q=café crème`, not `%20` escapes), except for escapes that change what the address means. It sits above the page, in the middle of the title bar, or at the top of the sidebar (Settings › Address bar › Address above the page).
- **Tabs that stay out of the way.**
  - Pinned tabs shrink to their icon at the top. Drag a tab up among them to pin it, or a pin down among the tabs to unpin it.
  - Tabs from last time come back at launch but load nothing until you click them.
  - **Ctrl+K** lists your open tabs by name.
- **Private tabs** (Ctrl+Shift+N). Each one has its own cookies and leaves nothing behind when it closes: no history, no saved session, no way to reopen it.
- **A blocker that uses uBlock Origin's lists.**
  - Standard reads the lists uBlock Origin has on by default: EasyList, EasyPrivacy, uBlock filters, uBlock filters – Privacy, uBlock filters – Badware risks, uBlock filters – Unbreak, Peter Lowe's list and the Online Malicious URL Blocklist. Strict adds uBlock filters – Annoyances and the EasyList Cookie List. You can add others by address.
  - A page the lists say to keep away from (a scam, a fake download site, a site spreading malware: `$doc` rules, and every site on the malware list) doesn't open. Dungaw shows why in its place, with Go back and Open it anyway. EasyList's ad and tracker rules don't stop whole pages, so a tracking link in an email still opens.
  - Requests are stopped inside the engine's networking, before they are sent.
  - Ad elements are hidden with a stylesheet added before the page draws, so you never see them appear and disappear.
  - Ad tabs and windows the lists name (`$popup`, about 2,900 rules in EasyList and uBlock's lists) never open, even the ones streaming sites open on your first click anywhere on the page. A tab that opens blank and is sent on to an ad is closed as it goes, before anything is asked for. When a click opens the video in a new tab and sends the page you were on to an ad (`$popunder`), that page stays where it was.
  - Where a script the lists block is one a page can't do without (an ad library, an analytics snippet, a video ad player), the page gets a harmless stand-in that says there's nothing to show (`$redirect`), so it carries on instead of breaking. The stand-ins are Dungaw's own.
  - Elements the lists pick out by their text, by what's inside them or by their look (`:has-text()`, `:upward()`, `:xpath()`, `:matches-css()`, `:remove()` and the like) are hidden or removed as the page builds itself and whenever it changes.
  - A policy the lists give a page (`$csp`) is added to it, so the scripts or frames it rules out never load. Tracking redirects the lists know (`$urlskip`) go straight to where they lead.
  - On YouTube, which serves its ads from the same servers as its videos, the ad schedule is taken out of the player's data before the player reads it; an ad that plays anyway is muted and skipped as soon as YouTube allows.
  - Scriptlets: where the lists ask for one (`example.com##+js(...)`), a small script runs in the page before any of its own, to stop an "ad blocker detected" wall, a pop-under or ads announced in the page's own data. Each frame runs the ones for its own site. The names and arguments are uBlock's, so the lists' rules work as written; the scripts are Dungaw's own (`src/Dungaw.Core/Shield/scriptlets.js`), and they send nothing anywhere.
  - uBlock's "trusted" scriptlets can do more: rewrite what a page sends and receives, set any value, click a button (a cookie banner's Reject), or add HTML and code from the list to the page. As in uBlock, they run only from uBlock's own lists (from ublockorigin.github.io), never from EasyList or a list you add.
  - Tracking parameters the lists name (`fbclid`, `ocid` on MSN and the like) are taken out of a page's address before it's asked for, so the site never sees them and they stay out of your history, and out of what the page itself loads where the lists say so.
  - The blocker is on by default. The shield in the address bar turns it off for one site.
- **Hide anything, for good** (Ctrl+Shift+H). Point at a cookie banner, a newsletter pop-up or a rail of "related" links and click: it's gone, and still gone on that site next time, before the page draws. ↑/↓ pick a bigger or smaller element. Ctrl+Shift+U lists what's hidden on the site, with Unhide.
- **Reading mode** (Ctrl+Alt+R) shows the article alone, with text size, font and width you choose. It uses Mozilla's Readability.
- **Video that follows you** (Ctrl+Shift+P): the page's video floats in a small window above everything, including other apps.
- **Spaces.** Separate sets of tabs and pins (Home, Work…), each with its own icon and colour, at the foot of the sidebar. Ctrl+Alt+Shift+N makes one; Alt+1 to Alt+9 jumps to one; Ctrl+Alt+PageUp/PageDown steps through them, and so does a sideways swipe over the tabs (two fingers on a touchpad). Each comes back as you left it.
- **Two pages side by side.** Ctrl+Alt+\ splits the page with a new tab beside it, or drag a tab from the sidebar onto the page. Drag the divider to resize; the outlined half has the keyboard, and Ctrl+Alt+←/→ switches halves. Pairs and widths come back after a restart. Right-click a tab to separate them.
- **Peek.** Shift+click a link to preview it over the page. Esc puts it away; Open in new tab (Ctrl+Enter) keeps it. Settings › Shortcuts › Peek at a link changes it to Ctrl+Shift+click, or turns it off.
- **Bookmarks** (Ctrl+D, or the star in the address bar), searchable with Ctrl+Shift+O, in folders. They come up first in the address bar's suggestions, and can sit in a bar above the page (Settings › Bookmarks). **Import bookmarks…** in the Bookmarks panel or Settings brings them over from Chrome, Edge, Brave, Vivaldi, Helium or Opera (each profile), or from the HTML file any browser exports, Firefox's included. Nested folders keep the name of the folder nearest them, pages you have already are skipped, and the other browser's files are only read.
- **Downloads** in Dungaw's own panel (Ctrl+J): progress, open, show in folder, cancel, retry. A tab opened just for a download closes by itself and the download carries on.
- **Connection, for Dungaw only** (Settings › Connection). **Secure DNS** has Dungaw look addresses up with Cloudflare over an encrypted connection: 1.1.1.1, 1.1.1.2 (blocks malware and phishing) or 1.1.1.3 (also adult sites). **Route Dungaw through** sends everything it loads, its own downloads included, through Cloudflare WARP or a proxy you give it (SOCKS or HTTP, such as one from a VPN service). WARP has to be installed and in its proxy mode, which tunnels only the apps that use it; Settings can switch it to proxy mode. With a route, **leak protection** keeps calls and other live connections (WebRTC) to it, so sites can't see the computer's own address. If WARP isn't answering when Dungaw opens, Dungaw connects directly and Settings says so. Other apps on the computer aren't touched. The page engine reads these as it starts, so a change takes effect after Restart Dungaw.
- **Tabs that freeze, then sleep.** A minute after you leave a tab, its page is frozen: it stops running and gives back memory, and comes back as you left it, without reloading (Settings › Advanced). Tabs playing sound, on a call or downloading keep running, and so do chat and mail sites, so new messages keep coming (they still sleep, below, unless their site card says Always awake).
- **Tabs that sleep.** A tab you haven't looked at for 30 minutes (Settings › General) lets go of its page and loads it again when you choose it; it's dimmed meanwhile. When Windows runs short of memory, the longest-unused tab sleeps straight away. Tabs playing sound or downloading never sleep.
- **The site card** (the shield in the address bar): whether the connection is secure, the blocker for this site, **what its tabs do in the background** (Automatic; Always awake, never frozen or asleep; or Let it sleep, which freezes even chat and mail), pop-ups, the permissions it has asked for (change any), and clearing just this site's cookies and data.
- **Permissions, asked in Dungaw's own words.** When a site wants your camera, microphone, location or notifications, a bar above the page asks; the answer is remembered for the site (for a private tab, only while it's open).
- **A wall behind blank tabs** (Settings › Blank tab). Pick one of eight pictures (paintings, prints, a photo and storybook scenes; credits in `src/Dungaw/Assets/Walls/CREDITS.md`), a colour, a gradient or a picture of your own, then a style to draw it in: Plain, Dithered, Characters, Pixelated, Halftone, Diffused, Atkinson or Scanlines. Each style shows a live preview, and size and contrast can be changed. The wall is drawn once at your screen's real pixel size and kept, so it costs nothing while you browse. Unless you choose otherwise it's Scarlet Tree through Atkinson; None turns it off. See `docs/wall-effects.png`.
- **Your own shortcuts** (Settings › Shortcuts): every command, with its keys editable (two per command if you like) and clashes pointed out. Changes apply at once in the window, and in pages from the next one you open.
- **Chrome extensions.**
  - Choose Extensions from the ⋮ menu beside the space's name and paste a Chrome Web Store link (or the extension's id). Dungaw downloads the extension, checks that its CRX3 signature matches the extension's id before unpacking anything, and keeps the same id it has in Chrome.
  - Give the ones you use a button at the foot of the sidebar; their popup opens in a small panel. Turn them off or remove them from the same menu.
  - Developing one? Choose Load a folder…, then Reload after each change.
  - Extensions run on WebView2's own support for them. Most work, but not every Chrome feature is there.
- **Bitwarden.** Add it in the welcome, or from ⋮ › Extensions with its store link (https://chromewebstore.google.com/detail/bitwarden-password-manager/nngceckbapebfimnlniiiahkandclblb), and sign in from its button. For passkeys, set Bitwarden as a passkey provider in its Windows desktop app (Settings › Passkey provider); Windows then offers your Bitwarden passkeys when a site in Dungaw asks for one.
- **Light, dark, or the same as Windows**, for the window and the pages.
- **History** (Ctrl+Y), searchable, with a way to remove entries or clear it all.
- **Passwords and form entries** are saved by the engine, encrypted for your Windows account, but never for private tabs.

### What the blocker doesn't do yet

It skips rules that need more than it has:

- a few rare scriptlets Dungaw's library hasn't got
- `:style()`, `:matches-prop()` and the few other procedural operators that change a page's style or read its scripts' values, and procedural rules that don't name a site
- HTML filtering (`##^` and `$$`)
- what WebView2 doesn't let a browser see or change: a response's headers (`$header`), its text before the page gets it (`$replace`), the server's address (`$ipaddress`) and the page's permissions policy (`$permissions`)

Settings shows how many rules were skipped. With the default lists that's about 1,200, out of roughly 175,000.

A scriptlet has to run before the page's own scripts. So a new page from a site that has scriptlets is asked for a moment later, once its scripts are in place; going back or forward, or sending a form, isn't held back that way, and a page that comes straight from the cache can then get there first.

Like uBlock, it respects the lists' own exceptions. EasyList turns off generic hiding on `localhost` and other local addresses, so check hiding on a real host name (see Testing by hand, below).

## What leaves your computer

| What | Where it goes |
|---|---|
| The pages you open, and their icons | The sites themselves |
| Words you search for | The search engine you chose |
| Words you type in the address bar, as you type, for suggestions (not addresses, not in private tabs; Settings › Search suggestions turns it off) | The search engine you chose |
| Filter lists, once a day (uBlock's quick fixes every 8 hours, the malware list every 12) | easylist.to, ublockorigin.github.io, pgl.yoyo.org, malware-filter.gitlab.io and, for Strict, secure.fanboy.co.nz (and any list you add) |
| The YouTube rules (names and page parts the blocker looks for), every 8 hours | raw.githubusercontent.com, from this repository's `filters/youtube.json` |
| A check for a newer version, once a day | GitHub Releases for this repository (installed copies only) |
| Extensions you add | Downloaded from the Chrome Web Store |
| The engine's own services | Microsoft's, such as SmartScreen, as Windows' settings have them |
| Address lookups, with Secure DNS on | Cloudflare (cloudflare-dns.com, or its security or family resolver), instead of Windows' DNS server |
| Everything Dungaw loads, with a route on | Cloudflare WARP, or the proxy you gave, which reaches the sites for it |

Dungaw itself has no account, server, telemetry or crash reporting.

Everything it keeps is in `%LOCALAPPDATA%\Dungaw\`: history, open tabs, bookmarks, settings, site icons, the downloaded lists and extensions, and the engine's own data (cookies, cache, saved passwords) in its `WebView` folder. Each of Dungaw's own files has a copy beside it (`session.json.copy`), the same as the file: if the file can't be read at launch, the copy takes its place, a notice says so, and the damaged one is kept as `session.json.broken`.

## Keyboard

| | |
|---|---|
| Ctrl+L address · Ctrl+K switch tab · Ctrl+T new tab · Ctrl+W close · Ctrl+Shift+T reopen | Alt+← / Alt+→ back, forward · Ctrl+Tab / Ctrl+Shift+Tab next, previous tab · Ctrl+1 to Ctrl+8 jump · Ctrl+9 last tab |
| Ctrl+Shift+N private tab · Ctrl+Shift+D duplicate · Ctrl+Alt+C copy address | Ctrl+Shift+S tabs in the sidebar or across the top · Ctrl+Q fold the sidebar away |
| Ctrl+S save the page | Ctrl+Shift+C / F12 inspect (developer tools) |
| Ctrl+Y / Ctrl+H history · Ctrl+, settings · Ctrl+F find · Ctrl+R / F5 reload | Esc puts away whatever is open · middle-click a tab to close it |
| Ctrl+Alt+R reading mode · Ctrl+Shift+P float the video | Ctrl+Shift+H hide something · Ctrl+Shift+U what's hidden here |
| Ctrl+Shift+V paste and go · Ctrl+Shift+R / Ctrl+F5 reload without the cache | Ctrl+[ / Ctrl+] back, forward |
| Ctrl+D / Ctrl+Shift+B bookmark · Ctrl+Shift+O bookmarks · Ctrl+J / Ctrl+Shift+J downloads | Alt+1 to Alt+9 spaces · Ctrl+Alt+PageUp/PageDown previous, next space · Ctrl+Alt+Shift+N new space |
| Ctrl+Alt+\ / Ctrl+Alt+N split · Ctrl+Alt+←/→ other half · Ctrl+Alt+Shift+U separate | Shift+click a link to peek · Ctrl+Enter keep it as a tab |

Ctrl+W closes a pinned tab too, and Ctrl+Shift+T brings it back pinned. Every key can be changed in Settings › Shortcuts.

## Installing

Download `DungawBrowser-win-Setup.exe` from the [latest release](https://github.com/jaysix06/dungaw/releases/latest) and run it. It installs for your Windows account only, with no admin prompt, into `%LOCALAPPDATA%\DungawBrowser`, and adds Desktop and Start menu shortcuts. It needs Windows 10 (version 2004) or later on an x64 PC, with the WebView2 runtime (part of Windows 11, and of Windows 10 kept up to date).

The installer isn't code-signed yet, so Windows SmartScreen may say it "protected your PC". Choose **More info**, then **Run anyway**.

**Updates** happen on their own. Each time you open Dungaw, and once a day while it stays open, it checks for a newer release, downloads it in the background (usually a small delta), and uses it the next time you open it. A banner at the top of the page says when one is found and how far it has got, then offers **Restart to update**, **What's new** and **Later**, which puts it away until you next open Dungaw. A dot on the settings button stays while one is ready, and Settings also has **Restart to update**. Nothing restarts on its own. If the check itself fails, offline for example, nothing is shown. Each check is written to `updates.log` in the data folder, on your computer only.

**Uninstalling** from Windows' Installed apps removes the app and its shortcuts. Your history, tabs and settings in `%LOCALAPPDATA%\Dungaw` stay, in case you reinstall. Delete that folder to remove them too.

`DungawBrowser-win-Portable.zip` runs without installing, but doesn't update itself.

## Building it

You need Windows 10 (19041) or later and the .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`). Visual Studio isn't needed.

```powershell
dotnet build src/Dungaw
dotnet run --project src/Dungaw
dotnet test tests/Dungaw.Tests
```

GitHub builds and tests both the Windows and Android apps on every push to `main` and every pull request (`.github/workflows/build.yml`). It publishes nothing.

Set `DUNGAW_PROFILE` (to any name) to run a second copy beside your everyday one, with its own data folder and window.

To check a build's panels without clicking through them, set `DUNGAW_DEBUG` and `DUNGAW_DEBUG_PANELS` as well (in a throwaway profile): the window opens each panel and Settings section in turn and writes to `debug.log` in the data folder how each went.

The icon is drawn from the two SVG masters in `tools/icon` (`dungaw-small.svg` is the 16–24 px cut) and a flipped one for light mode, `dungaw-light.svg`, which `tools/icon/make-kit.py` writes along with the Android icon and the logo kit in `tools/icon/kit` (see its README). After changing them, run `dotnet run tools/make-icon.cs` to rebuild `Dungaw.ico`, `Dungaw.png`, `Dungaw-light.png` and the website's copy.

The build is unpackaged and self-contained. The folder it produces runs as is, with no installer and no separate runtime.

## Releasing

A release is compiled to native code ahead of time (Native AOT), so it starts in about half the time and is half the size. That step needs Visual Studio's C++ tools (the "Desktop development with C++" workload, or the Build Tools with it); `dotnet build` and `dotnet run` don't.

The version lives in `Directory.Build.props`. Installers and updates are made with [Velopack](https://velopack.io), whose `vpk` tool is pinned in `dotnet-tools.json`.

```powershell
powershell -File tools/release.ps1                          # build the installer for the current version
powershell -File tools/release.ps1 -Version 1.2.0 -Publish  # bump, build and publish to GitHub Releases
```

The script runs the tests first, and stops there if any fail. `-Publish` uses your `gh` login. It downloads the previous release first so the new one includes a small delta update, then uploads everything in `artifacts/releases` as a published release tagged `v1.2.0`. Installed copies pick it up the next time they're opened, or within a day if they stay open.

The script also builds `Dungaw-Setup.exe`, a small per-user [NSIS](https://nsis.sourceforge.io) installer (`tools/installer.nsi`) that runs Velopack's Setup quietly and then offers to open Dungaw; Velopack still installs and updates. It needs `makensis` on `PATH` or in `%LOCALAPPDATA%\tauri\NSIS`. With a code-signing certificate, `-SignTemplate 'signtool sign … {{file}}'` signs both installers and the app (it's handed to `vpk --signTemplate`).

`filters/youtube.json` is what the blocker looks for on YouTube. Installed copies fetch it from `main` every 8 hours, so a change there reaches everyone without a release; a copy that fails its checks (`YouTubeRules`) is ignored. `tools/update-suffixes.ps1` refreshes the built-in Public Suffix List.

Before releasing, add the new version's notes to `src/Dungaw/ReleaseNotes.json`: what was added, changed and optimized. The first time an updated copy opens, it shows them on a "What's new" card, once (Settings › About and updates shows them again). When the welcome shows after an update, it comes instead, and links to them on its last screen. The release script also uses them as the GitHub release's notes, and warns if the version has none. To see the card on any launch, set `DUNGAW_WHATS_NEW` to the version to pretend you updated from, for example `1.1.0`.

To try an update before publishing it, build two versions into `artifacts/releases`, then start the installed app with `DUNGAW_UPDATE_SOURCE` set to that folder. A copy run from a build folder never finds an update; to see the banner there, set `DUNGAW_UPDATE_BANNER` to `1`, or to `failed` for a download that stops halfway (its Restart does nothing).

To show the welcome to everyone once more, when it has something new, raise `WelcomeNow` in `src/Dungaw.Core/Store/Session.cs`. To see it on any launch, set `DUNGAW_WELCOME`.

## The website

`site/` is the project's web page: plain HTML, CSS and JavaScript, with no build step. Preview it with `python -m http.server 4321 --directory site`. It loads its fonts, Phosphor icons and Lenis (smooth scrolling) from CDNs, and has no analytics or cookies. Its download links always fetch the latest release, and it asks GitHub's API for that release's version, installer size and update size; the figures written in `index.html` show only if that fails.

The comparison's figures come from `tools/bench.ps1`. It opens the same 10 sites in Dungaw and in each other browser installed (Chrome, Brave, Helium, Edge), each in a fresh, temporary profile, and measures memory, idle CPU and installed size. It writes `site/data/bench.json` and `bench.js`. Run it with nothing else busy; it takes about 45 minutes.

```powershell
powershell -File tools/bench.ps1
```

## How it's put together

- `src/Dungaw.Core/` holds everything that doesn't need a window, so it can be tested with plain `dotnet test`:
  - `Shield/`: the filter-list parser (`FilterParser`), the request matcher (`NetworkMatcher`, about 8 µs per request against the full lists), element hiding (`CosmeticFilters`), downloading and caching the lists (`FilterLists`), and the blocker's levels
  - `Address/Omnibox.cs`: decides whether the address bar holds an address or a search
  - `Commands/`: every command and its keys, for the window, the pages and Settings › Shortcuts
  - `Extensions/`: reading and checking Chrome Web Store packages
  - `Store/`: history, bookmarks, sites' choices, hidden elements, the saved session and settings
  - `Wall/`: the photos, colours and effects behind a blank tab
  - `Domains.cs`, `Words.cs`: hosts and sites; how counts and times read
- `src/Dungaw/` is the window, built with WinUI 3 and WebView2:
  - `MainWindow` and its partial files: the layout, the address bar, spaces, the bookmarks bar, extensions and the shortcuts
  - `Tabs/`: one WebView2 per tab, created the first time the tab is shown (`Pages.cs`), downloads, extensions and the wall
  - `Shield/ShieldService.cs`: connects the blocker to every request and page
  - `Panels/`: the Ctrl+K switcher, history, bookmarks, downloads, what's hidden, settings and the welcome
  - `Look/`: motion, colours, glass and selection, shared by everything that's drawn
  - `Pages/Scripts/`: what runs inside pages (hiding, reading mode, floating video)
  - `Updates/Updater.cs`: the update check (at each launch and daily), through Velopack (`Program.cs` hands install and update events to Velopack before anything else starts)
  - `Design.xaml`: every colour as a light/dark pair, the corners, text styles and panel frame, in one place

## Testing by hand

Start the app with `DUNGAW_TEST_PAGES` set to `tests/pages`. WebView2 serves that folder as `https://pages.dungaw.test/`, without using the network.

```powershell
$env:DUNGAW_TEST_PAGES = "$PWD\tests\pages"; dotnet run --project src/Dungaw -- https://pages.dungaw.test/blocker.html
```

- `blocker.html`: with the shield on, every row should be green.
- `permissions.html`: asks for your location as it loads. Dungaw should ask in its own bar, then remember the answer for the site.

`tests/extensions/popup-window` is a small extension for checking pop-up windows, the way Bitwarden opens its passkey prompt. Load it with ⋮ › Extensions › Load a folder…: its window should open in Dungaw's panel, and its page as an ordinary tab.

## License

MIT, see [LICENSE](LICENSE). The filter lists the blocker downloads are their authors' work, under their own licences (EasyList: GPLv3 / CC BY-SA; uBlock's lists: GPLv3). They are fetched at run time, not shipped with the app. The wall's pictures are their artists' work, under the licences listed in `src/Dungaw/Assets/Walls/CREDITS.md`. Reading mode bundles Mozilla's [Readability.js](https://github.com/mozilla/readability) 0.6.0 (Apache-2.0; its license is beside it in `src/Dungaw/Pages/Scripts`). The window is set in [Satoshi](https://www.fontshare.com/fonts/satoshi) by Indian Type Foundry, from Fontshare, under the ITF Free Font License, which allows embedding it in an app but not sharing the file itself. So it isn't in this repository: the first build downloads it from Fontshare into `src/Dungaw/Assets/Fonts`, license beside it.
