# Built-in fast download manager

## Context
Right now Dungaw only shows downloads; WebView2 does them itself, over one connection (`Downloads.Track`, `src/Dungaw/Tabs/Downloads.cs:201`, sets `e.Handled` and nothing else). Big files come down slowly. The goal is a download engine in Dungaw that splits a file across several connections, can be paused, keeps going after the browser is closed and reopened, and can be held to a speed limit. A new **Settings › Downloads** section decides which downloads it takes: **all files** or **files over N MB**.

The design borrows ideas from Mister Download Manager, which is Rust and GPL-3.0. Only ideas are taken, no code: probe with the first connection, split the largest piece in half when a connection is free, write into one sparse part file at each piece's offset, flush to disk before saving resume state, use If-Range with strong validators, and limit speed with a token bucket. All engine code is written fresh in C#.

## How a download gets taken over
In `core.DownloadStarting` (`src/Dungaw/Tabs/Pages.cs:1113`):
1. Take `e.GetDeferral()`. Check the rules (pure, in Core): faster downloads on, `http(s)` URL, and size known and over N MB when that mode is chosen (`op.TotalBytesToReceive`). If a rule says no, call `Downloads.Track(e, …)` as today.
2. If the rules allow it: read the cookies for the URL from the tab's `core.CookieManager` (on the UI thread, as `ClearSiteDataAsync` does at `Pages.cs:262`), plus `core.Settings.UserAgent`, and use the tab's URL as Referer. Then **probe**: `GET` with `Range: bytes=0-`, `Accept-Encoding: identity`, following redirects by hand and asking for cookies again at each new host. Time limit 8 s.
3. The engine takes the download only if the reply is a 206 whose `Content-Range` starts at 0, its total matches the size the browser saw, and it is not an HTML page when the browser expected a file. Then set `e.Cancel = true` and complete the deferral. The probe's open response becomes connection 1. Otherwise dispose the probe and fall back to `Track`. The browser keeps its download whenever the engine can't do better: no ranges, a one-time link, POST, `blob:` URLs, errors or a timeout.
4. A tab opened only for the download still closes (`DownloadOnlyTab`). A taken-over download doesn't need the tab, so `_keptForDownloads` is skipped.

## Engine: `src/Dungaw.Core/Transfers/` (pure .NET, unit-tested)
- **`SegmentPlanner.cs`**: pure, with no I/O. Segments are `(Start, Claimed, Written, End, Owner)`.
  - `Next(worker)` first gives a worker back an unfinished segment it already owns. Next it gives out an unowned unfinished segment. Otherwise it splits the segment with the most bytes left at `align4K((Claimed+End)/2)`, but only if both halves are at least 512 KiB, and hands over the upper half.
  - `new SegmentPlanner(size, firstOwner: 0)` lets worker 0 keep reading the probe's open response.
  - `Claim(n)` / `Commit(n)` mean a split never cuts into bytes being written.
  - `Resume(segments, size)` rejects segments that don't exactly tile `[0,size)`.
  - `Snapshot()` folds finished neighbours together before saving.
  - The engine wraps the planner in a lock.
- **`Validators.cs`**: keeps a strong ETag only (quoted, not `W/`), and `Last-Modified` only when `Date` is at least 1 s later. It builds the `If-Range` value.
  - No hand-written header parsing: use the typed headers (`ContentRangeHeaderValue`, `RetryConditionHeaderValue`, `EntityTagHeaderValue`).
- **`PartFile.cs`**: `<final>.dungaw-part` beside the destination.
  - Files of 5 MB or more are marked sparse on NTFS (`DeviceIoControl FSCTL_SET_SPARSE`, guarded by `OperatingSystem.IsWindows()`), then `SetLength(size)`.
  - Writes go to each piece's offset with `RandomAccess.WriteAsync`. A flush to disk runs before each state save.
  - Before starting, a free-space check: `size + 128 MB`, and a refusal for files over 4 GB on FAT32.
  - When done, the size is checked, the part file is renamed to the final name (made unique if that name is taken meanwhile), and `Zone.Identifier` (Mark of the Web, ZoneId=3 plus HostUrl and ReferrerUrl, the URLs left out for private tabs) is written so SmartScreen still checks the file.
