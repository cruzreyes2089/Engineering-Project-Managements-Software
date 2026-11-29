# Create or reopen the recovery custodian's local, non-exportable ECDSA P-256 metadata key.
# Never creates a Windows certificate, changes trust, signs executables,
# approves a release, uploads a key, or stores secrets in the source tree.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($env:OS -ne 'Windows_NT'){throw 'Windows required.'}
$name='CRC Practice Manager Independent Recovery Approval V1'
$provider=[Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
$options=[Security.Cryptography.CngKeyOpenOptions]::None
$created=$false
if([Security.Cryptography.CngKey]::Exists($name,$provider,$options)){
  $key=[Security.Cryptography.CngKey]::Open($name,$provider,$options)
}else{
  $params=[Security.Cryptography.CngKeyCreationParameters]::new()
  $params.Provider=$provider
  $params.ExportPolicy=[Security.Cryptography.CngExportPolicies]::None
  $params.KeyUsage=[Security.Cryptography.CngKeyUsages]::Signing
  $key=[Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256,$name,$params)
  $created=$true
}
try{
  if($key.Algorithm -ne [Security.Cryptography.CngAlgorithm]::ECDsaP256 -or
     $key.ExportPolicy -ne [Security.Cryptography.CngExportPolicies]::None -or
     $key.IsMachineKey -or $key.IsEphemeral -or
     ($key.KeyUsage -band [Security.Cryptography.CngKeyUsages]::Signing) -eq 0){
    throw 'Unexpected existing key configuration. No replacement or export.'
  }
  $signer=[Security.Cryptography.ECDsaCng]::new($key)
  try{
    $public=$signer.ExportSubjectPublicKeyInfo()
    $fingerprint=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($public)).ToLowerInvariant()
    Write-Host ('Recovery metadata key created: '+$created)
    Write-Host ('RECOVERY_PUBLIC_KEY_SHA256='+$fingerprint)
    Write-Host ('RECOVERY_PUBLIC_KEY_SPKI_BASE64='+[Convert]::ToBase64String($public))
    Write-Host 'Only these public values may be shared. Use a separate authorized recovery custodian/account from the project release signer. Private key remains in the current Windows user key store. No recovery or release approved.'
  }finally{$signer.Dispose()}
}finally{$key.Dispose()}
