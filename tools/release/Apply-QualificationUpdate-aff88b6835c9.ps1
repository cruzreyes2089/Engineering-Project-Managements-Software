# Recipient-side verification, then explicit private synthetic install confirmation.
# Same-machine transfer of exact previously scanned package; no repeated scan.
# Coordinator revalidates every extracted payload file before installing.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($env:OS -ne 'Windows_NT' -or $env:USERNAME -ne 'CRCQualification54'){throw 'Use the dedicated qualification account.'}
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
try {
 $principal=[Security.Principal.WindowsPrincipal]::new($identity)
 if($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use non-elevated PowerShell 7.'}
 $profile=[Environment]::GetFolderPath('LocalApplicationData')
 foreach($name in @('Programs\CRC Practice Manager','CRC Practice Manager DATA','CRC Practice Manager WORKSPACE')){
  if(-not (Test-Path -LiteralPath (Join-Path $profile $name) -PathType Container)){throw "Existing installation or workspace missing: $name"}
 }
 if(Test-Path -LiteralPath (Join-Path $profile 'CRC Practice Manager INSTALL STAGING')){throw 'Unfinished staging exists; preserve it.'}
 if(@(Get-Process -Name 'CRC.PracticeManager' -ErrorAction SilentlyContinue | Where-Object {$_.SessionId -eq [Diagnostics.Process]::GetCurrentProcess().SessionId}).Count -ne 0){throw 'Close CRC Practice Manager completely before updating.'}
 $transfer=Join-Path $env:PUBLIC 'CRC-Qualification-Transfer-aff88b6835c9'
 $root=Join-Path $HOME 'CRC-Private-Qualification-aff88b6835c9'
 $install=Join-Path $root 'install'
 $commit='aff88b6835c9e1f2b2366c35c2d22abb38a4ee51'
 $pin='3d4333d471462cf45461362541871909ec6e7b7730f542c9564491cd4b23f317'
 $inventory='89818b03df0078fe99dd0437384a2120de1b7a082655035ecd66e795b08361fd'
 $desktop='34fd919c32dacb8701fbe847e368da831c4dd605f0d85a76a1298195de739ce6'
 $helper='4823bc943f37abd32312fd8428c5157f7655aae569e4a647931b0fe67875aed7'
 $package='8acd10264e6e2df14f6875e2ffcf94caf6a13d2ad8e73c859e5c05757af2c274'
 $hashes=[ordered]@{'CRC-Practice-Manager-Setup.exe'=$package;'CRC.InstallerCoordinator.exe'=$helper;'inventory.json'=$inventory}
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
     if($doc.format -cne 'CRC-Detached-Schema54-Update-v1' -or $doc.operation -cne '--upgrade' -or $doc.previousInventory -cne '226105052c317469f8c778d931605a5b25137621980681951aebae1d4fbcc9dc' -or $doc.packageSha256 -cne $package -or $doc.coordinatorSha256 -cne $helper -or $doc.packagePublisherSha256 -cne 'unsigned' -or $doc.coordinatorPublisherSha256 -cne 'unsigned' -or $now -lt $doc.notBeforeUnix -or $now -ge $doc.expiresUnix){throw 'Install evidence invalid or expired.'}
    }else{
     if($doc.format -cne 'CRC-Installed-Launch-v3' -or $doc.purpose -cne 'approved-production-launch'){throw 'Launch evidence mismatch.'}
    }
   }
  }finally{$ec.Dispose()}
 }
 CheckControls
 CheckPath $transfer
 CheckPath $HOME
 $expectedNames=@('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','inventory.json','release.json','release.sig','launch.json','launch.sig','release.spki')
 $top=@(Get-ChildItem -LiteralPath $transfer -Force)
 if($top.Count -ne $expectedNames.Count -or (Compare-Object ($top.Name | Sort-Object) ($expectedNames | Sort-Object))){throw 'Unexpected transfer contents.'}
 foreach($entry in $hashes.GetEnumerator()){CheckFile (Join-Path $transfer $entry.Key) $entry.Value}
 foreach($name in @('release.json','release.sig','launch.json','launch.sig','release.spki')){CheckPath (Join-Path $transfer $name)}
 CheckEvidence $transfer
 NewPrivate $root
 NewPrivate $install
 foreach($name in @('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','inventory.json')){
  [IO.File]::Copy((Join-Path $transfer $name),(Join-Path $install $name),$false)
  CheckFile (Join-Path $install $name) $hashes[$name]
 }
 foreach($name in @('release.json','release.sig','launch.json','launch.sig','release.spki')){
  [IO.File]::Copy((Join-Path $transfer $name),(Join-Path $install $name),$false)
 }
 CheckEvidence $install
 Write-Host 'RECIPIENT UPDATE PREPARED'
 Write-Host "Private installation folder: $install"
 $approval=Read-Host 'Confirm existing synthetic workspace, application closed, and normal Windows security controls. Type UPDATE to proceed; anything else stops'
 if($approval -cne 'UPDATE'){Write-Host 'No executable launched.';return}
 CheckControls
 foreach($entry in $hashes.GetEnumerator()){CheckFile (Join-Path $install $entry.Key) $entry.Value}
 CheckEvidence $install
 $process=Start-Process -FilePath (Join-Path $install 'CRC.InstallerCoordinator.exe') -ArgumentList '--upgrade' -WorkingDirectory $install -Wait -PassThru
 Write-Host "Installer exit code: $($process.ExitCode)"
 if($process.ExitCode -ne 0){throw 'Installation did not complete; preserve evidence, no automatic retry.'}
 Write-Host 'PRIVATE SYNTHETIC UPDATE COMPLETED; no public or production release authorized.'
}finally{$identity.Dispose()}
