Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
!ifndef APP_VERSION
  !define APP_VERSION "1.0.0"
!endif
Name "Eye Healthcare"
OutFile "..\artifacts\EyeHealthcare-Setup.exe"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\EyeHealthcare"
SetCompressor /SOLID zlib
!define MUI_ICON "..\src\EyeHealthcare.App\Eye.ico"
!define MUI_FINISHPAGE_RUN "$INSTDIR\EyeHealthcare.App.exe"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Russian"
!define Key "Software\Microsoft\Windows\CurrentVersion\Uninstall\EyeHealthcare"

!macro CheckRunning
 System::Call 'kernel32::OpenMutexW(i 0x100000,i 0,w "Local\EyeHealthcare") p.r0'
 ${If} $0 != 0
   System::Call 'kernel32::CloseHandle(p r0)'
   MessageBox MB_OK "Сначала завершите Eye Healthcare через меню в трее."
   Abort
 ${EndIf}
!macroend
Function .onInit
 ${IfNot} ${RunningX64}
   MessageBox MB_OK "Требуется 64-разрядная Windows."
   Abort
 ${EndIf}
 !insertmacro CheckRunning
FunctionEnd
Function un.onInit
 !insertmacro CheckRunning
FunctionEnd

Section
 SetOutPath "$INSTDIR"
 File /r "..\artifacts\publish\*"
 WriteUninstaller "$INSTDIR\Uninstall.exe"
 CreateShortcut "$SMPROGRAMS\Eye Healthcare.lnk" "$INSTDIR\EyeHealthcare.App.exe"
 WriteRegStr HKCU "${Key}" "DisplayName" "Eye Healthcare"
 WriteRegStr HKCU "${Key}" "DisplayVersion" "${APP_VERSION}"
 WriteRegStr HKCU "${Key}" "DisplayIcon" "$INSTDIR\EyeHealthcare.App.exe"
 WriteRegStr HKCU "${Key}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
SectionEnd

Section "Uninstall"
 DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "EyeHealthcare"
 DeleteRegKey HKCU "${Key}"
 Delete "$SMPROGRAMS\Eye Healthcare.lnk"
 !include "..\artifacts\remove.nsh"
 Delete "$INSTDIR\Uninstall.exe"
 RMDir "$INSTDIR"
SectionEnd
