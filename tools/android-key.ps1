<#
.SYNOPSIS
  Makes Dungaw for Android's release key, once, and names it in android/keystore.properties.

.DESCRIPTION
  You choose the password here; it goes into the key and into android/keystore.properties
  (git ignores both), and nowhere else. Every Android update must be signed with this key,
  so back up the .jks file and the password together. Losing either means people have to
  uninstall Dungaw to update it.

.EXAMPLE
  powershell -File tools/android-key.ps1
#>
param([string]$KeyFile = (Join-Path $HOME 'dungaw-release.jks'))

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$props = Join-Path $root 'android/keystore.properties'

if (Test-Path $props) { throw "android/keystore.properties already exists. Delete it first if you really mean to make a new key." }
if (Test-Path $KeyFile) { throw "$KeyFile already exists. Point keystore.properties at it instead of making a new one." }

$keytool = if (Get-Command keytool -ErrorAction SilentlyContinue) { 'keytool' }
    elseif ($env:JAVA_HOME) { Join-Path $env:JAVA_HOME 'bin/keytool.exe' }
    else { 'C:/Program Files/Android/Android Studio/jbr/bin/keytool.exe' }

function Read-Plain([string]$prompt) {
    $secure = Read-Host $prompt -AsSecureString
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
}

do {
    $pass = Read-Plain 'Choose a password for the key (6 characters or more)'
    $again = Read-Plain 'Type it again'
    if ($pass -ne $again) { Write-Host "They don't match. Try again." }
    elseif ($pass.Length -lt 6) { Write-Host 'It needs at least 6 characters.' }
} until ($pass -eq $again -and $pass.Length -ge 6)

# The password reaches keytool through an environment variable, not the command line.
$env:DUNGAW_KEY_PASS = $pass
try {
    & $keytool -genkeypair -keystore $KeyFile -alias dungaw -keyalg RSA -keysize 4096 -validity 36500 `
        -dname 'CN=Dungaw' -storepass:env DUNGAW_KEY_PASS -keypass:env DUNGAW_KEY_PASS -storetype PKCS12
    if ($LASTEXITCODE -ne 0) { throw 'keytool failed.' }
} finally {
    Remove-Item Env:DUNGAW_KEY_PASS -ErrorAction SilentlyContinue
}

$path = $KeyFile -replace '\\', '/'
[IO.File]::WriteAllText($props, "storeFile=$path`nstorePassword=$pass`nkeyAlias=dungaw`nkeyPassword=$pass`n")
Write-Host ''
Write-Host "Made $KeyFile and android/keystore.properties."
Write-Host 'Back up the .jks file and the password now, somewhere safe and off this PC.'
