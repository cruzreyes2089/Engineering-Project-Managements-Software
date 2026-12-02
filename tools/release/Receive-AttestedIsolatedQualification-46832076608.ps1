# Recipient-side verification only. No executable launch.
param([Parameter(Mandatory=$true)][string]$ExpectedAccount)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($env:OS -ne 'Windows_NT' -or $env:USERNAME -ne $ExpectedAccount){throw 'Use the dedicated qualification account.'}
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
try {
 $principal=[Security.Principal.WindowsPrincipal]::new($identity)
 if($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use non-elevated PowerShell 7.'}
 $profile=[Environment]::GetFolderPath('LocalApplicationData')
 foreach($name in @('Programs\CRC Practice Manager','CRC Practice Manager DATA','CRC Practice Manager WORKSPACE','CRC Practice Manager INSTALL STAGING','CRC Practice Manager INSTALL HISTORY')){
  if(Test-Path -LiteralPath (Join-Path $profile $name)){throw "Existing installation or workspace: $name"}
 }
 $transfer=Join-Path $env:PUBLIC 'CRC-Attested-Recipient-Transfer-46832076608'
 $root=Join-Path $HOME 'CRC-Attested-Private-Qualification-46832076608'
 $candidate=Join-Path $root 'candidate'
 $install=Join-Path $root 'install'
 $record=Join-Path $root 'expected.json'
 $commit='469e3a3b9628d21a08e85ed9292dabf810bf789f'
 $pin='3d4333d471462cf45461362541871909ec6e7b7730f542c9564491cd4b23f317'
 $inventory='1849016ff73e0259883add8e02657cfddacb181046d745bbed4f5b2f6e722569'
 $desktop='925398d2b2f169a7b801ee8561d53e80061c9c7f0ec7aab4ae6b0ad916b29869'
 $helper='57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a'
 $package='1e9780c727512570a6bd00a8b417d4423ffe99a2be4767d2a5b5902f905fa8e4'
 $hashes=[ordered]@{'CRC-Practice-Manager-Setup.exe'=$package;'CRC.InstallerCoordinator.exe'=$helper;'CRC.Uninstall.exe'=$helper;'inventory.json'=$inventory;'payload\CRC.PracticeManager.exe'=$desktop}
 function CheckPath([string]$path){
  $item=Get-Item -LiteralPath $path -Force
  while($null -ne $item){
   if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Redirected path.'}
   $parent=Split-Path -Parent $item.FullName
   if(-not $parent -or $parent -eq $item.FullName){break}
   $item=Get-Item -LiteralPath $parent -Force
  }
 }
 function CheckFile([string]$path,[string]$hash){
  CheckPath $path
  if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $hash){throw 'Exact digest mismatch.'}
  if($path.EndsWith('.exe')){
   $sig=Get-AuthenticodeSignature -LiteralPath $path
   if($sig.Status -ne 'NotSigned' -or $null -ne $sig.SignerCertificate){throw 'Unexpected Authenticode status.'}
   if(Get-Item -LiteralPath $path -Stream Zone.Identifier -ErrorAction SilentlyContinue){throw 'Internet-zone mark; stop for review.'}
  }
 }
 function CheckControls {
  $s=Get-MpComputerStatus
  if(-not $s.AntivirusEnabled -or -not $s.AMServiceEnabled -or -not $s.RealTimeProtectionEnabled -or -not $s.IsTamperProtected -or $s.AMRunningMode -ne 'Normal'){throw 'Active Defender and tamper protection required.'}
  $age=((Get-Date)-$s.AntivirusSignatureLastUpdated).TotalHours
  if($age -lt 0 -or $age -gt 48){throw 'Current definitions required.'}
  if(@(Get-NetFirewallProfile | Where-Object {-not $_.Enabled}).Count -ne 0){throw 'Firewall disabled.'}
 }
 function NewPrivate([string]$path){
  if(Test-Path -LiteralPath $path){throw 'Destination already exists; preserve for review.'}
  $acl=[Security.AccessControl.DirectorySecurity]::new()
  $acl.SetOwner($identity.User)
  $acl.SetAccessRuleProtection($true,$false)
  $trusted=@($identity.User,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'),[Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
  foreach($sid in $trusted){
   $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,[Security.AccessControl.FileSystemRights]::FullControl,[Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit',[Security.AccessControl.PropagationFlags]::None,[Security.AccessControl.AccessControlType]::Allow))
  }
  [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($path),$acl)
  $actual=Get-Acl -LiteralPath $path
  $rules=@($actual.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
  if(-not $actual.AreAccessRulesProtected -or -not $actual.AreAccessRulesCanonical -or $actual.GetOwner([Security.Principal.SecurityIdentifier]).Value -ne $identity.User.Value -or $rules.Count -ne 3){throw 'Private directory ACL failed.'}
  foreach($rule in $rules){
   if($rule.IdentityReference.Value -notin $trusted.Value -or $rule.IsInherited -or $rule.AccessControlType -ne 'Allow' -or $rule.FileSystemRights -ne 'FullControl' -or $rule.InheritanceFlags -ne 'ContainerInherit,ObjectInherit' -or $rule.PropagationFlags -ne 'None'){throw 'Private directory ACL mismatch.'}
  }
 }
 function CheckEvidence([string]$dir){
  $public=[IO.File]::ReadAllBytes((Join-Path $dir 'release.spki'))
  if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($public)).ToLowerInvariant() -cne $pin){throw 'Wrong project key.'}
  $ec=[Security.Cryptography.ECDsa]::Create()
  try{
   $read=0
   $ec.ImportSubjectPublicKeyInfo($public,[ref]$read)
   if($read -ne $public.Length -or $ec.KeySize -ne 256){throw 'Invalid project key.'}
   foreach($name in @('release','launch')){
    $raw=[IO.File]::ReadAllBytes((Join-Path $dir ($name+'.json')))
    $sig=[IO.File]::ReadAllBytes((Join-Path $dir ($name+'.sig')))
    if($raw.Length -gt 16384 -or $sig.Length -ne 64 -or -not $ec.VerifyData($raw,$sig,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)){throw 'Invalid evidence signature.'}
    $doc=[Text.Encoding]::UTF8.GetString($raw) | ConvertFrom-Json -AsHashtable
    if($doc.commit -cne $commit -or $doc.inventory -cne $inventory -or $doc.desktopSha256 -cne $desktop -or $doc.uninstallerSha256 -cne $helper -or $doc.product -cne 'CRC.PracticeManager.win-x64' -or $doc.desktopPublisherSha256 -cne 'unsigned' -or $doc.uninstallerPublisherSha256 -cne 'unsigned'){throw 'Evidence identity mismatch.'}
    if($name -eq 'release'){
     $now=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
     if($doc.format -cne 'CRC-Detached-Installer-Evidence-v3' -or $doc.operation -cne '--install' -or $null -ne $doc.previousInventory -or $doc.packageSha256 -cne $package -or $doc.coordinatorSha256 -cne $helper -or $doc.packagePublisherSha256 -cne 'unsigned' -or $doc.coordinatorPublisherSha256 -cne 'unsigned' -or $now -lt $doc.notBeforeUnix -or $now -ge $doc.expiresUnix){throw 'Install evidence invalid or expired.'}
    }else{
     if($doc.format -cne 'CRC-Installed-Launch-v3' -or $doc.purpose -cne 'approved-production-launch'){throw 'Launch evidence mismatch.'}
    }
   }
  }finally{$ec.Dispose()}
 }
 CheckControls
 CheckPath $transfer
 CheckPath $HOME
 $expectedNames=@('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','CRC.Uninstall.exe','inventory.json','payload','release.json','release.sig','launch.json','launch.sig','release.spki')
 $top=@(Get-ChildItem -LiteralPath $transfer -Force)
 if($top.Count -ne $expectedNames.Count -or (Compare-Object ($top.Name | Sort-Object) ($expectedNames | Sort-Object))){throw 'Unexpected transfer contents.'}
 foreach($entry in $hashes.GetEnumerator()){CheckFile (Join-Path $transfer $entry.Key) $entry.Value}
 $repo=Join-Path $PSScriptRoot '../..'
 & python (Join-Path $repo 'tools/release/validate_install_payload.py') (Join-Path $transfer 'inventory.json') --expected-sha256 $inventory --payload-root (Join-Path $transfer 'payload')
 if($LASTEXITCODE -ne 0){throw 'Transfer inventory failed.'}
 foreach($name in @('release.json','release.sig','launch.json','launch.sig','release.spki')){CheckPath (Join-Path $transfer $name)}
 CheckEvidence $transfer
 NewPrivate $root
 NewPrivate $candidate
 foreach($name in @('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','CRC.Uninstall.exe','inventory.json')){
  [IO.File]::Copy((Join-Path $transfer $name),(Join-Path $candidate $name),$false)
 }
 Copy-Item -LiteralPath (Join-Path $transfer 'payload') -Destination $candidate -Recurse -ErrorAction Stop
 foreach($entry in $hashes.GetEnumerator()){CheckFile (Join-Path $candidate $entry.Key) $entry.Value}
 # Expected hashes are pinned to the successful hosted attestation and owner scan.
 $expected=[ordered]@{format='CRC-Final-Scan-Expected-v1';sourceCommit=$commit;artifacts=[ordered]@{packageSha256=$package;coordinatorSha256=$helper;uninstallerSha256=$helper;desktopSha256=$desktop;inventorySha256=$inventory}}
 [IO.File]::WriteAllText($record,($expected | ConvertTo-Json -Depth 4 -Compress),[Text.UTF8Encoding]::new($false))
 & (Join-Path $repo 'tools/security/Invoke-FinalPackageStaticScan.ps1') -BundleDirectory $candidate -ExpectedRecord $record
 CheckControls
 NewPrivate $install
 foreach($name in @('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','inventory.json')){
  [IO.File]::Copy((Join-Path $candidate $name),(Join-Path $install $name),$false)
  CheckFile (Join-Path $install $name) $hashes[$name]
 }
 foreach($name in @('release.json','release.sig','launch.json','launch.sig','release.spki')){
  [IO.File]::Copy((Join-Path $transfer $name),(Join-Path $install $name),$false)
 }
 CheckEvidence $install
 Write-Host 'RECIPIENT QUALIFICATION PREPARED'
 Write-Host "Private installation folder: $install"
 Write-Host 'No executable launched. No public release authorized.'
}finally{$identity.Dispose()}
