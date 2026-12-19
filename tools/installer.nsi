; Dungaw-Setup.exe: a small per-user installer in front of Velopack's own Setup.
;
; It carries Velopack's Setup.exe, runs it without its window (--silent), then
; offers to open Dungaw. Velopack still does the real work: where Dungaw goes
; (%LOCALAPPDATA%\DungawBrowser), its shortcuts, its uninstall entry, Windows'
; list of browsers and the updates after, so an install made this way is the
; same as one made by Velopack's Setup, and copies already installed are untouched.
;
; tools/release.ps1 builds it after vpk pack:
;   makensis /DVERSION=1.2.3 /DPUBLISHER=name /DVELOPACK_SETUP=...\DungawBrowser-win-Setup.exe
;            /DICON=...\Dungaw.ico /DOUTFILE=...\Dungaw-Setup.exe tools\installer.nsi

Unicode true
ManifestDPIAware true

!ifndef VERSION | PUBLISHER | VELOPACK_SETUP | ICON | OUTFILE
  !error "Give VERSION, PUBLISHER, VELOPACK_SETUP, ICON and OUTFILE with /D (see the top of this file)."
!endif

Name "Dungaw"
Caption "Dungaw ${VERSION}"
OutFile "${OUTFILE}"
; Per user, as Velopack installs: no administrator prompt.
RequestExecutionLevel user
SetCompressor /SOLID lzma
ShowInstDetails nevershow
BrandingText "Dungaw ${VERSION}"

VIProductVersion "${VERSION}.0"
VIFileVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Dungaw"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "FileDescription" "Dungaw installer"
VIAddVersionKey "CompanyName" "${PUBLISHER}"
VIAddVersionKey "LegalCopyright" "Copyright (c) 2026 ${PUBLISHER}"
VIAddVersionKey "OriginalFilename" "Dungaw-Setup.exe"

!include "MUI2.nsh"
!include "LogicLib.nsh"

!define MUI_ICON "${ICON}"
!define MUI_INSTFILESPAGE_COLORS "000000 FFFFFF"
!define MUI_FINISHPAGE_TITLE "Dungaw is installed"
!define MUI_FINISHPAGE_TEXT "It's in the Start menu and on the desktop, and it updates itself from now on."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Open Dungaw"
!define MUI_FINISHPAGE_RUN_FUNCTION OpenDungaw
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_LANGUAGE "English"

Section "Dungaw"
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File "/oname=DungawVelopackSetup.exe" "${VELOPACK_SETUP}"
  DetailPrint "Installing Dungaw ${VERSION}…"
  ExecWait '"$PLUGINSDIR\DungawVelopackSetup.exe" --silent' $0
  ${If} $0 != 0
    MessageBox MB_ICONSTOP "Dungaw couldn't be installed (Velopack's Setup ended with $0). Its log is in %LOCALAPPDATA%\DungawBrowser."
    Abort
  ${EndIf}
  SetOutPath "$TEMP"
SectionEnd

Function OpenDungaw
  ; Where Velopack puts it; already running is fine (it hands over to the open window).
  ${If} ${FileExists} "$LOCALAPPDATA\DungawBrowser\current\Dungaw.exe"
    Exec '"$LOCALAPPDATA\DungawBrowser\current\Dungaw.exe"'
  ${EndIf}
FunctionEnd
