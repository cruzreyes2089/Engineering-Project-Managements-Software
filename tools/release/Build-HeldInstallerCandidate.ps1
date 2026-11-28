# Runner-local, compile-only package. No launch, signature, artifact upload
# or release authorization. Production installer source remains held.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Set-Location (Join-Path $PSScriptRoot '../..')
if ($env:OS -ne 'Windows_NT' -or $env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
  throw 'This compile-only procedure requires a disposable GitHub-hosted Windows runner.'
}
foreach ($relative in @('artifacts/win-x64','artifacts/installer-held')) {
  if (Test-Path -LiteralPath $relative) { throw 'Existing output must not be reused.' }
}
$compiler = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'NSIS\makensis.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw 'Preinstalled NSIS compiler not available; no automatic download.' }
& $compiler /VERSION
if ($LASTEXITCODE -ne 0) { throw 'NSIS version unavailable.' }
$stage = (New-Item -ItemType Directory -Path 'artifacts/installer-held' -Force).FullName
$coordinator = Join-Path $stage 'coordinator'
function Invoke-Dotnet {
  param([string[]]$Arguments)
  & dotnet @Arguments
  if ($LASTEXITCODE -ne 0) { throw 'Candidate publish failed.' }
}
Invoke-Dotnet @('publish','src/PracticeManager.Desktop/PracticeManager.Desktop.csproj','-c','Release','-r','win-x64','--self-contained','true','-o','artifacts/win-x64')
Invoke-Dotnet @('publish','src/PracticeManager.InstallerCoordinator/PracticeManager.InstallerCoordinator.csproj','-c','Release','-r','win-x64','--self-contained','true','-p:IsPublishable=true','-p:UseAppHost=true','-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true','-p:DebugType=None','-p:DebugSymbols=false','-o',$coordinator)
$helper = Join-Path $coordinator 'CRC.InstallerCoordinator.exe'
$published = @(Get-ChildItem -LiteralPath $coordinator -Force)
if ($published.Count -ne 1 -or -not (Test-Path -LiteralPath $helper -PathType Leaf) -or ($published[0].Attributes -band [IO.FileAttributes]::ReparsePoint)) {
  throw 'Expected one self-contained coordinator executable.'
}
./tools/security/Inventory-DevelopmentBuild.ps1 -RetainForHeldInstaller
$root = (Resolve-Path -LiteralPath 'artifacts/win-x64').Path
$source = (Resolve-Path -LiteralPath 'tools/release/nsis/CRC-Held-CompileOnly.nsi').Path
$package = Join-Path $stage 'CRC-Practice-Manager-HELD-DO-NOT-RUN.exe'
# The held template has an unconditional .onInit Abort, independent of defines.
# The production template is still not compilable.
& $compiler /V2 "/DCRC_PAYLOAD_ROOT=$root" "/DCRC_STAGE_ROOT=$stage" $source
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $package -PathType Leaf)) {
  throw 'Held installer compilation failed.'
}
# Compile the real extraction-only source as well, still runner-local,
# without executing either executable or provisioning release trust.
$productionSource = (Resolve-Path -LiteralPath 'tools/release/nsis/CRC-Practice-Manager.nsi').Path
$extractionPackage = Join-Path $stage 'CRC-Practice-Manager-Setup.exe'
& $compiler /V2 "/DCRC_PAYLOAD_ROOT=$root" "/DCRC_STAGE_ROOT=$stage" $productionSource
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $extractionPackage -PathType Leaf)) {
  throw 'Extraction-only installer compilation failed.'
}
$report = [ordered]@{
  format='CRC-Held-Installer-Compile-v1'
  sourceCommit=(& git rev-parse HEAD | Out-String).Trim()
  packageSha256=(Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash.ToLowerInvariant()
  coordinatorSha256=(Get-FileHash -LiteralPath $helper -Algorithm SHA256).Hash.ToLowerInvariant()
  uninstallerSha256=(Get-FileHash -LiteralPath $helper -Algorithm SHA256).Hash.ToLowerInvariant()
  desktopSha256=(Get-FileHash -LiteralPath (Join-Path $root 'CRC.PracticeManager.exe') -Algorithm SHA256).Hash.ToLowerInvariant()
  inventorySha256=(Get-FileHash -LiteralPath (Join-Path $stage 'inventory.json') -Algorithm SHA256).Hash.ToLowerInvariant()
  packageBytes=(Get-Item -LiteralPath $package).Length
  extractionPackageSha256=(Get-FileHash -LiteralPath $extractionPackage -Algorithm SHA256).Hash.ToLowerInvariant()
  extractionPackageBytes=(Get-Item -LiteralPath $extractionPackage).Length
  extractionPackageExecuted=$false
  compiled=$true
  executed=$false
  signed=$false
  defenderQualified=$false
  releaseAuthorized=$false
}
Write-Host (ConvertTo-Json -InputObject $report -Compress)
Write-Host 'Held candidate compile only; no executable upload, launch or release. Runner-local files expire with the job.'
