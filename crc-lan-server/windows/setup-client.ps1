# Run ONCE on each employee PC: right-click this file > Run with PowerShell (it asks for Administrator).
# Put this whole 'windows' folder and ca.crt on a USB stick (or a shared folder), then run from there.
#   Example:  .\setup-client.ps1 -Server DESKTOP-IG33BJ2 -Share '\\DESKTOP-IG33BJ2\Projects'
param(
  [Parameter(Mandatory)][string]$Server,
  [Parameter(Mandatory)][string]$Share,
  [string]$Account = 'crcfiles',
  [string]$Cert = (Join-Path $PSScriptRoot '..\ca.crt'),
  [int]$Port = 8750
)
$ErrorActionPreference = 'Stop'
try {
  $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
  if (-not $isAdmin) { Write-Host 'Restarting as Administrator...'; Start-Process powershell -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Server `"$Server`" -Share `"$Share`" -Account `"$Account`" -Cert `"$Cert`" -Port $Port"; return }
  if (-not (Test-Path $Cert)) { $Cert = Join-Path $PSScriptRoot 'ca.crt' }
  if (-not (Test-Path $Cert)) { throw "ca.crt not found. Copy it next to this script or pass -Cert <path>." }
  Write-Host '1/3 Installing the company certificate (so the browser shows a padlock)...'
  Import-Certificate -FilePath $Cert -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
  Write-Host "2/3 Saving the file-share login for $Server (stored in Windows Credential Manager)..."
  $sec = Read-Host "Password for $Server\$Account (nothing shows while you type)" -AsSecureString
  $pw = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
  cmdkey /add:$Server /user:"$Server\$Account" /pass:$pw | Out-Null
  if ($LASTEXITCODE -ne 0) { throw 'Could not save the login.' }
  Write-Host '3/3 Enabling the Open folder buttons...'
  & (Join-Path $PSScriptRoot 'install-folder-links.ps1') -Shares $Share
  Write-Host "`nDone. Open https://${Server}:$Port in Chrome or Edge."
  Write-Host "Test the share: press Win+R, type $Share and press Enter."
} catch { Write-Host "`nSetup failed: $_" -ForegroundColor Red }
finally { Read-Host "`nPress Enter to close" | Out-Null }
