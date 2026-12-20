# Builds Dungaw's installer, and with -Publish puts it on GitHub Releases, where
# installed copies find it the next time they open.
#
#   powershell -File tools/release.ps1                  # build the version in Directory.Build.props
#   powershell -File tools/release.ps1 -Version 0.2.0   # bump the version, then build
#   powershell -File tools/release.ps1 -Version 0.2.0 -Publish
#
# The tests run first: if one fails, nothing is bumped, built or published.
#
# Output in artifacts/releases:
#   DungawBrowser-win-Setup.exe     Velopack's installer (per user, no admin prompt)
#   Dungaw-Setup.exe                the same, in a small NSIS installer (tools/installer.nsi)
#   DungawBrowser-win-Portable.zip  runs without installing (doesn't update itself)
#   *.nupkg, releases.win.json      what the updater downloads; upload them all
#
# Dungaw-Setup.exe needs NSIS's makensis, on PATH or in %LOCALAPPDATA%\tauri\NSIS.
#
# With a code-signing certificate, -SignTemplate signs what's built: it is handed
# to vpk (--signTemplate) and used on Dungaw-Setup.exe too, with {{file}} standing
# for the file, as vpk has it. For example:
#   -SignTemplate 'signtool sign /fd sha256 /tr http://timestamp.digicert.com /td sha256 /a {{file}}'
#
# Publishing uses your GitHub login from the gh CLI (gh auth login).
param(
    [string]$Version,
    [switch]$Publish,
    [string]$Notes,
    [string]$SignTemplate
)
$ErrorActionPreference = 'Stop'

$root = (Resolve-Path "$PSScriptRoot\..").Path
$repo = 'https://github.com/jaysix06/dungaw'   # also in src/Dungaw/Updates/Updater.cs
$packId = 'DungawBrowser'                      # installs to %LOCALAPPDATA%\DungawBrowser, apart from the data folder
$props = Join-Path $root 'Directory.Build.props'
$publishDir = Join-Path $root 'artifacts\publish'
$releasesDir = Join-Path $root 'artifacts\releases'

