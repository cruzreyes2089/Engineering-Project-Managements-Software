# Owner-side evidence preparation for separate standard local test account.
# No installation in the owner profile. Recipient preflight remains mandatory.
# Desktop payload reproduced in CI; installer/helper hashes are owner-reported scan evidence.
# Only three install inputs transferred; extraction coordinator verifies full payload at install.
# No independent approval. Original key retained, no private key transfer.
# Private synthetic testing only; no public distribution or production data.
# Does not launch anything, change OS security controls, upload, rebuild or
# authorize a public release. The resulting records enable real installation
# and normal startup: keep the complete authorization folder private.
param([switch]$ApprovePrivateSyntheticInstall)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if(-not $ApprovePrivateSyntheticInstall){throw 'Explicit owner approval of this exact private synthetic qualification candidate is required. No public distribution or live data.'}
if($env:OS -ne 'Windows_NT'){throw 'Windows required.'}
$commit='ef4ae71dd9c38d1167b3b545397bf552866b6e36'
$pin='3d4333d471462cf45461362541871909ec6e7b7730f542c9564491cd4b23f317'
$inventory='53afead6dfaddc2592db56b7780e66448c763b3c9fda4d49bf2d316a20b74930'
$desktop='0e8140e5e19b404cdd035b9c88308f5dd1810a0b57640b73a76d3c041c5a1b5b'
$helper='afffc0dcfde1c9ac2037a30e9a4f13870a52ba2c01193fdd1e7e076c306ac87e'
$package='b169434c4d371784d9da8111fa8014429737884e187fc914bf6ff76d7cff76d0'
$scanId='{EF3635ED-AEF7-40CD-B201-DF705EA90B89}'
$source=Join-Path $env:PUBLIC 'CRC-Qualification-Ingress-ef4ae71dd9c3'
$scannedSource='C:\Users\CRCQualification53\CRC-Final-Candidate-ef4ae71dd9c3'
$destination=Join-Path $env:PUBLIC 'CRC-Qualification-Transfer-ef4ae71dd9c3'
$recipient=([Security.Principal.NTAccount]::new($env:COMPUTERNAME,'CRCQualification54')).Translate([Security.Principal.SecurityIdentifier])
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
  $events=@(Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-Windows Defender/Operational';Id=1000,1001;StartTime=[datetime]'2026-11-30'} -ErrorAction Stop | Where-Object {$_.Message -match [regex]::Escape($scanId)})
  $starts=@($events | Where-Object {$_.Id -eq 1000 -and $_.Message -match [regex]::Escape($scannedSource)})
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
  if($top.Count -ne 3 -or (Compare-Object ($top.Name | Sort-Object) (@('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','inventory.json') | Sort-Object))){throw 'Unexpected candidate contents.'}
  $expected=[ordered]@{
    'CRC-Practice-Manager-Setup.exe'=$package
    'CRC.InstallerCoordinator.exe'=$helper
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
      $approval=Read-Host 'Confirm private synthetic SAME-SCHEMA UPDATE only, no independent approval, unsigned exact scanned package, no production or public distribution. Type YES'
      if($approval -cne 'YES'){throw 'Owner approval not granted.'}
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
      $now=[DateTimeOffset]::UtcNow
      $release=[ordered]@{
        format='CRC-Detached-Schema54-Update-v1';product='CRC.PracticeManager.win-x64';operation='--upgrade'
        commit=$commit;inventory=$inventory;previousInventory='a89f83fc10918e329cd6976d813af84f087009bec40c601084b2d99cf01a813e'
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
      Write-Host 'OWNER UPDATE TRANSFER PREPARED'
      Write-Host "Exact source: $commit"
      Write-Host "Restricted transfer folder: $destination"
      Write-Host "Install authorization expires UTC: $($now.AddDays(2).ToString('o'))"
      Write-Host 'No executable launched. Keep all authorization files private. No public distribution authorized.'
    }finally{$signer.Dispose()}
  }finally{$key.Dispose()}
}finally{$identity.Dispose()}
