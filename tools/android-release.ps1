<#
.SYNOPSIS
  Builds, signs and checks Dungaw for Android, and with -Publish puts it on GitHub Releases.

.DESCRIPTION
  The APK is signed with the release key named in android/keystore.properties (kept off git).
  Every update has to be signed with that same key, or Android won't install it over the old one.

  Android releases are tagged android-v1.2.3, apart from the desktop's v1.2.3, and are never
  marked "Latest", so the desktop's download link and its own updates keep pointing at the
  desktop release. The app looks for android-v tags only.

.EXAMPLE
  powershell -File tools/android-release.ps1                          # build and check the current version
.EXAMPLE
  powershell -File tools/android-release.ps1 -Version 1.0.1 -Publish  # bump, build and publish
#>
param(
    [string]$Version,
    [switch]$Publish,
    [string]$NotesFile
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$android = Join-Path $root 'android'
$script = Join-Path $android 'app/build.gradle.kts'

if (-not (Test-Path (Join-Path $android 'keystore.properties'))) {
    throw "android/keystore.properties is missing, so the APK can't be signed with the release key. See android/README.md, Releasing."
}

$text = Get-Content $script -Raw
if ($Version) {
    if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3" }
    $code = [int]([regex]::Match($text, 'versionCode = (\d+)').Groups[1].Value) + 1
    $text = $text -replace 'versionCode = \d+', "versionCode = $code"
    $text = $text -replace 'versionName = "[^"]*"', "versionName = `"$Version`""
    [IO.File]::WriteAllText($script, $text)
    Write-Host "Version $Version (code $code)"
} else {
    $Version = [regex]::Match($text, 'versionName = "([^"]*)"').Groups[1].Value
}

$gradle = if (Get-Command gradle -ErrorAction SilentlyContinue) { 'gradle' } else { Join-Path $android 'gradlew.bat' }
Push-Location $android
try {
    & $gradle :app:testDebugUnitTest :app:assembleRelease --console=plain
    if ($LASTEXITCODE -ne 0) { throw "The build failed." }
} finally {
    Pop-Location
}

$apk = Join-Path $android 'app/build/outputs/apk/release/app-release.apk'
$out = Join-Path $android "app/build/outputs/Dungaw-android-$Version.apk"
Copy-Item $apk $out -Force

# Check the signature is the release key's, not the debug key's.
$sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { Join-Path $env:LOCALAPPDATA 'Android/Sdk' }
$tools = Get-ChildItem (Join-Path $sdk 'build-tools') -Directory | Sort-Object { [version]($_.Name -replace '[^\d.].*$', '') } | Select-Object -Last 1
$certs = & (Join-Path $tools.FullName 'apksigner.bat') verify --print-certs $out
if ($LASTEXITCODE -ne 0) { throw "The APK's signature doesn't verify." }
if ($certs -match 'CN=Android Debug') { throw "The APK is signed with the debug key." }
$size = [math]::Round((Get-Item $out).Length / 1MB, 1)
Write-Host "Built $out ($size MB), signed with the release key."

if ($Publish) {
    $tag = "android-v$Version"
    $notes = if ($NotesFile) { @('--notes-file', $NotesFile) } else { @('--notes', "Dungaw for Android $Version.") }
    $commit = git -C $root rev-parse HEAD
    gh release create $tag $out --target $commit --title "Dungaw for Android $Version" --latest=false @notes
    if ($LASTEXITCODE -ne 0) { throw "Publishing failed." }
    Write-Host "Published $tag."
}
