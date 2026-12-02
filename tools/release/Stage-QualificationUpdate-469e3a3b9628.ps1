# Copy only exact scanned installation inputs into a new protected owner-readable transfer folder.
# No execution, signing, change to prior installation or original candidate.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($env:OS -ne 'Windows_NT' -or $env:USERNAME -ne 'CRCQualification53'){throw 'Use CRCQualification53.'}
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
try{
 $principal=[Security.Principal.WindowsPrincipal]::new($identity)
 if($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use ordinary PowerShell.'}
 $source=Join-Path $HOME 'CRC-Final-Candidate-469e3a3b9628'
 $destination=Join-Path $env:PUBLIC 'CRC-Qualification-Ingress-469e3a3b9628'
 if(Test-Path -LiteralPath $destination){throw 'Ingress already exists; preserve it.'}
 $name='Cruz_Reyes_ACEMAGIC'
 if([string]::IsNullOrWhiteSpace($name)){throw 'Owner account required.'}
 $owner=([Security.Principal.NTAccount]::new($env:COMPUTERNAME,$name)).Translate([Security.Principal.SecurityIdentifier])
 if($owner.Value -eq $identity.User.Value){throw 'Different original owner account required.'}
 function ReviewPath([string]$path){
  $item=Get-Item -LiteralPath $path -Force
  while($null -ne $item){
   if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Redirected path requires review.'}
   $parent=Split-Path -Parent $item.FullName
   if(-not $parent -or $parent -eq $item.FullName){break}
   $item=Get-Item -LiteralPath $parent -Force
  }
 }
 $expected=[ordered]@{
 'CRC-Practice-Manager-Setup.exe'='916587b163cf3eb3a69ad64ec6b92a04905439caa1d6486bede2dc1ec88eca28'
 'CRC.InstallerCoordinator.exe'='57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a'
 'inventory.json'='f34797fd71441ffcf48d88d97389ac4c90e3261e910e3448b1b97e9f66c995aa'
 }
 function CheckFile([string]$p,[string]$hash){
  ReviewPath $p
  if((Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant() -cne $hash){throw 'Exact digest mismatch.'}
  if($p.EndsWith('.exe')){
   $sig=Get-AuthenticodeSignature -LiteralPath $p
   if($sig.Status -ne 'NotSigned' -or $null -ne $sig.SignerCertificate){throw 'Unexpected signature state.'}
   if(Get-Item -LiteralPath $p -Stream Zone.Identifier -ErrorAction SilentlyContinue){throw 'Internet-zone mark; stop.'}
  }
 }
 ReviewPath $source
 ReviewPath $env:PUBLIC
 foreach($entry in $expected.GetEnumerator()){CheckFile (Join-Path $source $entry.Key) $entry.Value}
 $security=[Security.AccessControl.DirectorySecurity]::new()
 $security.SetOwner($identity.User)
 $security.SetAccessRuleProtection($true,$false)
 $trusted=@($identity.User,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'),[Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
 foreach($sid in $trusted){
  $security.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,[Security.AccessControl.FileSystemRights]::FullControl,[Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit',[Security.AccessControl.PropagationFlags]::None,[Security.AccessControl.AccessControlType]::Allow))
 }
 $security.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($owner,[Security.AccessControl.FileSystemRights]::ReadAndExecute,[Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit',[Security.AccessControl.PropagationFlags]::None,[Security.AccessControl.AccessControlType]::Allow))
 [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($destination),$security)
 $acl=Get-Acl -LiteralPath $destination
 $rules=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 if(-not $acl.AreAccessRulesProtected -or -not $acl.AreAccessRulesCanonical -or $rules.Count -ne 4){throw 'Unexpected ingress ACL.'}
 foreach($rule in $rules){
  if($rule.IsInherited -or $rule.AccessControlType -ne 'Allow' -or $rule.InheritanceFlags -ne 'ContainerInherit,ObjectInherit' -or $rule.PropagationFlags -ne 'None'){throw 'Unexpected ingress ACL.'}
  if($rule.IdentityReference.Value -eq $owner.Value){
   if($rule.FileSystemRights -ne ([Security.AccessControl.FileSystemRights]::ReadAndExecute -bor [Security.AccessControl.FileSystemRights]::Synchronize)){throw 'Unexpected owner access.'}
  }elseif($rule.IdentityReference.Value -notin $trusted.Value -or $rule.FileSystemRights -ne 'FullControl'){throw 'Unexpected ingress access.'}
 }
 foreach($entry in $expected.GetEnumerator()){
  $target=Join-Path $destination $entry.Key
  [IO.File]::Copy((Join-Path $source $entry.Key),$target,$false)
  CheckFile $target $entry.Value
 }
 Write-Host 'EXACT INSTALLATION INPUTS TRANSFERRED TO ORIGINAL OWNER'
 Write-Host 'No application data, private key or executable execution. Original candidate unchanged.'
}finally{$identity.Dispose()}
