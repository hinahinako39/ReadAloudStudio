Unicode true
RequestExecutionLevel user
ManifestSupportedOS all
CRCCheck force
SetCompressor zlib
AllowSkipFiles off

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "payload.nsh"

!getdllversion "payload\ReadAloudStudio.exe" STEFN_
!define VERSION "${STEFN_1}.${STEFN_2}.${STEFN_3}"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\Stefn"
!define SHORTCUT "$SMPROGRAMS\Stefn.lnk"
Name "Stefn"
OutFile "Stefn-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\Stefn"
InstallDirRegKey HKCU "${ARP}" "InstallLocation"
BrandingText "Stefn"
VIProductVersion "${VERSION}.${STEFN_4}"
VIAddVersionKey /LANG=1033 "ProductName" "Stefn"
VIAddVersionKey /LANG=1033 "FileDescription" "Stefn Setup"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Stefn contributors"
AutoCloseWindow true
ShowInstDetails nevershow
ShowUninstDetails nevershow

!define MUI_ICON "stefn.ico"
!define MUI_UNICON "stefn.ico"
!define MUI_PAGE_HEADER_TEXT "$(SetupTitle)"
!define MUI_PAGE_HEADER_SUBTEXT "$(SetupSubtitle)"
!define MUI_DIRECTORYPAGE_TEXT_TOP "$(SetupInstructions)"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "SimpChinese"

LangString SetupTitle ${LANG_ENGLISH} "Install Stefn"
LangString SetupTitle ${LANG_SIMPCHINESE} "安装 Stefn"
LangString SetupSubtitle ${LANG_ENGLISH} "Pronunciation practice on your computer"
LangString SetupSubtitle ${LANG_SIMPCHINESE} "在你的电脑上练习英语发音"
LangString SetupInstructions ${LANG_ENGLISH} "Click Install to add Stefn to your Start menu. Stefn will open and guide you through speech setup."
LangString SetupInstructions ${LANG_SIMPCHINESE} "点「安装」即可。完成后 Stefn 会自动打开，带你准备语音组件。以后可以从开始菜单打开 Stefn。"
LangString SetupSystem ${LANG_ENGLISH} "Stefn requires 64-bit Windows."
LangString SetupSystem ${LANG_SIMPCHINESE} "Stefn 需要 64 位 Windows。"
LangString SetupBusy ${LANG_ENGLISH} "Another Stefn setup or uninstall is already running."
LangString SetupBusy ${LANG_SIMPCHINESE} "另一个 Stefn 安装或卸载程序正在运行。"
LangString SetupFailed ${LANG_ENGLISH} "Setup could not finish. Close Stefn, check the available space and make sure you can write to the selected folder. Then run setup again."
LangString SetupFailed ${LANG_SIMPCHINESE} "安装未能完成。请关闭 Stefn，检查剩余空间及所选文件夹的写入权限，再运行安装程序。"
LangString SetupCollision ${LANG_ENGLISH} "This folder already contains files with names used by Stefn. Select an empty folder or your existing Stefn installation."
LangString SetupCollision ${LANG_SIMPCHINESE} "此文件夹中已有与 Stefn 同名的文件。请选择空文件夹或原来的 Stefn 安装目录。"
LangString RemovalFailed ${LANG_ENGLISH} "Close Stefn and run the uninstaller again."
LangString RemovalFailed ${LANG_SIMPCHINESE} "请先关闭 Stefn，再运行卸载程序。"
LangString SetupOpen ${LANG_ENGLISH} "Stefn is installed. Open Stefn from the Start menu."
LangString SetupOpen ${LANG_SIMPCHINESE} "Stefn 已安装，可以从开始菜单打开。"

Var Stage
Var Relative
Var PriorLocation
Var PriorVersion
Var Publishing
Var RollbackError
Var ShortcutSaved
Var IntegrationStarted

!macro InitializeSetup
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "$(SetupSystem)" /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
  SetRegView 64
  SetShellVarContext current
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\Stefn.PerUserSetup") p.r0 ?e'
  Pop $1
  ${If} $0 == 0
  ${OrIf} $1 == 183
    MessageBox MB_OK|MB_ICONINFORMATION "$(SetupBusy)" /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
