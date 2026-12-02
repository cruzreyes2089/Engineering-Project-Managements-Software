# Transfer the exact scanned candidate to the original key custodian, without executing any product binary.
param([Parameter(Mandatory=$true)][string]$OwnerAccount)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($env:OS -ne 'Windows_NT'){throw 'Windows required.'}
$source=Join-Path $HOME 'CRC-Attested-Candidate-46832076608'
$destination=Join-Path $env:PUBLIC 'CRC-Attested-Owner-Review-46832076608'
$inventory='1849016ff73e0259883add8e02657cfddacb181046d745bbed4f5b2f6e722569'
$expected=[ordered]@{'CRC-Practice-Manager-Setup.exe'='1e9780c727512570a6bd00a8b417d4423ffe99a2be4767d2a5b5902f905fa8e4';'CRC.InstallerCoordinator.exe'='57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a';'CRC.Uninstall.exe'='57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a';'payload\CRC.PracticeManager.exe'='925398d2b2f169a7b801ee8561d53e80061c9c7f0ec7aab4ae6b0ad916b29869';'inventory.json'=$inventory}
if(Test-Path -LiteralPath $destination){throw 'Existing transfer; preserve it.'}
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
try {
 $principal=[Security.Principal.WindowsPrincipal]::new($identity)
 if($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use non-elevated PowerShell.'}
 $owner=([Security.Principal.NTAccount]::new($env:COMPUTERNAME,$OwnerAccount)).Translate([Security.Principal.SecurityIdentifier])
 if($owner.Value -eq $identity.User.Value){throw 'Different original key custodian required.'}
 $controls=Get-MpComputerStatus
 if(!$controls.AntivirusEnabled -or !$controls.RealTimeProtectionEnabled -or !$controls.AMServiceEnabled -or !$controls.IsTamperProtected){throw 'Defender preflight failed.'}
 function CheckPath([string]$path){
  $i=Get-Item -LiteralPath $path -Force
  while($null -ne $i){
   if($i.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Redirected path.'}
   $p=Split-Path -Parent $i.FullName
   if(!$p -or $p -eq $i.FullName){break}
   $i=Get-Item -LiteralPath $p -Force
  }
 }
 CheckPath $source
 CheckPath $env:PUBLIC
 $names=@('CRC-Practice-Manager-Setup.exe','CRC.InstallerCoordinator.exe','CRC.Uninstall.exe','inventory.json','payload')
 $top=@(Get-ChildItem -LiteralPath $source -Force)
 if($top.Count -ne 5 -or (Compare-Object ($top.Name|Sort-Object) ($names|Sort-Object))){throw 'Unexpected candidate contents.'}
 function Review([string]$dir){
  foreach($e in $expected.GetEnumerator()){
   $p=Join-Path $dir $e.Key
   CheckPath $p
   if((Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant() -cne $e.Value){throw 'Candidate digest mismatch.'}
   if($p.EndsWith('.exe')){
    if((Get-AuthenticodeSignature -LiteralPath $p).Status -ne 'NotSigned' -or (Get-Item -LiteralPath $p -Stream Zone.Identifier -ErrorAction SilentlyContinue)){throw 'Unexpected executable trust state; stop.'}
   }
  }
  & python (Join-Path $PSScriptRoot 'validate_install_payload.py') (Join-Path $dir 'inventory.json') --expected-sha256 $inventory --payload-root (Join-Path $dir 'payload')
  if($LASTEXITCODE -ne 0){throw 'Full payload verification failed.'}
 }
 Review $source
 $acl=[Security.AccessControl.DirectorySecurity]::new()
 $acl.SetOwner($identity.User)
 $acl.SetAccessRuleProtection($true,$false)
 $trusted=@($identity.User,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'),[Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
 foreach($sid in $trusted){$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))}
 $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($owner,'ReadAndExecute','ContainerInherit,ObjectInherit','None','Allow'))
 [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($destination),$acl)
 $actual=Get-Acl -LiteralPath $destination
 $rules=@($actual.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 if(!$actual.AreAccessRulesProtected -or !$actual.AreAccessRulesCanonical -or $actual.GetOwner([Security.Principal.SecurityIdentifier]).Value -ne $identity.User.Value -or $rules.Count -ne 4){throw 'Transfer ACL mismatch.'}
 foreach($rule in $rules){
  if($rule.IsInherited -or $rule.AccessControlType -ne 'Allow' -or $rule.InheritanceFlags -ne 'ContainerInherit,ObjectInherit' -or $rule.PropagationFlags -ne 'None'){throw 'Transfer ACL mismatch.'}
  if($rule.IdentityReference.Value -eq $owner.Value){if($rule.FileSystemRights -ne ([Security.AccessControl.FileSystemRights]'ReadAndExecute' -bor [Security.AccessControl.FileSystemRights]::Synchronize)){throw 'Owner access mismatch.'}}
  elseif($rule.IdentityReference.Value -notin $trusted.Value -or $rule.FileSystemRights -ne 'FullControl'){throw 'Transfer ACL mismatch.'}
 }
 foreach($name in $names){Copy-Item -LiteralPath (Join-Path $source $name) -Destination $destination -Recurse -ErrorAction Stop}
 Review $destination
 Write-Host 'PASS: protected owner review transfer prepared. No installation or executable launch.'
}finally{$identity.Dispose()}
