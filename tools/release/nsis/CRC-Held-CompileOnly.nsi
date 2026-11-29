; Compile-only payload packaging exercise. Not the production installer.
; No define, UI path or silent argument enables execution.
Unicode true
Name "CRC Practice Manager — HELD CANDIDATE"
RequestExecutionLevel user
SilentInstall silent
!ifndef CRC_STAGE_ROOT
  !error "Held compile stage required"
!endif
OutFile "${CRC_STAGE_ROOT}\CRC-Practice-Manager-HELD-DO-NOT-RUN.exe"
!include "${CRC_STAGE_ROOT}\reviewed-payload.nsh"
Var CrcStageRoot
Function .onInit
  SetErrorLevel 3
  Abort
FunctionEnd
Section
  ; Include the physical payload in the compiler input, even though .onInit
  ; prevents the section from being reached. No runtime authorization here.
  InitPluginsDir
  StrCpy $CrcStageRoot "$PLUGINSDIR\payload"
  !insertmacro CRC_ExtractReviewedPayload
  SetOutPath "$PLUGINSDIR"
  File "${CRC_STAGE_ROOT}\inventory.json"
  File /oname=CRC.InstallerCoordinator.exe "${CRC_STAGE_ROOT}\coordinator\CRC.InstallerCoordinator.exe"
  File /oname=CRC.Uninstall.exe "${CRC_STAGE_ROOT}\coordinator\CRC.InstallerCoordinator.exe"
SectionEnd