!macroend
Function .onInit
  !insertmacro InitializeSetup
FunctionEnd
Function un.onInit
  !insertmacro InitializeSetup
FunctionEnd

!macro CheckCollision Path
  IfFileExists "$INSTDIR\${Path}" collision
!macroend
!macro MakeDir Path
  CreateDirectory "$Stage\old\${Path}"
  CreateDirectory "$INSTDIR\${Path}"
!macroend
!macro Publish Path
  StrCpy $Relative "${Path}"
  Call PublishFile
  IfErrors installFailed
!macroend
Function PublishFile
  ClearErrors
  ; A directory where a package file belongs must never be renamed or removed.
  IfFileExists "$INSTDIR\$Relative\*.*" blocked
  IfFileExists "$INSTDIR\$Relative" 0 publish
  Rename "$INSTDIR\$Relative" "$Stage\old\$Relative"
  IfErrors blocked
publish:
  Rename "$Stage\new\$Relative" "$INSTDIR\$Relative"
  Return
blocked:
  SetErrors
FunctionEnd

!macro Restore Path
  StrCpy $Relative "${Path}"
  Call RestoreFile
!macroend
Function RestoreFile
  ; A missing staged file has already been moved into place.
  ClearErrors
  IfFileExists "$Stage\new\$Relative" restoreOld
  Delete "$INSTDIR\$Relative"
  IfErrors restoreError
restoreOld:
  IfFileExists "$Stage\old\$Relative" 0 done
  Rename "$Stage\old\$Relative" "$INSTDIR\$Relative"
  IfErrors restoreError done
restoreError:
  StrCpy $RollbackError 1
done:
FunctionEnd

Function Rollback
  SetOutPath "$TEMP"
  ${If} $Publishing == 1
    !insertmacro PackageFiles Restore
  ${EndIf}
  ${If} $IntegrationStarted == 1
    Delete "${SHORTCUT}"
    ${If} $ShortcutSaved == 1
      CopyFiles /SILENT /FILESONLY "$Stage\prior.lnk" "${SHORTCUT}"
    ${EndIf}
    ${If} $PriorLocation == ""
      DeleteRegKey HKCU "${ARP}"
    ${Else}
      WriteRegStr HKCU "${ARP}" "InstallLocation" "$PriorLocation"
      WriteRegStr HKCU "${ARP}" "DisplayVersion" "$PriorVersion"
      WriteRegStr HKCU "${ARP}" "DisplayIcon" "$PriorLocation\ReadAloudStudio.exe"
      WriteRegStr HKCU "${ARP}" "UninstallString" '"$PriorLocation\Uninstall-Stefn.exe"'
    ${EndIf}
  ${EndIf}
  ${If} $Stage != ""
  ${AndIf} $RollbackError != 1
    RMDir /r "$Stage"
  ${EndIf}
  StrCpy $Publishing 0
  StrCpy $IntegrationStarted 0
  StrCpy $Stage ""
  SetErrorLevel 1
FunctionEnd
Function .onInstFailed
  Call Rollback
FunctionEnd

Section "Stefn"
  ReadRegStr $PriorLocation HKCU "${ARP}" "InstallLocation"
  ReadRegStr $PriorVersion HKCU "${ARP}" "DisplayVersion"
  ClearErrors
  IfFileExists "$INSTDIR\ReadAloudStudio.exe" existing
  !insertmacro PackageFiles CheckCollision
  CreateDirectory "$INSTDIR"
  IfErrors installFailed
  Goto stageFiles
collision:
  MessageBox MB_OK|MB_ICONSTOP "$(SetupCollision)" /SD IDOK
  SetErrorLevel 1
  Abort
existing:
  FileOpen $0 "$INSTDIR\ReadAloudStudio.exe" a
  IfErrors installFailed
  FileClose $0
