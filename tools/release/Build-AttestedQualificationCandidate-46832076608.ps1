# Local reproduction of the hosted, attested candidate. Build and scan only.
# No install, product launch, signing, publication or security setting changes.
# GitHub run 46832076608 / attestation 75063566.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ($env:OS -ne 'Windows_NT' -or $env:GITHUB_ACTIONS -eq 'true') { throw 'Dedicated local Windows qualification computer required.' }
$commit='469e3a3b9628d21a08e85ed9292dabf810bf789f'
$tree='39d8d0a0fdf2532da6a34c2357bb3caa1111aa09'
$work=Join-Path $HOME 'CRC-Attested-Work-46832076608'
$checkout=Join-Path $work 'source'
$bundle=Join-Path $HOME 'CRC-Attested-Candidate-46832076608'
$record=Join-Path $HOME 'CRC-Attested-Expected-46832076608.json'
$log=Join-Path (Join-Path $HOME 'Downloads') 'CRC-Attested-Build-Scan-46832076608.txt'
foreach ($p in @($work,$bundle,$record,$log)) { if (Test-Path -LiteralPath $p) { throw "Existing evidence or output: $p. Preserve it and do not repeat build." } }
$mp=Get-MpComputerStatus
if (!$mp.AntivirusEnabled -or !$mp.AMServiceEnabled -or !$mp.RealTimeProtectionEnabled) { throw 'Active Defender required. No security settings changed.' }
$null=New-Item -ItemType Directory -Path $work
Start-Transcript -LiteralPath $log -NoClobber | Out-Null
Push-Location $work
try {
  $expected=[ordered]@{format='CRC-Final-Scan-Expected-v1';sourceCommit=$commit;artifacts=[ordered]@{
    packageSha256='1e9780c727512570a6bd00a8b417d4423ffe99a2be4767d2a5b5902f905fa8e4'
    coordinatorSha256='57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a'
    uninstallerSha256='57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a'
    desktopSha256='925398d2b2f169a7b801ee8561d53e80061c9c7f0ec7aab4ae6b0ad916b29869'
    inventorySha256='1849016ff73e0259883add8e02657cfddacb181046d745bbed4f5b2f6e722569'
  }}
  # Expected digests from hosted evidence, never from local build output.
  $json=ConvertTo-Json $expected -Depth 5 -Compress
  $stream=[IO.File]::Open($record,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
  try { $data=[Text.UTF8Encoding]::new($false).GetBytes($json); $stream.Write($data,0,$data.Length); $stream.Flush($true) } finally { $stream.Dispose() }
  & git clone --no-checkout 'https://github.com/cruzreyes2089/Engineering-Project-Managements-Software.git' $checkout
  if ($LASTEXITCODE -ne 0) { throw 'Clone failed.' }
  Set-Location $checkout
  & git checkout --detach $commit
  if ($LASTEXITCODE -ne 0 -or ((& git rev-parse HEAD | Out-String).Trim() -cne $commit) -or ((& git rev-parse 'HEAD^{tree}' | Out-String).Trim() -cne $tree)) { throw 'Frozen checkout identity mismatch.' }
  if (@(& git status --porcelain --untracked-files=all).Count -ne 0) { throw 'Checkout not clean.' }
  Write-Host 'Verified frozen source identity; beginning exact reconstruction.'
  $ErrorActionPreference='Stop'
  Set-StrictMode -Version Latest
  $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
  $ProgressPreference='SilentlyContinue'
  function Hash([string]$p) { (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant() }
  $archive=Join-Path $work 'nsis-3.13.zip'
  $toolroot=Join-Path $work 'crc-nsis-3.13'
  $expectedArchive='ba63dffc4410ee89193e1cb5a41989991bd77c61068da17e3156d136b7b0b3d8'
  # Transport the publisher's exact ZIP via the embedded portable package.
  # Never install Chocolatey packages or execute their scripts.
  $container=Join-Path $work 'nsis.portable.3.13.0.nupkg'
  Invoke-WebRequest -Uri 'https://community.chocolatey.org/api/v2/package/nsis.portable/3.13.0' -OutFile $container -TimeoutSec 90
  if ((Get-Item -LiteralPath $container).Length -gt 20000000 -or (Hash $container) -cne 'c3597a5bbb40521bad9e762b3175b8bcde4768fb8a51376471a3d8293a2e86f2') { throw 'Transport container mismatch' }
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $zip=[IO.Compression.ZipFile]::OpenRead($container)
  try {
    $entries=@($zip.Entries | Where-Object { $_.FullName.Replace('\','/') -ceq 'tools/nsis-3.13.zip' })
    if ($entries.Count -ne 1 -or $entries[0].Length -gt 10000000) { throw 'Expected one bounded embedded publisher ZIP' }
    $in=$entries[0].Open()
    try {
      $out=[IO.File]::Open($archive,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
      try { $in.CopyTo($out) } finally { $out.Dispose() }
    } finally { $in.Dispose() }
  } finally { $zip.Dispose() }
  $observed=Hash $archive
  Write-Host "NSIS TRANSPORT CONTAINER SHA256 $(Hash $container)"
  Write-Host "NSIS PUBLISHER ZIP SHA256 $observed"
  if ($observed -cne $expectedArchive) { throw 'Publisher ZIP digest mismatch; no extraction or execution' }
  Expand-Archive -LiteralPath $archive -DestinationPath $toolroot
  $compilers=@(Get-ChildItem -LiteralPath $toolroot -Filter makensis.exe -File -Recurse | Where-Object { Test-Path -LiteralPath (Join-Path $_.Directory.FullName 'Stubs') -PathType Container })
  if ($compilers.Count -ne 1) { throw 'Expected one root NSIS compiler' }
  $compiler=$compilers[0].FullName
  $nsis=$compilers[0].Directory.FullName
  if ((Hash $compiler) -cne '4ec390d0f96f9728507fbc2f4e91311dd90bfc6c8ddfe2159357b3651ae151c0') { throw 'Official compiler differs from previously recorded 3.13 compiler; review before continuing' }
  $version=(& $compiler /VERSION | Out-String).Trim()
  if ($LASTEXITCODE -ne 0 -or $version -notmatch '^v?3\.13$') { throw 'Unexpected NSIS version' }
  Write-Host "NSIS VERSION $version"
  Write-Host "NSIS COMPILER $(Hash $compiler)"
  Get-ChildItem -LiteralPath (Join-Path $nsis 'Stubs') -File | ForEach-Object { Write-Host "NSIS STUB $($_.Name) $(Hash $_.FullName)" }
  $notices=@(Get-ChildItem -LiteralPath $nsis -File | Where-Object { $_.Name -like 'COPYING*' })
  if ($notices.Count -ne 1) { throw 'Expected one NSIS COPYING notice' }
  Write-Host "NSIS NOTICE $(Hash $notices[0].FullName)"
  if ((Hash $notices[0].FullName) -cne '388357c1215ff403c5ebde3a5ecd273e68f8b79a579996775245d1ee65442aba') { throw 'NSIS notice differs from reviewed evidence' }
  Set-Location $checkout
  $root=(Get-Location).Path
  if ((& git rev-parse HEAD | Out-String).Trim() -cne '469e3a3b9628d21a08e85ed9292dabf810bf789f') { throw 'Unexpected source revision' }
  if ((& dotnet --version | Out-String).Trim() -cne '10.0.404') { throw 'Unexpected SDK' }
  $env:SOURCE_DATE_EPOCH=(& git show -s --format=%ct HEAD | Out-String).Trim()
  $stage=(New-Item -ItemType Directory -Path 'artifacts/installer-held').FullName
  $payload=Join-Path $root 'artifacts/win-x64'
  $coordinator=Join-Path $stage 'coordinator'
  $common=@('-c','Release','-r','win-x64','--self-contained','true','-p:ContinuousIntegrationBuild=true','-p:Deterministic=true',"-p:PathMap=$root=/_/",'-p:RuntimeFrameworkVersion=10.0.15')
  & dotnet publish src/PracticeManager.Desktop/PracticeManager.Desktop.csproj @common -o $payload
  if ($LASTEXITCODE -ne 0) { throw 'Desktop publish failed' }
  & dotnet publish src/PracticeManager.InstallerCoordinator/PracticeManager.InstallerCoordinator.csproj @common -p:IsPublishable=true -p:UseAppHost=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o $coordinator
  if ($LASTEXITCODE -ne 0) { throw 'Coordinator publish failed' }
  & ./tools/security/Inventory-DevelopmentBuild.ps1 -RetainForHeldInstaller
  if ((Hash (Join-Path $stage 'inventory.json')) -cne '1849016ff73e0259883add8e02657cfddacb181046d745bbed4f5b2f6e722569') { throw 'Desktop inventory differs from normalized build' }
  if ((Hash (Join-Path $coordinator 'CRC.InstallerCoordinator.exe')) -cne '57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a') { throw 'Coordinator differs from verified build' }
  $source=Join-Path $root 'tools/release/nsis/CRC-Practice-Manager.nsi'
  & $compiler /NOCONFIG /V2 '/XSetCompressor zlib' '/XSetDateSave off' "/DCRC_PAYLOAD_ROOT=$payload" "/DCRC_STAGE_ROOT=$stage" $source
  if ($LASTEXITCODE -ne 0) { throw 'Extraction-only compilation failed' }
  $result=[ordered]@{sourceCommit='469e3a3b9628d21a08e85ed9292dabf810bf789f';sdk='10.0.404';runtime='10.0.15';nsis=$version;nsisArchive=(Hash $archive);nsisCompiler=(Hash $compiler);inventory=(Hash (Join-Path $stage 'inventory.json'));desktop=(Hash (Join-Path $payload 'CRC.PracticeManager.exe'));coordinator=(Hash (Join-Path $coordinator 'CRC.InstallerCoordinator.exe'));setup=(Hash (Join-Path $stage 'CRC-Practice-Manager-Setup.exe'));compression='zlib';releaseAuthorized=$false}
  Write-Host ('PROSPECTIVE BUILD '+(ConvertTo-Json $result -Compress))
  $paths=[ordered]@{packageSha256=(Join-Path $stage 'CRC-Practice-Manager-Setup.exe');coordinatorSha256=(Join-Path $coordinator 'CRC.InstallerCoordinator.exe');uninstallerSha256=(Join-Path $coordinator 'CRC.InstallerCoordinator.exe');desktopSha256=(Join-Path $payload 'CRC.PracticeManager.exe');inventorySha256=(Join-Path $stage 'inventory.json')}
  foreach($key in $paths.Keys) { if ((Hash $paths[$key]) -cne $expected.artifacts[$key]) { throw "Hosted digest mismatch: $key. Stop without installation." } }
  $null=New-Item -ItemType Directory -Path $bundle
  Copy-Item -LiteralPath $payload -Destination (Join-Path $bundle 'payload') -Recurse
  Copy-Item -LiteralPath $paths.packageSha256 -Destination (Join-Path $bundle 'CRC-Practice-Manager-Setup.exe')
  Copy-Item -LiteralPath $paths.coordinatorSha256 -Destination (Join-Path $bundle 'CRC.InstallerCoordinator.exe')
  Copy-Item -LiteralPath $paths.uninstallerSha256 -Destination (Join-Path $bundle 'CRC.Uninstall.exe')
  Copy-Item -LiteralPath $paths.inventorySha256 -Destination (Join-Path $bundle 'inventory.json')
  Write-Host 'All hosted artifact digest comparisons passed. Starting existing static scan procedure.'
  & ./tools/security/Invoke-FinalPackageStaticScan.ps1 -BundleDirectory $bundle -ExpectedRecord $record
  Write-Host 'PASS: exact prospective candidate build and static scan. No product launched or release authorization.'
} catch {
  Write-Host ('STOP: ' + $_.Exception.Message)
  throw
} finally {
  Pop-Location
  Stop-Transcript | Out-Null
  Write-Host "Evidence transcript: $log"
}
