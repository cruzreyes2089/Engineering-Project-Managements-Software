# Owner-approved private qualification of one exact scanned candidate.
# Does not launch anything, change OS security controls, upload, rebuild or
# authorize a public release. The resulting records enable real installation
# and normal startup: keep the complete authorization folder private.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($env:OS -ne 'Windows_NT'){throw 'Windows required.'}
$commit='d2bed7327fd35b4e4dd13b648d38d9d91ad20765'
$pin='3d4333d471462cf45461362541871909ec6e7b7730f542c9564491cd4b23f317'
$inventory='79130e2712f616721e4aa0036aea1dd764c64fe5bce445f722499090d1a5d91f'
$desktop='c765e085d751dd8287dd80d6b39344b5066210f3efca3730e36842b195b73647'
$helper='2af2bb83e41fabcbcb17d1c228c9fc736934046489782d3fb408824ba39a0137'
$package='132c6617296c97aa3e9a3b45394f7b9a38b50ba5fee9f6efaf3371bb52c91e20'
$scanId='{34AD944F-A6C2-4E14-97F6-E912EFC69088}'
$source=Join-Path $HOME 'CRC-Final-Candidate-d2bed7327fd3'
$destination=Join-Path $HOME 'CRC-Private-Install-d2bed7327fd3'
$profile=[Environment]::GetFolderPath('LocalApplicationData')
if(Test-Path -LiteralPath $destination){throw 'Private install folder already exists. Preserve it for review.'}
foreach($name in @('Programs\CRC Practice Manager','CRC Practice Manager DATA','CRC Practice Manager WORKSPACE','CRC Practice Manager INSTALL STAGING','CRC Practice Manager INSTALL HISTORY')){
  if(Test-Path -LiteralPath (Join-Path $profile $name)){throw "Existing installation or workspace: $name. Stop; no data changed."}
}
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
try{
  $principal=[Security.Principal.WindowsPrincipal]::new($identity)
  if($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use ordinary non-elevated PowerShell 7 in the same Windows account that owns the project key.'}
  $user=$identity.User
  $trusted=@($user,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'),[Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
  $status=Get-MpComputerStatus
  if(-not $status.AntivirusEnabled -or -not $status.AMServiceEnabled -or -not $status.RealTimeProtectionEnabled -or -not $status.IsTamperProtected -or $status.AMRunningMode -ne 'Normal'){throw 'Active Defender and tamper protection required.'}
  $age=((Get-Date)-$status.AntivirusSignatureLastUpdated).TotalHours
  if($age -lt 0 -or $age -gt 48){throw 'Current Defender definitions required.'}
  if(@(Get-NetFirewallProfile | Where-Object { -not $_.Enabled }).Count -ne 0){throw 'Firewall profile disabled. Stop for review.'}
  # Reconfirm original scan events, not a new scan or a different candidate.
  $events=@(Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-Windows Defender/Operational';Id=1000,1001;StartTime=[datetime]'2026-11-30'} -ErrorAction Stop | Where-Object {$_.Message -match [regex]::Escape($scanId)})
  $starts=@($events | Where-Object {$_.Id -eq 1000 -and $_.Message -match [regex]::Escape($source)})
  $ends=@($events | Where-Object {$_.Id -eq 1001})
  if($starts.Count -ne 1 -or $ends.Count -ne 1 -or $ends[0].RecordId -le $starts[0].RecordId){throw 'Original exact-candidate scan event pair unavailable.'}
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
      $approval = Read-Host 'Confirm exact-artifact private synthetic qualification only, zero threats, and independent review of the applicable installation authorization requirements. Type YES to authorize this exact candidate'
      if($approval -cne 'YES'){throw 'Exact candidate authorization not granted.'}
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
      [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($destination),$security)
      $acl=Get-Acl -LiteralPath $destination
      if(-not $acl.AreAccessRulesProtected -or -not $acl.AreAccessRulesCanonical){throw 'New release folder permissions require review.'}
      $rules=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
      if($rules.Count -ne $trusted.Count){throw 'Unexpected release directory permissions.'}
      foreach($rule in $rules){
        if($rule.IdentityReference.Value -notin $trusted.Value -or $rule.IsInherited -or $rule.AccessControlType -ne 'Allow' -or $rule.FileSystemRights -ne 'FullControl' -or $rule.InheritanceFlags -ne 'ContainerInherit,ObjectInherit' -or $rule.PropagationFlags -ne 'None'){throw 'Unexpected release directory ACL.'}
      }
      foreach($name in @('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','inventory.json')){
        $target=Join-Path $destination $name
        [IO.File]::Copy((Join-Path $source $name),$target,$false)
        ReviewFile $target $expected[$name] ($name.EndsWith('.exe'))
      }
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
      Write-Host 'PRIVATE QUALIFICATION AUTHORIZATION PREPARED'
      Write-Host "Exact source: $commit"
      Write-Host "Private installation folder: $destination"
      Write-Host "Install authorization expires UTC: $($now.AddDays(2).ToString('o'))"
      Write-Host 'No executable launched. Keep all authorization files private. No public distribution authorized.'
    }finally{$signer.Dispose()}
  }finally{$key.Dispose()}
}finally{$identity.Dispose()}