- **`TokenBucket.cs`**: pure. `Take(bytes, now) → wait`, with a burst of 1 s. **`RateLimiter.cs`**: one global async limiter. Its rate can change while running, and turning the limit off releases anything waiting at once. Workers pay for each read before reading more, so TCP slows the server down.
- **`SegmentedDownload.cs`**: the orchestrator.
  - One `SocketsHttpHandler` per download: `MaxConnectionsPerServer = connections+1`, no automatic decompression, no auto-redirect, no cookie container.
  - Every request uses HTTP/1.1 explicitly. HTTP/2 would put all the connections on one TCP connection.
  - Cookies come through a `Func<Uri, Task<string?>>` callback, cached per host inside a job for about 5 minutes, because the callback has to go through the UI thread.
  - The `HttpMessageHandler` can be swapped in for tests.
  - Each worker loops: `Next` → `Range: bytes=Claimed-(End-1)` + `If-Range` → expect a 206 at the right start → read into a 256 KiB buffer (written at least every 1 s) → claim → write → commit. It stops reading once a split shortens its End, and leaves when `Next` returns null. A read that stalls for 30 s counts as a failure.
  - Retries: the first retry is immediate, then 1, 2, 4… up to 30 s, 5 in a row at most, and `Retry-After` wins. A 403 or 429 while other connections are still working retires that connection; the server has a connection cap.
  - A dead link (401/403/404/410), for example a signed final URL that expired after a restart: walk the redirects again from the original URL, once.
  - A 200, or a different validator, on a range request means `FileChanged`. That one is fatal, and Retry starts the download again.
  - It sends a progress snapshot (received bytes, live connections) every 250 ms. Every 2 s it saves state in this order: snapshot the planner, flush the part file, then raise the checkpoint. It has `Pause()` (save, then stop), `Cancel()` (stop, then delete the part file) and finished/failed events that carry a plain reason ("not enough space on D:", "the file changed on the server").
  - On resume without validators, it re-fetches the last 64 written bytes of one segment and compares them with what's on disk.
- **`ResumeState.cs`**: the original URL, final URL, referrer, part path, size, validators and segments. Cookies and auth are never stored. **`TakeoverRules.cs`**: the rule from step 1, plus a check after the probe (a size that was unknown before must now be over N MB). **`FileNames.cs`**: `name (1).ext` when a name is taken.

## UI glue: `src/Dungaw`
- **`Tabs/Downloads.cs`**:
  - `DownloadItem` gets `internal SegmentedDownload? Job`, a `Connections` count for its status ("· 8 connections" while running) and a `Problem` reason. `TogglePause`, `Cancel`, `TryResume` and `Retry` act on the `Job` when there is one, and on the `Operation` otherwise.
  - Engine events are marshalled to the UI with `DispatcherQueue`. The existing `Received` smoothing stays as it is.
  - `DownloadRecord` gains `Profile` and an optional `ResumeState`. Engine records are saved every 2 s while they run, never for private tabs.
  - On `Load()`, an engine record whose part file is still the right size comes back as **Paused** (resumable) instead of Interrupted.
  - On resume after a restart, cookies come from the space's profile: a live core in that profile, or `Pages.WithProfileAsync` (`Pages.cs:1512`). A new `Pages.CookiesForAsync(profile, uri)` does this.
  - On app close, every engine download is paused and its state saved. A private engine download is cancelled and its part file deleted.
  - Put the takeover and engine glue in a new partial file, `Tabs/FastDownloads.cs`, so `Downloads.cs` stays readable.
- **`Tabs/Pages.cs:1113`**: the deferral and takeover flow above, via `Downloads.TryTakeOverAsync(e, tab, core)`.
- **`Panels/DownloadsPanel.xaml(.cs)`**: the same look (quiet, neutral, no accent pills). Status shows the connection count and the problem reason. Right-click adds "Copy download link".
- **`src/Dungaw.Core/Store/Session.cs`**: a new `DownloadPrefs Downloads` on `Settings`, following the `ReaderPrefs` pattern:
  - `Faster` = true;
  - `OnlyOver` = false (All files), with `OverMegabytes` = 20;
  - `Connections` = 8 (1–16);
  - `LimitSpeed` = false, with `LimitMegabytesPerSecond` = 5.
- **`Panels/SettingsPanel.xaml(.cs)`**: a **Downloads** section, wired the usual way (SectionList item, `DownloadsSection`, `SectionInfos`/`Sections`, load in `Open()`, `Changed()`). It has these `SettingCard`s:
  - Faster downloads (toggle);
  - Use for: All files / Files over [N] MB;
  - Connections per download;
  - Limit download speed (toggle + MB/s).

  The note says the limit applies to downloads Dungaw handles itself. A change to the limit takes effect at once on the global `RateLimiter`.
- **`MainWindow.xaml.cs`** (`SetUpPanels` around line 1935): give `Downloads` the settings, the cookie provider and the shutdown hook. The existing ring and notice stay as they are.

## Tests: `tests/Dungaw.Tests` (xunit, method names written as sentences)
- `SegmentPlannerTests`:
  - splitting halves the largest piece on a 4 KiB boundary;
  - a split never cuts into claimed bytes;
  - no split below 512 KiB;
  - resume rejects gaps;
  - a random simulation writes every byte exactly once.