stageFiles:
  ; A fresh private directory on the destination volume lets Rename publish or restore each file.
  GetTempFileName $0 "$INSTDIR"
  IfErrors installFailed
  Delete "$0"
  IfErrors installFailed
  CreateDirectory "$0"
  IfErrors installFailed
  StrCpy $Stage "$0"
  CreateDirectory "$Stage\old"
  SetOutPath "$Stage\new"
  IfErrors installFailed
  File /r "payload\*"
  SetOutPath "$Stage\new\source\licenses"
  File /oname=NSIS-Setup.txt "${NSISDIR}\COPYING"
  WriteUninstaller "$Stage\new\Uninstall-Stefn.exe"
  IfErrors installFailed
  !insertmacro PackageDirs MakeDir
  IfErrors installFailed
  StrCpy $Publishing 1
  !insertmacro PackageFiles Publish

  SetOutPath "$INSTDIR"
  IfFileExists "${SHORTCUT}" 0 register
  ClearErrors
  CopyFiles /SILENT /FILESONLY "${SHORTCUT}" "$Stage\prior.lnk"
  IfErrors installFailed
  StrCpy $ShortcutSaved 1
register:
  StrCpy $IntegrationStarted 1
  ClearErrors
  CreateShortcut "${SHORTCUT}" "$INSTDIR\ReadAloudStudio.exe"
  WriteRegStr HKCU "${ARP}" "DisplayName" "Stefn"
  WriteRegStr HKCU "${ARP}" "Publisher" "Stefn"
  WriteRegStr HKCU "${ARP}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\ReadAloudStudio.exe"
  WriteRegStr HKCU "${ARP}" "UninstallString" '"$INSTDIR\Uninstall-Stefn.exe"'
  WriteRegStr HKCU "${ARP}" "URLInfoAbout" "https://stefn.app/"
  WriteRegDWORD HKCU "${ARP}" "NoModify" 1
  WriteRegDWORD HKCU "${ARP}" "NoRepair" 1
  IfErrors installFailed
  RMDir /r "$Stage"
  SetErrorLevel 0
  Goto done
installFailed:
  Call Rollback
  MessageBox MB_OK|MB_ICONSTOP "$(SetupFailed)" /SD IDOK
  Abort
done:
SectionEnd

Function .onInstSuccess
  IfSilent done
  Exec '"$INSTDIR\ReadAloudStudio.exe"'
  IfErrors 0 done
  MessageBox MB_OK|MB_ICONINFORMATION "$(SetupOpen)"
done:
FunctionEnd

!macro RemoveFile Path
  !if "${Path}" != "Uninstall-Stefn.exe"
    IfFileExists "$INSTDIR\${Path}" 0 +3
    Delete "$INSTDIR\${Path}"
    IfErrors uninstallFailed
  !endif
!macroend
!macro RemoveEmptyDir Path
  RMDir "$INSTDIR\${Path}"
!macroend
Section "Uninstall"
  ; Check the running desktop executable before touching any other files.
  IfFileExists "$INSTDIR\ReadAloudStudio.exe" 0 removeFiles
  ClearErrors
  FileOpen $0 "$INSTDIR\ReadAloudStudio.exe" a
  IfErrors uninstallFailed
  FileClose $0
removeFiles:
  !insertmacro PackageFiles RemoveFile
  !insertmacro ReversePackageDirs RemoveEmptyDir
  ReadRegStr $0 HKCU "${ARP}" "InstallLocation"
  ${If} $0 == $INSTDIR
    Delete "${SHORTCUT}"
    DeleteRegKey HKCU "${ARP}"
  ${EndIf}
  Delete "$INSTDIR\Uninstall-Stefn.exe"
  SetOutPath "$TEMP"
  ; Only remove an empty install folder. Downloaded components and user-created files have a separate lifecycle.
  RMDir "$INSTDIR"
  SetErrorLevel 0
  Goto done
uninstallFailed:
  MessageBox MB_OK|MB_ICONSTOP "$(RemovalFailed)" /SD IDOK
  SetErrorLevel 1
  Abort
done:
SectionEnd
