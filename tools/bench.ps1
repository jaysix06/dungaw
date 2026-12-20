<#
  Measures Dungaw beside other browsers on this PC, the same way for each, and
  writes site/data/bench.json for the website's comparison.

  For each browser installed here:
    - App size: the installed program on disk. For Chromium browsers, the current
      version folder and the files beside it, not older version folders or user data.
    - Memory: "Working set (private)" (what Task Manager shows as Memory), summed over
      the browser's whole process tree, with 10 sites open as tabs, averaged over a minute.
    - Idle CPU: the share of the whole CPU the same process tree used over that minute,
      with nobody touching it.

  Every browser runs in a fresh, separate profile with its default settings, so your
  own browsers and their data aren't touched. One warm-up launch first (so first-run
  downloads, like filter lists, are done), then $Runs runs; the median is kept.

    powershell -File tools/bench.ps1
    powershell -File tools/bench.ps1 -Runs 1 -Only Dungaw,Chrome

  Dungaw is the installed copy unless -DungawExe names another: the Dungaw.exe in the
  "current" folder of a release's Portable.zip, say. Unzip that folder alone: with
  Update.exe beside it, Dungaw takes it for an installed copy and registers it as a browser.
#>
param(
    [int]$Runs = 3,
    [int]$OpenGapSec = 4,
    [int]$SettleSec = 30,
    [int]$SampleSec = 60,
    [int]$WarmupSec = 90,
    [string[]]$Only,
    [string]$DungawExe = "$env:LOCALAPPDATA\DungawBrowser\current\Dungaw.exe",
    [string]$Out = (Join-Path $PSScriptRoot '..\site\data\bench.json')
)

