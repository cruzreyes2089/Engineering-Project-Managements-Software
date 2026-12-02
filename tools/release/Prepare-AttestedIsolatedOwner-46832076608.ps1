# Owner-side evidence preparation for separate standard local test account.
# No installation in the owner profile. Recipient preflight remains mandatory.
# Expected hashes are pinned to hosted attestation 75063566 and owner local scan.
# Private synthetic testing only; no public distribution or production data.
# Does not launch anything, change OS security controls, upload, rebuild or
# authorize a public release. The resulting records enable real installation
# and normal startup: keep the complete authorization folder private.
param([switch]$ApprovePrivateSyntheticInstall,[Parameter(Mandatory=$true)][string]$RecipientAccount,[Parameter(Mandatory=$true)][string]$ScannedCandidateDirectory,[Parameter(Mandatory=$true)][string]$ScanId)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if(-not $ApprovePrivateSyntheticInstall){throw 'Explicit owner approval of this exact private synthetic qualification candidate is required. No public distribution or live data.'}
if($env:OS -ne 'Windows_NT'){throw 'Windows required.'}
$commit='469e3a3b9628d21a08e85ed9292dabf810bf789f'
$pin='3d4333d471462cf45461362541871909ec6e7b7730f542c9564491cd4b23f317'
$inventory='1849016ff73e0259883add8e02657cfddacb181046d745bbed4f5b2f6e722569'
$desktop='925398d2b2f169a7b801ee8561d53e80061c9c7f0ec7aab4ae6b0ad916b29869'
$helper='57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a'
$package='1e9780c727512570a6bd00a8b417d4423ffe99a2be4767d2a5b5902f905fa8e4'
if($ScanId -notmatch '^\{[0-9a-fA-F-]{36}\}
$source=Join-Path $env:PUBLIC 'CRC-Attested-Owner-Review-46832076608'
$destination=Join-Path $env:PUBLIC 'CRC-Attested-Recipient-Transfer-46832076608'
$recipient=([Security.Principal.NTAccount]::new($env:COMPUTERNAME,$RecipientAccount)).Translate([Security.Principal.SecurityIdentifier])
$profile=[Environment]::GetFolderPath('LocalApplicationData')
if(Test-Path -LiteralPath $destination){throw 'Private install folder already exists. Preserve it for review.'}
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
try{
  $principal=[Security.Principal.WindowsPrincipal]::new($identity)
  if($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use ordinary non-elevated PowerShell 7 in the same Windows account that owns the project key.'}
  $user=$identity.User
  if($user.Value -eq $recipient.Value){throw 'Run only in original owner account.'}
  $trusted=@($user,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'),[Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
  $status=Get-MpComputerStatus
  if(-not $status.AntivirusEnabled -or -not $status.AMServiceEnabled -or -not $status.RealTimeProtectionEnabled -or -not $status.IsTamperProtected -or $status.AMRunningMode -ne 'Normal'){throw 'Active Defender and tamper protection required.'}
  $age=((Get-Date)-$status.AntivirusSignatureLastUpdated).TotalHours
  if($age -lt 0 -or $age -gt 48){throw 'Current Defender definitions required.'}
  if(@(Get-NetFirewallProfile | Where-Object { -not $_.Enabled }).Count -ne 0){throw 'Firewall profile disabled. Stop for review.'}
  # Reconfirm original scan events, not a new scan or a different candidate.
  $events=@(Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-Windows Defender/Operational';Id=1000,1001;StartTime=[datetime]'2026-12-01'} -ErrorAction Stop | Where-Object {$_.Message -match [regex]::Escape($scanId)})
  $starts=@($events | Where-Object {$_.Id -eq 1000 -and $_.Message -match [regex]::Escape($ScannedCandidateDirectory)})
  $ends=@($events | Where-Object {$_.Id -eq 1001})
  if($starts.Count -ne 1 -or $ends.Count -ne 1 -or $ends[0].RecordId -le $starts[0].RecordId){throw 'Original exact-candidate scan event pair unavailable.'}
  $bad=@(Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-Windows Defender/Operational';Id=1002,1005,1116,1117,1118,1119;StartTime=$starts[0].TimeCreated} -ErrorAction SilentlyContinue | Where-Object {$_.RecordId -ge $starts[0].RecordId -and $_.RecordId -le $ends[0].RecordId})
  if($bad.Count -ne 0){throw 'Detection or interruption during original scan requires review.'}
  function ReviewPath([string]$path){
    $item=Get-Item -LiteralPath $path -Force
    while($null -ne $item){
      if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Redirected path requires review.'}
      $parent=Split-Path -Parent $item.FullName
      if(-not $parent -or $parent -eq $item.FullName){break}
      $item=Get-Item -LiteralPath $parent -Force
    }
  }
  ReviewPath $source
  ReviewPath $HOME
  ReviewPath $env:PUBLIC
  $top=@(Get-ChildItem -LiteralPath $source -Force)
  if($top.Count -ne 5 -or (Compare-Object ($top.Name | Sort-Object) (@('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','CRC.Uninstall.exe','inventory.json','payload') | Sort-Object))){throw 'Unexpected candidate contents.'}
  $expected=[ordered]@{
    'CRC-Practice-Manager-Setup.exe'=$package
    'CRC.InstallerCoordinator.exe'=$helper
    'CRC.Uninstall.exe'=$helper
    'payload\CRC.PracticeManager.exe'=$desktop
    'inventory.json'=$inventory
  }
  function ReviewFile([string]$path,[string]$hash,[bool]$executable){
    ReviewPath $path
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $hash){throw "Exact scanned digest mismatch: $path"}
    if($executable){
      $sig=Get-AuthenticodeSignature -LiteralPath $path
      if($sig.Status -ne 'NotSigned' -or $null -ne $sig.SignerCertificate){throw 'Unexpected signature status; no fallback.'}
      # Do not strip or bypass Mark-of-the-Web or any downloaded-file warning.
      if(Get-Item -LiteralPath $path -Stream Zone.Identifier -ErrorAction SilentlyContinue){throw 'File has an Internet-zone mark. Stop for review.'}
    }
  }
  foreach($entry in $expected.GetEnumerator()){ReviewFile (Join-Path $source $entry.Key) $entry.Value ($entry.Key.EndsWith('.exe'))}
  $repo=Join-Path $PSScriptRoot '../..'
  & python (Join-Path $repo 'tools/release/validate_install_payload.py') (Join-Path $source 'inventory.json') --expected-sha256 $inventory --payload-root (Join-Path $source 'payload')
  if($LASTEXITCODE -ne 0){throw 'Full scanned payload no longer matches inventory.'}
  # Verify exact local subjects against the signed hosted build attestation.
  $gh=Get-Command gh -CommandType Application -ErrorAction Stop
  foreach($name in @('CRC-Practice-Manager-Setup.exe','inventory.json','CRC.InstallerCoordinator.exe','payload\CRC.PracticeManager.exe')){
    & $gh.Source attestation verify (Join-Path $source $name) --repo 'cruzreyes2089/Engineering-Project-Managements-Software' --signer-workflow 'cruzreyes2089/Engineering-Project-Managements-Software/.github/workflows/frozen-source-prospective-provenance.yml' --signer-digest '563ac7eceb949afe81f4545d3f2f7ec8ac01b212' --source-ref 'refs/heads/release-evidence/469e3a3b9628' --deny-self-hosted-runners
    if($LASTEXITCODE -ne 0){throw "GitHub attestation verification failed: $name. No authorization created."}
    Write-Host "ATTESTATION PASS: $name"
  }
  $provider=[Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
  $keyName='CRC Practice Manager Project Release Approval V1'
  if(-not [Security.Cryptography.CngKey]::Exists($keyName,$provider,[Security.Cryptography.CngKeyOpenOptions]::None)){throw 'Original owner key unavailable; do not generate a replacement.'}
  $key=[Security.Cryptography.CngKey]::Open($keyName,$provider,[Security.Cryptography.CngKeyOpenOptions]::None)
  try{
    if($key.Algorithm -ne [Security.Cryptography.CngAlgorithm]::ECDsaP256 -or $key.ExportPolicy -ne [Security.Cryptography.CngExportPolicies]::None -or $key.IsMachineKey -or $key.IsEphemeral){throw 'Unexpected key configuration.'}
    $signer=[Security.Cryptography.ECDsaCng]::new($key)
    try{
      $public=$signer.ExportSubjectPublicKeyInfo()
      if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($public)).ToLowerInvariant() -cne $pin){throw 'Original project key fingerprint mismatch.'}
      # Create a new protected directory with the same exact DACL shape
      # required by the coordinator. No ACL changes to any existing path.
      $security=[Security.AccessControl.DirectorySecurity]::new()
      $security.SetOwner($user)
      $security.SetAccessRuleProtection($true,$false)
      foreach($sid in $trusted){
        $rule=[Security.AccessControl.FileSystemAccessRule]::new($sid,[Security.AccessControl.FileSystemRights]::FullControl,
          [Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit',[Security.AccessControl.PropagationFlags]::None,
          [Security.AccessControl.AccessControlType]::Allow)
        $security.AddAccessRule($rule)
      }
      $readRule=[Security.AccessControl.FileSystemAccessRule]::new($recipient,[Security.AccessControl.FileSystemRights]'ReadAndExecute',[Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit',[Security.AccessControl.PropagationFlags]::None,[Security.AccessControl.AccessControlType]::Allow)
      $security.AddAccessRule($readRule)
      [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($destination),$security)
      $acl=Get-Acl -LiteralPath $destination
      if(-not $acl.AreAccessRulesProtected -or -not $acl.AreAccessRulesCanonical){throw 'New release folder permissions require review.'}
      $rules=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
      if($rules.Count -ne ($trusted.Count+1)){throw 'Unexpected release directory permissions.'}
      foreach($rule in $rules){
        if($rule.IdentityReference.Value -eq $recipient.Value){
          if($rule.IsInherited -or $rule.AccessControlType -ne 'Allow' -or $rule.FileSystemRights -ne ([Security.AccessControl.FileSystemRights]'ReadAndExecute' -bor [Security.AccessControl.FileSystemRights]::Synchronize) -or $rule.InheritanceFlags -ne 'ContainerInherit,ObjectInherit' -or $rule.PropagationFlags -ne 'None'){throw 'Unexpected recipient permissions.'}
          continue
        }
        if($rule.IdentityReference.Value -notin $trusted.Value -or $rule.IsInherited -or $rule.AccessControlType -ne 'Allow' -or $rule.FileSystemRights -ne 'FullControl' -or $rule.InheritanceFlags -ne 'ContainerInherit,ObjectInherit' -or $rule.PropagationFlags -ne 'None'){throw 'Unexpected release directory ACL.'}
      }
      foreach($name in @('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','inventory.json')){
        $target=Join-Path $destination $name
        [IO.File]::Copy((Join-Path $source $name),$target,$false)
        ReviewFile $target $expected[$name] ($name.EndsWith('.exe'))
      }
      [IO.File]::Copy((Join-Path $source 'CRC.Uninstall.exe'),(Join-Path $destination 'CRC.Uninstall.exe'),$false)
      ReviewFile (Join-Path $destination 'CRC.Uninstall.exe') $helper $true
      Copy-Item -LiteralPath (Join-Path $source 'payload') -Destination $destination -Recurse -ErrorAction Stop
      & python (Join-Path $repo 'tools/release/validate_install_payload.py') (Join-Path $destination 'inventory.json') --expected-sha256 $inventory --payload-root (Join-Path $destination 'payload')
      if($LASTEXITCODE -ne 0){throw 'Transfer payload verification failed.'}
      ReviewFile (Join-Path $destination 'payload\CRC.PracticeManager.exe') $desktop $true
      $now=[DateTimeOffset]::UtcNow
      $release=[ordered]@{
        format='CRC-Detached-Installer-Evidence-v3';product='CRC.PracticeManager.win-x64';operation='--install'
        commit=$commit;inventory=$inventory;previousInventory=$null
        uninstallerSha256=$helper;packageSha256=$package;coordinatorSha256=$helper
        notBeforeUnix=$now.AddMinutes(-5).ToUnixTimeSeconds();expiresUnix=$now.AddDays(2).ToUnixTimeSeconds()
        desktopSha256=$desktop;packagePublisherSha256='unsigned';coordinatorPublisherSha256='unsigned'
        uninstallerPublisherSha256='unsigned';desktopPublisherSha256='unsigned'
      }
      $launch=[ordered]@{
        format='CRC-Installed-Launch-v3';product='CRC.PracticeManager.win-x64';commit=$commit;inventory=$inventory
        desktopSha256=$desktop;desktopPublisherSha256='unsigned';uninstallerSha256=$helper
        uninstallerPublisherSha256='unsigned';purpose='approved-production-launch'
      }
      function WriteNew([string]$name,[byte[]]$bytes){
        $stream=[IO.File]::Open((Join-Path $destination $name),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{$stream.Write($bytes,0,$bytes.Length);$stream.Flush($true)}finally{$stream.Dispose()}
      }
      $utf8=[Text.UTF8Encoding]::new($false)
      foreach($pair in @(@{name='release';doc=$release},@{name='launch';doc=$launch})){
        $raw=$utf8.GetBytes((ConvertTo-Json -InputObject $pair.doc -Depth 4 -Compress))
        $signature=$signer.SignData($raw,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
        if($signature.Length -ne 64 -or -not $signer.VerifyData($raw,$signature,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)){throw 'Metadata signature failed local verification.'}
        WriteNew ($pair.name+'.json') $raw
        WriteNew ($pair.name+'.sig') $signature
      }
      WriteNew 'release.spki' $public
      Write-Host 'OWNER TRANSFER PREPARED'
      Write-Host "Exact source: $commit"
      Write-Host "Restricted transfer folder: $destination"
      Write-Host "Install authorization expires UTC: $($now.AddDays(2).ToString('o'))"
      Write-Host 'No executable launched. Keep all authorization files private. No public distribution authorized.'
    }finally{$signer.Dispose()}
  }finally{$key.Dispose()}
}finally{$identity.Dispose()}
){throw 'Invalid scan identifier.'}
$source=Join-Path $env:PUBLIC 'CRC-Attested-Owner-Review-46832076608'
$destination=Join-Path $env:PUBLIC 'CRC-Attested-Recipient-Transfer-46832076608'
$recipient=([Security.Principal.NTAccount]::new($env:COMPUTERNAME,$RecipientAccount)).Translate([Security.Principal.SecurityIdentifier])
$profile=[Environment]::GetFolderPath('LocalApplicationData')
if(Test-Path -LiteralPath $destination){throw 'Private install folder already exists. Preserve it for review.'}
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
try{
  $principal=[Security.Principal.WindowsPrincipal]::new($identity)
  if($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use ordinary non-elevated PowerShell 7 in the same Windows account that owns the project key.'}
  $user=$identity.User
  if($user.Value -eq $recipient.Value){throw 'Run only in original owner account.'}
  $trusted=@($user,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'),[Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
  $status=Get-MpComputerStatus
  if(-not $status.AntivirusEnabled -or -not $status.AMServiceEnabled -or -not $status.RealTimeProtectionEnabled -or -not $status.IsTamperProtected -or $status.AMRunningMode -ne 'Normal'){throw 'Active Defender and tamper protection required.'}
  $age=((Get-Date)-$status.AntivirusSignatureLastUpdated).TotalHours
  if($age -lt 0 -or $age -gt 48){throw 'Current Defender definitions required.'}
  if(@(Get-NetFirewallProfile | Where-Object { -not $_.Enabled }).Count -ne 0){throw 'Firewall profile disabled. Stop for review.'}
  # Reconfirm original scan events, not a new scan or a different candidate.
  $events=@(Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-Windows Defender/Operational';Id=1000,1001;StartTime=[datetime]'2026-12-01'} -ErrorAction Stop | Where-Object {$_.Message -match [regex]::Escape($scanId)})
  $starts=@($events | Where-Object {$_.Id -eq 1000 -and $_.Message -match [regex]::Escape($ScannedCandidateDirectory)})
  $ends=@($events | Where-Object {$_.Id -eq 1001})
  if($starts.Count -ne 1 -or $ends.Count -ne 1 -or $ends[0].RecordId -le $starts[0].RecordId){throw 'Original exact-candidate scan event pair unavailable.'}
  $bad=@(Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-Windows Defender/Operational';Id=1002,1005,1116,1117,1118,1119;StartTime=$starts[0].TimeCreated} -ErrorAction SilentlyContinue | Where-Object {$_.RecordId -ge $starts[0].RecordId -and $_.RecordId -le $ends[0].RecordId})
  if($bad.Count -ne 0){throw 'Detection or interruption during original scan requires review.'}
  function ReviewPath([string]$path){
    $item=Get-Item -LiteralPath $path -Force
    while($null -ne $item){
      if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Redirected path requires review.'}
      $parent=Split-Path -Parent $item.FullName
      if(-not $parent -or $parent -eq $item.FullName){break}
      $item=Get-Item -LiteralPath $parent -Force
    }
  }
  ReviewPath $source
  ReviewPath $HOME
  ReviewPath $env:PUBLIC
  $top=@(Get-ChildItem -LiteralPath $source -Force)
  if($top.Count -ne 5 -or (Compare-Object ($top.Name | Sort-Object) (@('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','CRC.Uninstall.exe','inventory.json','payload') | Sort-Object))){throw 'Unexpected candidate contents.'}
  $expected=[ordered]@{
    'CRC-Practice-Manager-Setup.exe'=$package
    'CRC.InstallerCoordinator.exe'=$helper
    'CRC.Uninstall.exe'=$helper
    'payload\CRC.PracticeManager.exe'=$desktop
    'inventory.json'=$inventory
  }
  function ReviewFile([string]$path,[string]$hash,[bool]$executable){
    ReviewPath $path
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $hash){throw "Exact scanned digest mismatch: $path"}
    if($executable){
      $sig=Get-AuthenticodeSignature -LiteralPath $path
      if($sig.Status -ne 'NotSigned' -or $null -ne $sig.SignerCertificate){throw 'Unexpected signature status; no fallback.'}
      # Do not strip or bypass Mark-of-the-Web or any downloaded-file warning.
      if(Get-Item -LiteralPath $path -Stream Zone.Identifier -ErrorAction SilentlyContinue){throw 'File has an Internet-zone mark. Stop for review.'}
    }
  }
  foreach($entry in $expected.GetEnumerator()){ReviewFile (Join-Path $source $entry.Key) $entry.Value ($entry.Key.EndsWith('.exe'))}
  $repo=Join-Path $PSScriptRoot '../..'
  & python (Join-Path $repo 'tools/release/validate_install_payload.py') (Join-Path $source 'inventory.json') --expected-sha256 $inventory --payload-root (Join-Path $source 'payload')
  if($LASTEXITCODE -ne 0){throw 'Full scanned payload no longer matches inventory.'}
  $provider=[Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
  $keyName='CRC Practice Manager Project Release Approval V1'
  if(-not [Security.Cryptography.CngKey]::Exists($keyName,$provider,[Security.Cryptography.CngKeyOpenOptions]::None)){throw 'Original owner key unavailable; do not generate a replacement.'}
  $key=[Security.Cryptography.CngKey]::Open($keyName,$provider,[Security.Cryptography.CngKeyOpenOptions]::None)
  try{
    if($key.Algorithm -ne [Security.Cryptography.CngAlgorithm]::ECDsaP256 -or $key.ExportPolicy -ne [Security.Cryptography.CngExportPolicies]::None -or $key.IsMachineKey -or $key.IsEphemeral){throw 'Unexpected key configuration.'}
    $signer=[Security.Cryptography.ECDsaCng]::new($key)
    try{
      $public=$signer.ExportSubjectPublicKeyInfo()
      if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($public)).ToLowerInvariant() -cne $pin){throw 'Original project key fingerprint mismatch.'}
      # Create a new protected directory with the same exact DACL shape
      # required by the coordinator. No ACL changes to any existing path.
      $security=[Security.AccessControl.DirectorySecurity]::new()
      $security.SetOwner($user)
      $security.SetAccessRuleProtection($true,$false)
      foreach($sid in $trusted){
        $rule=[Security.AccessControl.FileSystemAccessRule]::new($sid,[Security.AccessControl.FileSystemRights]::FullControl,
          [Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit',[Security.AccessControl.PropagationFlags]::None,
          [Security.AccessControl.AccessControlType]::Allow)
        $security.AddAccessRule($rule)
      }
      $readRule=[Security.AccessControl.FileSystemAccessRule]::new($recipient,[Security.AccessControl.FileSystemRights]'ReadAndExecute',[Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit',[Security.AccessControl.PropagationFlags]::None,[Security.AccessControl.AccessControlType]::Allow)
      $security.AddAccessRule($readRule)
      [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($destination),$security)
      $acl=Get-Acl -LiteralPath $destination
      if(-not $acl.AreAccessRulesProtected -or -not $acl.AreAccessRulesCanonical){throw 'New release folder permissions require review.'}
      $rules=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
      if($rules.Count -ne ($trusted.Count+1)){throw 'Unexpected release directory permissions.'}
      foreach($rule in $rules){
        if($rule.IdentityReference.Value -eq $recipient.Value){
          if($rule.IsInherited -or $rule.AccessControlType -ne 'Allow' -or $rule.FileSystemRights -ne ([Security.AccessControl.FileSystemRights]'ReadAndExecute' -bor [Security.AccessControl.FileSystemRights]::Synchronize) -or $rule.InheritanceFlags -ne 'ContainerInherit,ObjectInherit' -or $rule.PropagationFlags -ne 'None'){throw 'Unexpected recipient permissions.'}
          continue
        }
        if($rule.IdentityReference.Value -notin $trusted.Value -or $rule.IsInherited -or $rule.AccessControlType -ne 'Allow' -or $rule.FileSystemRights -ne 'FullControl' -or $rule.InheritanceFlags -ne 'ContainerInherit,ObjectInherit' -or $rule.PropagationFlags -ne 'None'){throw 'Unexpected release directory ACL.'}
      }
      foreach($name in @('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','inventory.json')){
        $target=Join-Path $destination $name
        [IO.File]::Copy((Join-Path $source $name),$target,$false)
        ReviewFile $target $expected[$name] ($name.EndsWith('.exe'))
      }
      [IO.File]::Copy((Join-Path $source 'CRC.Uninstall.exe'),(Join-Path $destination 'CRC.Uninstall.exe'),$false)
      ReviewFile (Join-Path $destination 'CRC.Uninstall.exe') $helper $true
      Copy-Item -LiteralPath (Join-Path $source 'payload') -Destination $destination -Recurse -ErrorAction Stop
      & python (Join-Path $repo 'tools/release/validate_install_payload.py') (Join-Path $destination 'inventory.json') --expected-sha256 $inventory --payload-root (Join-Path $destination 'payload')
      if($LASTEXITCODE -ne 0){throw 'Transfer payload verification failed.'}
      ReviewFile (Join-Path $destination 'payload\CRC.PracticeManager.exe') $desktop $true
      $now=[DateTimeOffset]::UtcNow
      $release=[ordered]@{
        format='CRC-Detached-Installer-Evidence-v3';product='CRC.PracticeManager.win-x64';operation='--install'
        commit=$commit;inventory=$inventory;previousInventory=$null
        uninstallerSha256=$helper;packageSha256=$package;coordinatorSha256=$helper
        notBeforeUnix=$now.AddMinutes(-5).ToUnixTimeSeconds();expiresUnix=$now.AddDays(2).ToUnixTimeSeconds()
        desktopSha256=$desktop;packagePublisherSha256='unsigned';coordinatorPublisherSha256='unsigned'
        uninstallerPublisherSha256='unsigned';desktopPublisherSha256='unsigned'
      }
      $launch=[ordered]@{
        format='CRC-Installed-Launch-v3';product='CRC.PracticeManager.win-x64';commit=$commit;inventory=$inventory
        desktopSha256=$desktop;desktopPublisherSha256='unsigned';uninstallerSha256=$helper
        uninstallerPublisherSha256='unsigned';purpose='approved-production-launch'
      }
      function WriteNew([string]$name,[byte[]]$bytes){
        $stream=[IO.File]::Open((Join-Path $destination $name),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{$stream.Write($bytes,0,$bytes.Length);$stream.Flush($true)}finally{$stream.Dispose()}
      }
      $utf8=[Text.UTF8Encoding]::new($false)
      foreach($pair in @(@{name='release';doc=$release},@{name='launch';doc=$launch})){
        $raw=$utf8.GetBytes((ConvertTo-Json -InputObject $pair.doc -Depth 4 -Compress))
        $signature=$signer.SignData($raw,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
        if($signature.Length -ne 64 -or -not $signer.VerifyData($raw,$signature,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)){throw 'Metadata signature failed local verification.'}
        WriteNew ($pair.name+'.json') $raw
        WriteNew ($pair.name+'.sig') $signature
      }
      WriteNew 'release.spki' $public
      Write-Host 'OWNER TRANSFER PREPARED'
      Write-Host "Exact source: $commit"
      Write-Host "Restricted transfer folder: $destination"
      Write-Host "Install authorization expires UTC: $($now.AddDays(2).ToString('o'))"
      Write-Host 'No executable launched. Keep all authorization files private. No public distribution authorized.'
    }finally{$signer.Dispose()}
  }finally{$key.Dispose()}
}finally{$identity.Dispose()}