- `ValidatorTests`, `TokenBucketTests`, `FileNamesTests`, `TakeoverRulesTests`.
- `SegmentedDownloadTests`, using a fake `HttpMessageHandler` that serves a random byte array with ranges into a temp folder:
  - the file matches;
  - a flaky server (some requests fail) still gives an identical file;
  - pause and resume from the saved state gives an identical file;
  - an ETag change on resume reports FileChanged;
  - a server that ignores ranges is refused at the probe.

## Verification
1. `dotnet test tests/Dungaw.Tests`: all green.
2. Build and run the app. Download a large public file with a published SHA-256, for example an Ubuntu ISO. Check:
   - status shows 8 connections;
   - it is much faster than with Faster downloads off;
   - `Get-FileHash` matches the published sum.
3. Pause, close Dungaw, reopen: the item is Paused. Resume, let it finish, and the hash still matches.
4. Set a 2 MB/s limit mid-download: the speed settles near 2 MB/s, and turning the limit off speeds it up at once.
5. With "Files over 20 MB", a small file goes through WebView2 as before. A GitHub release asset (it redirects to another host) is taken over. A link whose server ignores ranges falls back to the browser.
6. After a takeover, check that no stray `.crdownload` or placeholder file is left at WebView2's `ResultFilePath`.
7. The downloaded file carries a `Zone.Identifier` stream (`Get-Item file -Stream *`).

## Status
Implemented: the engine in `src/Dungaw.Core/Transfers/` (with `Requester.cs` for the HTTP side), the takeover in `Tabs/FastDownloads.cs` and `Pages.cs`, Settings › Downloads, and the tests.

Checked in the app against a local range server (120 MB, 3 MB/s per connection): the takeover after a redirect, a hash match, `Zone.Identifier`, no `.crdownload` left behind, pause on close and resume after reopening (hash still matches), a server without ranges falling back to the engine, "Files over 20 MB" leaving a small file to the engine, and a 2 MB/s limit (about 58 s for 120 MB). Not checked by hand: changing the limit from Settings while a download runs (the limiter is unit-tested), and a real internet download such as an Ubuntu ISO.

### Second pass: slowness, the disk, and how pieces are shared
After a read of how a mature download manager handles these (ideas only, no code), the engine changed in three ways:
- **Stalls and slow connections.** A connection that goes silent while others still receive reconnects. Silent means at least 2 s, four times its own longest pause, and two first-byte times. Only one connection reconnects at a time, and none does when they all go quiet, because then the line itself dropped. A connection four times slower than its fair share of the best second also reconnects, unless it is about to finish or the disk is what's slow. A free connection with nothing worth splitting takes over what a stalled one hasn't received, so the end of a download no longer waits 30 s for a timeout. All of this is off while a speed limit is set.
- **The disk off the network path.** Reads go into pooled 256 KiB batches that are written in the background, in order; a connection waits only when 64 MiB is waiting for the disk. The disk is flushed and the state saved when a sixteenth of the file (1–64 MiB) is new or 30 s have passed, and only when the flush looks quick (or 60 s have passed), not every 2 s.
- **Sharing.** The file is cut into equal parts at the start and on resume, rather than halved as each connection joins, so no request asks for more than its share. Bytes are claimed a read at a time, and the speed limit is paid before a claim; bytes that aren't kept are refunded. The smallest piece is 64 KiB, and a piece isn't split when its own connection finishes it within two first-byte times. A small file gets one connection per 64 KiB at most.

Checked against the local server with a harness (real sockets and disk): 120 MB at 22.8 MiB/s against a ceiling of about 22.9. With every third connection going silent after 1 MiB, 7.7 s, against 41 s with the slowness handling off. An 8 MiB/s limit gave 8.4 MiB/s, the extra being the first second's burst. Every hash matched. In the app, the takeover asked for exact eighths and the file matched.

**Connecting (`Connector.cs`).** The app's connections used to start about 2 s late. `localhost` resolves to `::1` first, the test server listened only on IPv4, and Windows takes 2.1 s to refuse a connection, while .NET tries a host's addresses strictly one after another. On the internet, an IPv6 address the route doesn't reach would cost each connection its whole 15 s connect timeout. Connections now race the host's addresses the way browsers do (RFC 8305): the families alternate, the next address starts after 250 ms without an answer, the first to connect wins, and the rest of the download goes straight to the address that worked. In the app, the probe and all eight connections now start within a second.

**How it feels.** A download now shows in the list the moment it's clicked, as "Starting…", while Dungaw asks the server whether it can fetch the file itself; if not, the browser's own download carries on in that same row. Dungaw's own downloads show a piece map instead of the plain bar (`Look/PieceBar.cs`): a quiet groove with each piece filling from where it starts, gliding between updates, and dimmed while paused. Checked in the app: the row during a 3 s server check, eight pieces filling, pause and resume, a matching hash, and a server without ranges handed to the browser's own download in one row.