$ErrorActionPreference = 'Stop'
# With powershell -File, "-Only Dungaw,Chrome" arrives as one string.
if ($Only) { $Only = @($Only | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }

# The last site is the one in front while measuring: a plain article, so idle CPU
# is the browser's and not a page's animation.
$Sites = @(
    'https://www.youtube.com/',
    'https://github.com/',
    'https://www.reddit.com/',
    'https://www.nytimes.com/',
    'https://www.amazon.com/',
    'https://www.theverge.com/',
    'https://developer.mozilla.org/en-US/docs/Web/JavaScript',
    'https://stackoverflow.com/questions',
    'https://news.ycombinator.com/',
    'https://en.wikipedia.org/wiki/Window'
)

$local = $env:LOCALAPPDATA
$Browsers = @(
    @{ Name = 'Dungaw'; Kind = 'dungaw';   Exe = $DungawExe },
    @{ Name = 'Chrome'; Kind = 'chromium'; Exe = "$env:ProgramFiles\Google\Chrome\Application\chrome.exe" },
    @{ Name = 'Brave';  Kind = 'chromium'; Exe = "$env:ProgramFiles\BraveSoftware\Brave-Browser\Application\brave.exe" },
    @{ Name = 'Helium'; Kind = 'chromium'; Exe = "$local\imput\Helium\Application\chrome.exe" },
    @{ Name = 'Edge';   Kind = 'chromium'; Exe = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe" }
)
# Per-user installs of the Chromium browsers, where the machine-wide one isn't there.
$alt = @{
    Chrome = "$local\Google\Chrome\Application\chrome.exe"
    Brave  = "$local\BraveSoftware\Brave-Browser\Application\brave.exe"
    Edge   = "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe"
}
foreach ($b in $Browsers) {
    if (-not (Test-Path $b.Exe) -and $alt.ContainsKey($b.Name) -and (Test-Path $alt[$b.Name])) { $b.Exe = $alt[$b.Name] }
}

$cores = [Environment]::ProcessorCount
$benchRoot = Join-Path $env:TEMP 'dungaw-bench'

function Write-Step($text) { Write-Host ("[{0:HH:mm:ss}] {1}" -f (Get-Date), $text) }

function Get-FolderBytes($path) {
    if (-not (Test-Path $path)) { return 0 }
    $sum = (Get-ChildItem -LiteralPath $path -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
    if ($sum) { [double]$sum } else { 0 }
}

function Get-InstalledBytes($b) {
    $appDir = Split-Path $b.Exe
    if ($b.Kind -eq 'dungaw') { return Get-FolderBytes $appDir }
    # Chromium layout: Application\<exe>, Application\<version>\..., maybe older <version> folders.
    # The newest version folder is the one in use.
    $version = Get-ChildItem -LiteralPath $appDir -Directory | Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } | Select-Object -Last 1 -ExpandProperty Name
    $total = 0.0
    foreach ($item in Get-ChildItem -LiteralPath $appDir -Force) {
        if ($item.PSIsContainer) {
            if ($item.Name -match '^\d+\.\d+\.\d+\.\d+$' -and $item.Name -ne $version) { continue }  # an older version
            if ($item.Name -eq 'SetupMetrics') { continue }
            $total += Get-FolderBytes $item.FullName
        } elseif ($item.Extension -ne '.log') {
            $total += $item.Length
        }
    }
    $total
}

function Get-Tree([int]$rootId) {
    $all = Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId
    $children = @{}
    foreach ($p in $all) {
        $parent = [int]$p.ParentProcessId
        if (-not $children.ContainsKey($parent)) { $children[$parent] = New-Object System.Collections.ArrayList }
        [void]$children[$parent].Add([int]$p.ProcessId)
    }
    $alive = @{}; foreach ($p in $all) { $alive[[int]$p.ProcessId] = $true }
    $ids = New-Object System.Collections.ArrayList
    if (-not $alive.ContainsKey($rootId)) { return ,$ids }
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue($rootId)
    while ($queue.Count) {
        $id = $queue.Dequeue()
        [void]$ids.Add($id)
        if ($children.ContainsKey($id)) { foreach ($c in $children[$id]) { $queue.Enqueue($c) } }
    }
    ,$ids
}

function Get-PrivateWorkingSet($ids) {
    $set = @{}; foreach ($i in $ids) { $set[[int]$i] = $true }
    $sum = 0.0
    foreach ($p in Get-CimInstance Win32_PerfRawData_PerfProc_Process -Property IDProcess, WorkingSetPrivate) {
        if ($set.ContainsKey([int]$p.IDProcess)) { $sum += [double]$p.WorkingSetPrivate }
    }
    $sum
}

function Get-CpuTimes($ids) {
    $times = @{}
    foreach ($i in $ids) {
        try { $times[[int]$i] = (Get-Process -Id $i -ErrorAction Stop).TotalProcessorTime.TotalMilliseconds } catch { }
    }
    $times
}

function Start-Browser($b, [string]$url, [string]$profile) {
    # No address: the browser's own new tab (Dungaw: a blank tab; Chromium: its New Tab page).
    if ($b.Kind -eq 'dungaw') {
        $env:DUNGAW_PROFILE = 'bench'
        try {
            if ($url) { return Start-Process -FilePath $b.Exe -ArgumentList $url -PassThru }
            return Start-Process -FilePath $b.Exe -PassThru
        } finally { Remove-Item Env:DUNGAW_PROFILE }
    }
    $argList = @("--user-data-dir=`"$profile`"", '--no-first-run', '--no-default-browser-check')
    if ($url) { $argList += $url }
    Start-Process -FilePath $b.Exe -ArgumentList $argList -PassThru
}

function Reset-Profile($b, [string]$profile, [switch]$KeepWarm) {
    if ($b.Kind -eq 'dungaw') {
        $dir = Join-Path $local 'Dungaw-bench'
        if (-not $KeepWarm) {
            if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
            New-Item -ItemType Directory -Force $dir | Out-Null
            # Past the welcome (whichever is the newest) and What's new, which would cover the
            # page and animate; everything else at its defaults (blocker on, Standard lists).
            $seen = ((Get-Item $b.Exe).VersionInfo.ProductVersion -split '\+')[0]
            Set-Content -LiteralPath (Join-Path $dir 'settings.json') -Encoding ascii `
                -Value "{`"welcomed`": true, `"welcomeSeen`": 999, `"seenVersion`": `"$seen`"}"
        } else {
            # Keep the downloaded lists and engine cache; drop last run's tabs.
            Remove-Item (Join-Path $dir 'session*.json') -Force -ErrorAction SilentlyContinue
        }
        return
    }
    if (-not $KeepWarm) {
        if (Test-Path $profile) { Remove-Item $profile -Recurse -Force }
        New-Item -ItemType Directory -Force $profile | Out-Null
    } else {
        foreach ($d in 'Default\Sessions', 'Default\Current Session', 'Default\Current Tabs', 'Default\Last Session', 'Default\Last Tabs') {
            Remove-Item (Join-Path $profile $d) -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

function Stop-Browser([int]$rootId) {
    $ids = Get-Tree $rootId
    foreach ($i in $ids) {
        try { $p = Get-Process -Id $i -ErrorAction Stop; if ($p.MainWindowHandle -ne 0) { [void]$p.CloseMainWindow() } } catch { }
    }
    $deadline = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $deadline) {
        if ((Get-Tree $rootId).Count -eq 0) { break }
        Start-Sleep -Milliseconds 500
    }
    foreach ($i in (Get-Tree $rootId)) { Stop-Process -Id $i -Force -ErrorAction SilentlyContinue }
    foreach ($i in $ids) { Stop-Process -Id $i -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 6
}

# Starts the browser's first window and makes sure it stayed. Right after a close,
# Dungaw's one-window check can still see the copy that just quit, hand over to it
# and exit; wait and try again.
function Start-Root($b, [string]$url, [string]$profile) {
    for ($try = 1; $try -le 5; $try++) {
        $root = Start-Browser $b $url $profile
        Start-Sleep -Seconds 4
        if ((Get-Tree $root.Id).Count -gt 0) { return $root }
        Write-Step "  $($b.Name) didn't stay open (try $try); waiting"
        Start-Sleep -Seconds (5 * $try)
    }
    throw "$($b.Name) wouldn't stay open."
}

# Memory and CPU of a running browser's process tree over $seconds, then closes it. For
# Dungaw, its own process's share too (appMemoryMB, appIdleCpu): the rest is WebView2's.
function Measure-Tree($b, $root, [int]$seconds) {
    if ((Get-Tree $root.Id).Count -eq 0) { throw "$($b.Name) exited before it could be measured." }
    $ids = Get-Tree $root.Id
    $cpuStart = Get-CpuTimes $ids
    $lastCpu = @{} + $cpuStart
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $mem = New-Object System.Collections.ArrayList
    $appMem = New-Object System.Collections.ArrayList
    while ($clock.Elapsed.TotalSeconds -lt $seconds) {
        $ids = Get-Tree $root.Id
        [void]$mem.Add((Get-PrivateWorkingSet $ids))
        if ($b.Kind -eq 'dungaw') { [void]$appMem.Add((Get-PrivateWorkingSet @($root.Id))) }
        $now = Get-CpuTimes $ids
        foreach ($k in $now.Keys) {
            if (-not $cpuStart.ContainsKey($k)) { $cpuStart[$k] = 0 }   # started during the sample
            $lastCpu[$k] = $now[$k]
        }
        Start-Sleep -Seconds 5
    }
    $wallMs = $clock.Elapsed.TotalMilliseconds
    $cpuMs = 0.0
    foreach ($k in $lastCpu.Keys) { $cpuMs += [math]::Max(0, $lastCpu[$k] - $cpuStart[$k]) }
    $result = [ordered]@{
        memoryMB  = [math]::Round((($mem | Measure-Object -Average).Average) / 1MB, 0)
        idleCpu   = [math]::Round(100 * $cpuMs / ($wallMs * $cores), 2)
        processes = $ids.Count
    }
    if ($b.Kind -eq 'dungaw') {
        $result.appMemoryMB = [math]::Round((($appMem | Measure-Object -Average).Average) / 1MB, 0)
        $result.appIdleCpu = [math]::Round(100 * ($lastCpu[[int]$root.Id] - $cpuStart[[int]$root.Id]) / ($wallMs * $cores), 2)
    }
    Stop-Browser $root.Id
    $result
}

# Ten sites opened one after another as tabs, the last one in front.
function Measure-Sites($b, [string]$profile) {
    $root = Start-Root $b $Sites[0] $profile
    for ($i = 1; $i -lt $Sites.Count; $i++) {
        [void](Start-Browser $b $Sites[$i] $profile)
        Start-Sleep -Seconds $OpenGapSec
    }
    Start-Sleep -Seconds $SettleSec
    Measure-Tree $b $root $SampleSec
}

# Just opened, with its own new tab and nothing else.
function Measure-Blank($b, [string]$profile) {
    $root = Start-Root $b $null $profile
    Start-Sleep -Seconds $SettleSec
    Measure-Tree $b $root ([math]::Max(30, [int]($SampleSec / 2)))
}

function Get-Median($values) {
    $s = @($values | Sort-Object)
    if ($s.Count -eq 0) { return $null }
    if ($s.Count % 2) { return $s[[int][math]::Floor($s.Count / 2)] }
    ($s[$s.Count / 2 - 1] + $s[$s.Count / 2]) / 2
}

New-Item -ItemType Directory -Force $benchRoot | Out-Null
$results = New-Object System.Collections.ArrayList
$missing = New-Object System.Collections.ArrayList

foreach ($b in $Browsers) {
    if ($Only -and ($Only -notcontains $b.Name)) { continue }
    if (-not (Test-Path $b.Exe)) { Write-Step "$($b.Name): not installed, skipped"; [void]$missing.Add($b.Name); continue }

    $profile = Join-Path $benchRoot $b.Name
    $version = ((Get-Item $b.Exe).VersionInfo.ProductVersion -split '\+')[0]
    Write-Step "$($b.Name) $version"

    Reset-Profile $b $profile
    Write-Step "  warm-up"
    $warm = Start-Root $b $Sites[-1] $profile
    Start-Sleep -Seconds $WarmupSec
    Stop-Browser $warm.Id

    $runResults = New-Object System.Collections.ArrayList
    for ($r = 1; $r -le $Runs; $r++) {
        Reset-Profile $b $profile -KeepWarm
        try { $m = Measure-Sites $b $profile }
        catch { Write-Step "  $($_.Exception.Message) Trying the run again."; Start-Sleep -Seconds 10; Reset-Profile $b $profile -KeepWarm; $m = Measure-Sites $b $profile }
        Write-Step ("  run {0}, 10 sites: {1} MB, {2}% CPU, {3} processes" -f $r, $m.memoryMB, $m.idleCpu, $m.processes)
        Reset-Profile $b $profile -KeepWarm
        try { $blank = Measure-Blank $b $profile }
        catch { Write-Step "  $($_.Exception.Message) Trying again."; Start-Sleep -Seconds 10; Reset-Profile $b $profile -KeepWarm; $blank = Measure-Blank $b $profile }
        Write-Step ("  run {0}, new tab: {1} MB, {2}% CPU, {3} processes" -f $r, $blank.memoryMB, $blank.idleCpu, $blank.processes)
        $m.blankMemoryMB = $blank.memoryMB
        $m.blankIdleCpu = $blank.idleCpu
        [void]$runResults.Add($m)
    }

    $entry = [ordered]@{
        name        = $b.Name
        version     = $version
        installedMB = [math]::Round((Get-InstalledBytes $b) / 1MB, 0)
        memoryMB    = Get-Median ($runResults | ForEach-Object { $_.memoryMB })
        idleCpu     = Get-Median ($runResults | ForEach-Object { $_.idleCpu })
        blankMemoryMB = Get-Median ($runResults | ForEach-Object { $_.blankMemoryMB })
        blankIdleCpu  = Get-Median ($runResults | ForEach-Object { $_.blankIdleCpu })
        runs        = @($runResults)
    }
    if ($b.Kind -eq 'dungaw') {
        $entry.appMemoryMB = Get-Median ($runResults | ForEach-Object { $_.appMemoryMB })
        $entry.appIdleCpu = Get-Median ($runResults | ForEach-Object { $_.appIdleCpu })
        $setup = Join-Path $PSScriptRoot '..\artifacts\releases\DungawBrowser-win-Setup.exe'
        if (Test-Path $setup) { $entry.downloadMB = [math]::Round((Get-Item $setup).Length / 1MB, 0) }
        $delta = Get-ChildItem (Join-Path $PSScriptRoot '..\artifacts\releases') -Filter '*-delta.nupkg' -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime | Select-Object -Last 1
        if ($delta) { $entry.updateMB = [math]::Round($delta.Length / 1MB, 1) }
    }
    [void]$results.Add($entry)
}

# Clean up the temporary profiles.
Remove-Item $benchRoot -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $local 'Dungaw-bench') -Recurse -Force -ErrorAction SilentlyContinue

$cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name.Trim()
$ram = [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB, 0)
$os = Get-CimInstance Win32_OperatingSystem

$report = [ordered]@{
    date     = (Get-Date).ToString('yyyy-MM-dd')
    machine  = [ordered]@{ cpu = $cpu; threads = $cores; ramGB = $ram; windows = "$($os.Caption) $($os.BuildNumber)" }
    method   = [ordered]@{
        runs = $Runs; openGapSec = $OpenGapSec; settleSec = $SettleSec; sampleSec = $SampleSec
        memory = 'Working set (private), summed over the browser''s process tree, averaged every 5 s'
        idleCpu = 'Share of the whole CPU used by the same process tree over the sample, with no input'
        installed = 'Installed program on disk; for Chromium browsers the current version only'
        blank = 'The same, just opened with the browser''s own new tab and nothing else'
        profiles = 'Fresh profile, default settings, after one warm-up launch'
    }
    sites    = $Sites
    browsers = @($results)
    missing  = @($missing)
}

$outDir = Split-Path $Out
New-Item -ItemType Directory -Force $outDir | Out-Null
$json = $report | ConvertTo-Json -Depth 6
$json | Set-Content -LiteralPath $Out -Encoding utf8
# The page reads it as a script too, so it also works opened straight from disk.
"window.DUNGAW_BENCH = $json;" | Set-Content -LiteralPath ([IO.Path]::ChangeExtension($Out, '.js')) -Encoding utf8
Write-Step "Wrote $((Resolve-Path $Out).Path) and bench.js"