[xml]$xml = Get-Content $props
$group = $xml.Project.PropertyGroup
if ($Version -and $Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3, not '$Version'." }

Write-Host 'Running the tests'
dotnet test (Join-Path $root 'tests\Dungaw.Tests') --nologo -v quiet
if ($LASTEXITCODE) { throw 'The tests failed, so nothing was built or published.' }

if ($Version) {
    if ($group.Version -ne $Version) {
        $group.Version = $Version
        $xml.Save($props)
        $manifest = Join-Path $root 'src\Dungaw\app.manifest'
        (Get-Content $manifest -Raw) -replace 'assemblyIdentity version="[\d.]+"', "assemblyIdentity version=`"$Version.0`"" |
            Set-Content $manifest -NoNewline -Encoding utf8
        Write-Host "Version is now $Version (Directory.Build.props, app.manifest)."
    }
} else {
    $Version = $group.Version
}
Write-Host "Building Dungaw $Version"

# The version's notes in src\Dungaw\ReleaseNotes.json are the "What's new" card shown
# after the update; unless -Notes is given, they're the release's notes on GitHub too.
$notesJson = Join-Path $root 'src\Dungaw\ReleaseNotes.json'
# In brackets: Windows PowerShell's ConvertFrom-Json passes the whole array on as
# one item, which let every version's notes through to the release.
$entry = ((Get-Content $notesJson -Encoding utf8 | Where-Object { $_ -notmatch '^\s*//' }) -join "`n" |
    ConvertFrom-Json) | Where-Object { $_.version -eq $Version } | Select-Object -First 1
if (-not $entry) {
    Write-Warning "No notes for $Version in src\Dungaw\ReleaseNotes.json: nothing will show in What's new after this update."
} elseif (-not $Notes) {
    $md = @()
    foreach ($part in @(@('Added', $entry.added), @('Changed', $entry.changed), @('Optimized', $entry.optimized))) {
        if (-not $part[1]) { continue }
        $md += "### $($part[0])"
        $md += @($part[1] | ForEach-Object { "- $_" })
        $md += ''
    }
    New-Item -ItemType Directory -Force (Join-Path $root 'artifacts') | Out-Null
    $Notes = Join-Path $root "artifacts\notes-$Version.md"
    Set-Content $Notes ($md -join "`n") -Encoding utf8
    Write-Host "Release notes: $Notes"
}

# The app is compiled to native code ahead of time (PublishAot in Dungaw.csproj),
# which needs Visual Studio's C++ tools ("Desktop development with C++"); the
# build finds them through vswhere, which lives in the Visual Studio Installer folder.
$installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if (-not (Test-Path (Join-Path $installer 'vswhere.exe'))) { throw 'Visual Studio with its C++ tools is needed to build a release (see Dungaw.csproj, PublishAot).' }
$env:PATH = "$env:PATH;$installer"

if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
dotnet publish (Join-Path $root 'src\Dungaw\Dungaw.csproj') -c Release -p:Platform=x64 -o $publishDir
if ($LASTEXITCODE) { throw 'dotnet publish failed.' }

Push-Location $root
try {
    dotnet tool restore | Out-Null
    if ($LASTEXITCODE) { throw 'dotnet tool restore failed.' }

    $token = $null
    if ($Publish) {
        $token = (gh auth token).Trim()
        if (-not $token) { throw 'Not logged in to GitHub: run gh auth login.' }
        # The last release, so this one can include a small delta update from it.
        dotnet vpk download github --repoUrl $repo --token $token -o $releasesDir
        if ($LASTEXITCODE) { Write-Host 'No earlier release to diff against (fine for the first one).' }
    }

    $pack = @('vpk', 'pack', '--runtime', 'win-x64', '--packId', $packId, '--packVersion', $Version, '--packDir', $publishDir,
        '--mainExe', 'Dungaw.exe', '--packTitle', 'Dungaw', '--packAuthors', $group.Authors,
        '--icon', (Join-Path $root 'src\Dungaw\Assets\Dungaw.ico'), '-o', $releasesDir)
    if ($Notes) { $pack += @('--releaseNotes', (Resolve-Path $Notes).Path) }
    if ($SignTemplate) { $pack += @('--signTemplate', $SignTemplate) }
    dotnet @pack
    if ($LASTEXITCODE) { throw 'vpk pack failed.' }

    # Velopack's Setup, in a small NSIS installer: Velopack still installs and updates.
    $makensis = (Get-Command makensis -ErrorAction SilentlyContinue).Source
    if (-not $makensis) {
        $tauri = Join-Path $env:LOCALAPPDATA 'tauri\NSIS\makensis.exe'
        if (Test-Path $tauri) { $makensis = $tauri }
    }
    if (-not $makensis) { throw "NSIS's makensis isn't on PATH or in %LOCALAPPDATA%\tauri\NSIS: install NSIS (https://nsis.sourceforge.io) to build Dungaw-Setup.exe." }
    $nsisSetup = Join-Path $releasesDir 'Dungaw-Setup.exe'
    & $makensis /V2 "/DVERSION=$Version" "/DPUBLISHER=$($group.Authors)" `
        "/DVELOPACK_SETUP=$(Join-Path $releasesDir "$packId-win-Setup.exe")" `
        "/DICON=$(Join-Path $root 'src\Dungaw\Assets\Dungaw.ico')" "/DOUTFILE=$nsisSetup" `
        (Join-Path $root 'tools\installer.nsi')
    if ($LASTEXITCODE) { throw 'makensis failed.' }
    if ($SignTemplate) {
        cmd /c ($SignTemplate.Replace('{{file}}', "`"$nsisSetup`""))
        if ($LASTEXITCODE) { throw 'Signing Dungaw-Setup.exe failed.' }
    }

    if ($Publish) {
        dotnet vpk upload github --repoUrl $repo --token $token -o $releasesDir --publish `
            --releaseName "Dungaw $Version" --tag "v$Version"
        if ($LASTEXITCODE) { throw 'Upload to GitHub failed.' }
        gh release upload "v$Version" $nsisSetup --repo ($repo -replace '^https://github.com/', '') --clobber
        if ($LASTEXITCODE) { throw 'Uploading Dungaw-Setup.exe to the release failed.' }
        Write-Host "Published: $repo/releases/tag/v$Version"
    }
} finally {
    Pop-Location
}

Write-Host "Installers: $releasesDir\$packId-win-Setup.exe and $releasesDir\Dungaw-Setup.exe"
