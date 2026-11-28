# Scan the exact already-built final candidate; no build, executable launch,
# upload, trust installation, exclusions, or release authorization.
# Record must be retained independently of candidate bytes, not generated here.
param(
  [Parameter(Mandatory=$true)][string]$BundleDirectory,
  [Parameter(Mandatory=$true)][string]$ExpectedRecord
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($env:OS -ne 'Windows_NT') { throw 'Windows required.' }
Push-Location (Join-Path $PSScriptRoot '../..')
try {
  $root = (Resolve-Path -LiteralPath $BundleDirectory).Path
  $recordPath = (Resolve-Path -LiteralPath $ExpectedRecord).Path
  $repo = (Get-Location).Path
  function Overlap([string]$a,[string]$b) {
    $a=$a.TrimEnd('\'); $b=$b.TrimEnd('\')
    $a -ieq $b -or $a.StartsWith($b+'\',[StringComparison]::OrdinalIgnoreCase) -or $b.StartsWith($a+'\',[StringComparison]::OrdinalIgnoreCase)
  }
  if ((Overlap $root $recordPath) -or (Overlap $root $repo) -or (Overlap $recordPath $repo)) { throw 'Use a separate dedicated candidate bundle and independent private evidence record outside the source checkout.' }
  foreach ($candidate in @($root,$recordPath)) {
    $item=Get-Item -LiteralPath $candidate -Force
    while ($null -ne $item) {
      if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Redirected evidence or candidate path.' }
      $parent=Split-Path -Parent $item.FullName
      if (-not $parent -or $parent -eq $item.FullName) { break }
      $item=Get-Item -LiteralPath $parent -Force
    }
  }
  if ((Get-Item -LiteralPath $recordPath).Length -gt 16384) { throw 'Unexpected record size.' }
  $record = Get-Content -LiteralPath $recordPath -Raw | ConvertFrom-Json -AsHashtable
  $expected = [ordered]@{
    packageSha256='CRC-Practice-Manager-Setup.exe'
    coordinatorSha256='CRC.InstallerCoordinator.exe'
    uninstallerSha256='CRC.Uninstall.exe'
    desktopSha256='payload\CRC.PracticeManager.exe'
    inventorySha256='inventory.json'
  }
  if ($record.Count -ne 3 -or $record.format -cne 'CRC-Final-Scan-Expected-v1' -or $record.sourceCommit -cnotmatch '^[0-9a-f]{40}$' -or $record.artifacts.Count -ne $expected.Count) { throw 'Invalid independently retained candidate record.' }
  $recordHash=(Get-FileHash -LiteralPath $recordPath -Algorithm SHA256).Hash
  function ReviewBundle {
    $top=@(Get-ChildItem -LiteralPath $root -Force)
    $names=@('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','CRC.Uninstall.exe','inventory.json','payload')
    if ($top.Count -ne $names.Count -or (Compare-Object ($top.Name | Sort-Object -CaseSensitive) ($names | Sort-Object -CaseSensitive) -CaseSensitive)) { throw 'Unexpected candidate bundle contents.' }
    $entries=@(Get-ChildItem -LiteralPath $root -Force -Recurse | Select-Object -First 10001)
    if ($entries.Count -gt 10000 -or @($entries | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count -ne 0) { throw 'Unexpected redirected or oversized bundle.' }
    foreach ($key in $expected.Keys) {
      if (-not $record.artifacts.Contains($key) -or $record.artifacts[$key] -cnotmatch '^[0-9a-f]{64}$') { throw 'Exact expected digest required.' }
      $actual=(Get-FileHash -LiteralPath (Join-Path $root $expected[$key]) -Algorithm SHA256).Hash.ToLowerInvariant()
      if ($actual -cne $record.artifacts[$key]) { throw "Candidate digest mismatch: $key" }
    }
    & python tools/release/validate_install_payload.py (Join-Path $root 'inventory.json') --expected-sha256 $record.artifacts.inventorySha256 --payload-root (Join-Path $root 'payload')
    if ($LASTEXITCODE -ne 0) { throw 'Full desktop payload verification failed.' }
    if ((Get-FileHash -LiteralPath $recordPath -Algorithm SHA256).Hash -cne $recordHash) { throw 'Independent candidate record changed.' }
  }
  function Snapshot {
    $entries=@(Get-ChildItem -LiteralPath $root -Force -Recurse | Select-Object -First 10001)
    if ($entries.Count -gt 10000 -or @($entries | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count -ne 0) { throw 'Unexpected candidate inventory.' }
    @($entries | Sort-Object FullName | ForEach-Object {
      $relative=[IO.Path]::GetRelativePath($root,$_.FullName)
      if ($_.PSIsContainer) { 'DIR '+$relative }
      else { (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash+' '+$relative }
    })
  }
  function ObserveSignatures {
    $results=[ordered]@{}
    foreach($key in @('packageSha256','coordinatorSha256','uninstallerSha256','desktopSha256')) {
      $sig=Get-AuthenticodeSignature -LiteralPath (Join-Path $root $expected[$key])
      $results[$key]=[ordered]@{status=[string]$sig.Status;publisherSha256=if($null -eq $sig.SignerCertificate){$null}else{[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($sig.SignerCertificate.RawData)).ToLowerInvariant()}}
    }
    $results
  }
  ReviewBundle
  $signatures=ObserveSignatures
  $status = Get-MpComputerStatus
  Write-Host 'Defender environment preflight (not a scan result):'
  $status | Select-Object AntivirusEnabled,AMServiceEnabled,RealTimeProtectionEnabled,AMRunningMode,IsTamperProtected | Format-List
  if (-not $status.AntivirusEnabled -or -not $status.AMServiceEnabled -or -not $status.RealTimeProtectionEnabled) {
    throw 'BLOCKED: active Defender unavailable. No candidate scan result.'
  }
  Update-MpSignature -ErrorAction Stop
  $status = Get-MpComputerStatus
  if (-not $status.AntivirusEnabled -or -not $status.AMServiceEnabled -or -not $status.RealTimeProtectionEnabled -or $null -eq $status.AntivirusSignatureLastUpdated) {
    throw 'BLOCKED: active current Defender not verified.'
  }
  $age = ((Get-Date) - $status.AntivirusSignatureLastUpdated).TotalHours
  if ($age -lt 0 -or $age -gt 48) { throw 'BLOCKED: Defender definitions not current.' }
  $status | Select-Object AMProductVersion,AMEngineVersion,AntivirusSignatureVersion,AntivirusSignatureLastUpdated,AntivirusEnabled,RealTimeProtectionEnabled | Format-List
  $before = @(Snapshot)
  if ($before.Count -lt 1) { throw 'Empty candidate.' }
  $scanner = Join-Path $env:ProgramFiles 'Windows Defender/MpCmdRun.exe'
  $platform = Join-Path $env:ProgramData 'Microsoft/Windows Defender/Platform'
  if (Test-Path -LiteralPath $platform) {
    $latest = Get-ChildItem -LiteralPath $platform -Directory | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($latest -and (Test-Path -LiteralPath (Join-Path $latest.FullName 'MpCmdRun.exe'))) {
      $scanner = Join-Path $latest.FullName 'MpCmdRun.exe'
    }
  }
  if (-not (Test-Path -LiteralPath $scanner -PathType Leaf)) { throw 'Scanner missing.' }
  $signature = Get-AuthenticodeSignature -LiteralPath $scanner
  if ($signature.Status -ne 'Valid' -or $null -eq $signature.SignerCertificate -or $signature.SignerCertificate.Subject -notmatch '(?i)(^|,\s*)O=Microsoft Corporation(,|$)') {
    throw 'Microsoft scanner publisher not verified.'
  }
  # Capture a high-water mark so a previous or unrelated scan cannot qualify this build.
  $log = 'Microsoft-Windows-Windows Defender/Operational'
  $baseline = Get-WinEvent -LogName $log -MaxEvents 1 -ErrorAction Stop
  $start = Get-Date
  & $scanner -Scan -ScanType 3 -File $root
  if ($LASTEXITCODE -ne 0) { throw 'Candidate scan failed or reported a detection.' }
  $after = @(Snapshot)
  if ($before.Count -ne $after.Count -or (Compare-Object $before $after)) { throw 'Candidate bytes or census changed.' }
  # Defender CLI completion may precede publication of its Operational event.
  # Require a new matching start and finish, not merely any event 1001.
  $deadline = [Diagnostics.Stopwatch]::StartNew()
  $resourcePattern = '(?im)^[ \t]*Scan Resources:[ \t]*folder:_' + [regex]::Escape($root) + '[ \t]*\r?$'
  $idPattern = '(?im)^[ \t]*Scan ID:[ \t]*(\{[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\})[ \t]*\r?$'
  $complete = $false
  do {
    try {
      $events = @(Get-WinEvent -FilterHashtable @{LogName=$log;StartTime=$start;Id=1000,1001,1002,1005,1116,1117,1118,1119} -ErrorAction Stop | Where-Object { $_.RecordId -gt $baseline.RecordId })
    } catch {
      if ($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound,*') { throw }
      $events = @()
    }
    if (@($events | Where-Object { $_.Id -in @(1116,1117,1118,1119,1002,1005) }).Count -gt 0) { throw 'Detection, remediation or interrupted scan requires review.' }
    $starts = @($events | Where-Object { $_.Id -eq 1000 -and $_.Message -match $resourcePattern -and $_.Message -match $idPattern })
    if ($starts.Count -gt 1) { throw 'Ambiguous candidate scan start events.' }
    if ($starts.Count -eq 1) {
      $scanId = [regex]::Match($starts[0].Message,$idPattern).Groups[1].Value
      $ends = @($events | Where-Object { $_.Id -eq 1001 -and $_.RecordId -gt $starts[0].RecordId -and [regex]::Match($_.Message,$idPattern).Groups[1].Value -ieq $scanId })
      if ($ends.Count -gt 1) { throw 'Ambiguous candidate scan completion events.' }
      $complete = $ends.Count -eq 1
    }
    if (-not $complete -and $deadline.Elapsed.TotalSeconds -lt 30) { Start-Sleep -Seconds 1 }
  } while (-not $complete -and $deadline.Elapsed.TotalSeconds -lt 30)
  if (-not $complete) { throw 'Scan completion not verified for exact candidate within 30 seconds.' }
  Write-Host 'Matched new Defender scan start and completion for exact candidate directory.'
  $finalSnapshot = @(Snapshot)
  if ($before.Count -ne $finalSnapshot.Count -or (Compare-Object $before $finalSnapshot)) { throw 'Candidate bytes or census changed during event verification.' }
  $finalStatus = Get-MpComputerStatus
  if (-not $finalStatus.AntivirusEnabled -or -not $finalStatus.AMServiceEnabled -or -not $finalStatus.RealTimeProtectionEnabled -or $null -eq $finalStatus.AntivirusSignatureLastUpdated) {
    throw 'BLOCKED: active protection not verified after scan.'
  }
  $finalAge = ((Get-Date) - $finalStatus.AntivirusSignatureLastUpdated).TotalHours
  if ($finalAge -lt 0 -or $finalAge -gt 48) { throw 'BLOCKED: definitions not current after scan.' }
  ReviewBundle
  $finalSignatures=ObserveSignatures
  if ((ConvertTo-Json $signatures -Depth 4 -Compress) -cne (ConvertTo-Json $finalSignatures -Depth 4 -Compress)) { throw 'Authenticode observations changed during qualification.' }
  $report=[ordered]@{
    format='CRC-Final-Package-Static-Observation-v1'
    sourceCommit=$record.sourceCommit
    artifacts=$record.artifacts
    antivirusEnabled=$finalStatus.AntivirusEnabled
    serviceEnabled=$finalStatus.AMServiceEnabled
    realTimeProtectionEnabled=$finalStatus.RealTimeProtectionEnabled
    engineVersion=$finalStatus.AMEngineVersion
    definitionVersion=$finalStatus.AntivirusSignatureVersion
    definitionsAgeHours=[int][Math]::Ceiling($finalAge)
    scanCompleted=$true
    scanId=$scanId
    bytesUnchanged=$true
    detections=0
    remediations=0
    signatures=$finalSignatures
    securityControlsUnchangedIndependentlyVerified=$false
    expectedRecordAuthenticityVerified=$false
    releaseAuthorized=$false
  }
  Write-Host (ConvertTo-Json -InputObject $report -Depth 6 -Compress)
  Write-Host 'Final package scan observation only. No executable was launched. Independent review, exact-artifact authorization, and physical acceptance remain required.'
} finally {
  Pop-Location
}
