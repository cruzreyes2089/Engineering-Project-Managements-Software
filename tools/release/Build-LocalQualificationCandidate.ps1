# Private owner-side compile and retain of the exact candidate for static review.
# Never launches any built executable, approves a release, or uploads binaries.
param([Parameter(Mandatory=$true)][ValidatePattern('^[0-9a-f]{40}$')][string]$ExpectedCommit)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($env:OS -ne 'Windows_NT' -or $env:GITHUB_ACTIONS -eq 'true'){throw 'Use the dedicated local Windows qualification computer.'}
Push-Location (Join-Path $PSScriptRoot '../..')
try {
  $commit=(& git rev-parse HEAD | Out-String).Trim()
  if($LASTEXITCODE -ne 0 -or $commit -cne $ExpectedCommit){throw 'Exact checkout mismatch.'}
  $dirty=@(& git status --porcelain --untracked-files=all)
  if($LASTEXITCODE -ne 0 -or $dirty.Count -ne 0){throw 'Use a clean dedicated checkout.'}
  $status=Get-MpComputerStatus
  if(-not $status.AntivirusEnabled -or -not $status.AMServiceEnabled -or -not $status.RealTimeProtectionEnabled){throw 'Active Defender required; no security changes made.'}
  $compiler=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'NSIS\makensis.exe'
  if(-not (Test-Path -LiteralPath $compiler -PathType Leaf)){throw 'Official NSIS compiler not installed at its standard path. Stop and install the free official compiler before retrying.'}
  $nsisVersion=(& $compiler /VERSION | Out-String).Trim()
  if($LASTEXITCODE -ne 0 -or -not $nsisVersion){throw 'NSIS version unavailable.'}
  $sdk=(& dotnet --version | Out-String).Trim()
  if($LASTEXITCODE -ne 0){throw 'SDK unavailable.'}
  foreach($rel in @('artifacts/win-x64','artifacts/installer-held')){
    if(Test-Path -LiteralPath $rel){throw 'Prior build output exists; use a fresh checkout, do not reuse it.'}
  }
  $out=Join-Path $HOME ('CRC-Final-Candidate-'+$commit.Substring(0,12))
  $record=Join-Path $HOME ('CRC-Final-Candidate-'+$commit.Substring(0,12)+'-build.json')
  if((Test-Path -LiteralPath $out) -or (Test-Path -LiteralPath $record)){throw 'Candidate or record already exists. Preserve prior evidence.'}
  $stage=(New-Item -ItemType Directory -Path 'artifacts/installer-held' -Force).FullName
  $helperDir=Join-Path $stage 'coordinator'
  & dotnet publish src/PracticeManager.Desktop/PracticeManager.Desktop.csproj -c Release -r win-x64 --self-contained true -o artifacts/win-x64
  if($LASTEXITCODE -ne 0){throw 'Desktop publish failed.'}
  & dotnet publish src/PracticeManager.InstallerCoordinator/PracticeManager.InstallerCoordinator.csproj -c Release -r win-x64 --self-contained true -p:IsPublishable=true -p:UseAppHost=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o $helperDir
  if($LASTEXITCODE -ne 0){throw 'Coordinator publish failed.'}
  $helper=Join-Path $helperDir 'CRC.InstallerCoordinator.exe'
  if(@(Get-ChildItem -LiteralPath $helperDir -Force).Count -ne 1 -or -not(Test-Path -LiteralPath $helper -PathType Leaf)){throw 'Unexpected coordinator output.'}
  ./tools/security/Inventory-DevelopmentBuild.ps1 -RetainForHeldInstaller
  $payload=(Resolve-Path -LiteralPath 'artifacts/win-x64').Path
  $source=(Resolve-Path -LiteralPath 'tools/release/nsis/CRC-Practice-Manager.nsi').Path
  & $compiler /V2 "/DCRC_PAYLOAD_ROOT=$payload" "/DCRC_STAGE_ROOT=$stage" $source
  $package=Join-Path $stage 'CRC-Practice-Manager-Setup.exe'
  if($LASTEXITCODE -ne 0 -or -not(Test-Path -LiteralPath $package -PathType Leaf)){throw 'Package compilation failed.'}
  function Digest([string]$path){(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()}
  $hashes=[ordered]@{
    packageSha256=Digest $package
    coordinatorSha256=Digest $helper
    uninstallerSha256=Digest $helper
    desktopSha256=Digest (Join-Path $payload 'CRC.PracticeManager.exe')
    inventorySha256=Digest (Join-Path $stage 'inventory.json')
  }
  $expected=[ordered]@{format='CRC-Final-Scan-Expected-v1';sourceCommit=$commit;artifacts=$hashes}
  # Record source-build observations before retaining a separate candidate.
  # This local build record is not independent third-party provenance.
  $bytes=[Text.UTF8Encoding]::new($false).GetBytes((ConvertTo-Json $expected -Depth 5 -Compress))
  $stream=[IO.File]::Open($record,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
  try{$stream.Write($bytes,0,$bytes.Length);$stream.Flush($true)}finally{$stream.Dispose()}
  $null=New-Item -ItemType Directory -Path $out
  Copy-Item -LiteralPath $payload -Destination (Join-Path $out 'payload') -Recurse
  Copy-Item -LiteralPath $package -Destination (Join-Path $out 'CRC-Practice-Manager-Setup.exe')
  Copy-Item -LiteralPath $helper -Destination (Join-Path $out 'CRC.InstallerCoordinator.exe')
  Copy-Item -LiteralPath $helper -Destination (Join-Path $out 'CRC.Uninstall.exe')
  Copy-Item -LiteralPath (Join-Path $stage 'inventory.json') -Destination (Join-Path $out 'inventory.json')
  if((Digest (Join-Path $out 'CRC-Practice-Manager-Setup.exe')) -cne $hashes.packageSha256 -or
     (Digest (Join-Path $out 'CRC.InstallerCoordinator.exe')) -cne $hashes.coordinatorSha256 -or
     (Digest (Join-Path $out 'CRC.Uninstall.exe')) -cne $hashes.uninstallerSha256 -or
     (Digest (Join-Path $out 'payload\CRC.PracticeManager.exe')) -cne $hashes.desktopSha256 -or
     (Digest (Join-Path $out 'inventory.json')) -cne $hashes.inventorySha256){throw 'Retained candidate digest mismatch.'}
  & python tools/release/validate_install_payload.py (Join-Path $out 'inventory.json') --expected-sha256 $hashes.inventorySha256 --payload-root (Join-Path $out 'payload')
  if($LASTEXITCODE -ne 0){throw 'Retained payload failed full verification.'}
  Write-Host 'BEGIN CRC LOCAL QUALIFICATION BUILD'
  Write-Host (ConvertTo-Json ([ordered]@{sourceCommit=$commit;sourceTree=(& git rev-parse 'HEAD^{tree}' | Out-String).Trim();sdk=$sdk;nsis=$nsisVersion;artifacts=$hashes;packageBytes=(Get-Item -LiteralPath $package).Length;releaseAuthorized=$false;githubProvenanceVerified=$false}) -Depth 5 -Compress)
  Write-Host 'END CRC LOCAL QUALIFICATION BUILD'
  Write-Host "Candidate retained: $out"
  Write-Host "Separate local build record: $record"
  Write-Host 'STOP: no executable launch or distribution. Review build record and qualify the retained exact bytes.'
}finally{Pop-Location}
