; Sill's setup program. package.ps1 builds it, after build.ps1 has filled app\.
; Installs for the current user only, like Chrome: no administrator rights and no questions.
Unicode true
!include "MUI2.nsh"
!include "x64.nsh"

!ifndef VERSION
  !error "Run package.ps1, which passes the version in"
!endif

!define UNINSTALL "Software\Microsoft\Windows\CurrentVersion\Uninstall\Sill"
!define CLIENT "Software\Clients\StartMenuInternet\Sill"
!define WEBVIEW "Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"

Name "Sill"
OutFile "dist\Sill-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\Sill"   ; not where Sill keeps your data
RequestExecutionLevel user
SetCompressor /SOLID lzma
ManifestDPIAware true
ShowInstDetails nevershow
ShowUninstDetails nevershow
AutoCloseWindow true
BrandingText "Sill ${VERSION}"

VIProductVersion "${FULLVERSION}"
VIAddVersionKey "ProductName" "Sill"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "FileDescription" "Sill setup"
VIAddVersionKey "CompanyName" "Sill"
VIAddVersionKey "LegalCopyright" "MIT License"

!define MUI_ICON "sill.ico"
!define MUI_UNICON "sill.ico"
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

; Sill holds this mutex while it is open, and its files cannot be replaced then
!macro WaitUntilClosed
  again:
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "SillBrowser") p .r0'
  ${If} $0 P<> 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_RETRYCANCEL|MB_ICONINFORMATION "Close Sill, then press Retry." /SD IDCANCEL IDRETRY again
    Abort
  ${EndIf}
!macroend

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "Sill needs 64-bit Windows." /SD IDOK
    Abort
  ${EndIf}
  !insertmacro WaitUntilClosed
FunctionEnd

Section "Sill"
  SetOutPath "$INSTDIR"
  File /r "app\*.*"
  File "LICENSE"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateShortcut "$SMPROGRAMS\Sill.lnk" "$INSTDIR\Sill.exe"
  CreateShortcut "$DESKTOP\Sill.lnk" "$INSTDIR\Sill.exe"

  ; the entry under Settings, Apps, Installed apps
  WriteRegStr HKCU "${UNINSTALL}" "DisplayName" "Sill"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL}" "Publisher" "Sill"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayIcon" "$INSTDIR\Sill.exe,0"
  WriteRegStr HKCU "${UNINSTALL}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINSTALL}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTALL}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL}" "NoRepair" 1
  SectionGetSize 0 $0
  WriteRegDWORD HKCU "${UNINSTALL}" "EstimatedSize" $0
SectionEnd

Function .onInstSuccess
  IfSilent done
  ; Windows 11 has the web engine already; some older PCs do not
  ReadRegStr $0 HKLM "SOFTWARE\${WEBVIEW}" "pv"
  ${If} $0 == ""
    ReadRegStr $0 HKCU "Software\${WEBVIEW}" "pv"
  ${EndIf}
  ${If} $0 == ""
    MessageBox MB_YESNO|MB_ICONINFORMATION "Sill needs the Microsoft Edge WebView2 Runtime, which this PC does not have. Open the download page?" IDNO done
    ExecShell "open" "https://developer.microsoft.com/microsoft-edge/webview2/"
    Goto done
  ${EndIf}
  Exec '"$INSTDIR\Sill.exe"'
  done:
FunctionEnd

Function un.onInit
  !insertmacro WaitUntilClosed
FunctionEnd

; Bookmarks, history and settings (%LOCALAPPDATA%\Sill) are left alone.
Section "Uninstall"
  !include "dist\uninstall-files.nsh"   ; written by package.ps1
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"   ; only if nothing else was put there

  Delete "$SMPROGRAMS\Sill.lnk"
  Delete "$DESKTOP\Sill.lnk"
  DeleteRegKey HKCU "${UNINSTALL}"

  ; take Sill out of Windows' browser list, unless it was offered from another copy
  ReadRegStr $0 HKCU "${CLIENT}\shell\open\command" ""
  ${If} $0 == '"$INSTDIR\Sill.exe"'
    DeleteRegValue HKCU "Software\RegisteredApplications" "Sill"
    DeleteRegKey HKCU "${CLIENT}"
    DeleteRegKey HKCU "Software\Classes\SillURL"
    DeleteRegKey HKCU "Software\Classes\SillHTML"
  ${EndIf}
SectionEnd
