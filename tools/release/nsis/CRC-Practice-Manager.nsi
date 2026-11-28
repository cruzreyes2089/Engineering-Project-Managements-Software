; Production extraction-only package source. Never installs, registers,
; opens business data or launches the app. The independently authenticated
; coordinator owns the reservation, verifies signatures before launch and
; verifies all extracted bytes again before any installation.
Unicode true
Name "CRC Practice Manager — verified extraction"
RequestExecutionLevel user
SilentInstall silent
!include "FileFunc.nsh"
!ifndef CRC_STAGE_ROOT
  !error "Reviewed compile stage required"
!endif
OutFile "${CRC_STAGE_ROOT}\CRC-Practice-Manager-Setup.exe"
!include "${CRC_STAGE_ROOT}\reviewed-payload.nsh"
Var CrcStageRoot
Var CrcEnvelope
Function .onInit
  SetShellVarContext current
  ${GetParameters} $0
  StrCmp $0 "/CRCExtract" +3
  SetErrorLevel 3
  Abort
  StrCpy $CrcEnvelope "$LOCALAPPDATA\CRC Practice Manager INSTALL STAGING\crc-extraction-reservation\envelope"
  ; The reservation is a precondition, not release authentication. The
  ; package has no arbitrary output path and never performs install actions.
  IfFileExists "$LOCALAPPDATA\CRC Practice Manager INSTALL STAGING\crc-extraction-reservation\reservation.json" +3
  SetErrorLevel 3
  Abort
  IfFileExists "$CrcEnvelope\payload\*.*" +3
  SetErrorLevel 3
  Abort
FunctionEnd
Section
  StrCpy $CrcStageRoot "$CrcEnvelope\payload"
  !insertmacro CRC_ExtractReviewedPayload
  ClearErrors
  SetOutPath "$CrcEnvelope"
  IfErrors fail
  IfFileExists "$CrcEnvelope\inventory.json" fail 0
  IfFileExists "$CrcEnvelope\CRC.Uninstall.exe" fail 0
  ClearErrors
  File "${CRC_STAGE_ROOT}\inventory.json"
  IfErrors fail
  ClearErrors
  File /oname=CRC.Uninstall.exe "${CRC_STAGE_ROOT}\coordinator\CRC.InstallerCoordinator.exe"
  IfErrors fail
  SetErrorLevel 0
  Goto done
  fail:
    SetErrorLevel 2
    Abort
  done:
SectionEnd
