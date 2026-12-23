# Run as Administrator on the HOST.  Usage:  .\update-host.ps1 -Zip C:\Downloads\CRC-Practice-Manager-Windows.zip
# Steps: stop server -> encrypted backup -> keep current program as .previous -> install new program -> start -> health check.
# If the health check fails, the previous program is restored automatically. Your data folder is never replaced.
param([Parameter(Mandatory=$true)][string]$Zip, [string]$Install = (Split-Path $PSScriptRoot -Parent), [string]$BackupDir = "$env:ProgramData\CRC\backups")
$ErrorActionPreference = 'Stop'
$cfg = Get-Content "$env:ProgramData\CRC\config.json" | ConvertFrom-Json
$exe = Join-Path $Install 'crc-server.exe'
if (-not (Test-Path $exe)) { throw "crc-server.exe not found in $Install. Run this script from the installed program folder, or pass -Install." }
if (-not (Test-Path $Zip)) { throw "Zip not found: $Zip" }
$stage = Join-Path $env:TEMP ("crc-update-" + [guid]::NewGuid()); Expand-Archive $Zip $stage
$new = Get-ChildItem $stage -Recurse -Filter crc-server.exe | Select-Object -First 1
if (-not $new) { throw "The zip does not contain crc-server.exe" }
$newDir = $new.Directory.FullName
New-Item -ItemType Directory -Force $BackupDir | Out-Null
Write-Host "Stopping server..."; schtasks /End /TN "CRC Practice Manager" 2>$null | Out-Null; Get-Process crc-server -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 3
Write-Host "Backing up (you will be asked for the backup passphrase)..."; & $exe backup --dest $BackupDir; if ($LASTEXITCODE -ne 0) { throw "Backup failed - nothing was changed." }
$prev = "$Install.previous"; if (Test-Path $prev) { Remove-Item $prev -Recurse -Force }
Copy-Item $Install $prev -Recurse
try {
  Get-ChildItem $Install -Exclude 'update-host.ps1' | Remove-Item -Recurse -Force
  Copy-Item "$newDir\*" $Install -Recurse -Force
  schtasks /Run /TN "CRC Practice Manager" | Out-Null
  $ok = $false
  foreach ($i in 1..20) { Start-Sleep 3
    try { [Net.ServicePointManager]::ServerCertificateValidationCallback = { $true }
          $r = Invoke-RestMethod "https://localhost:$($cfg.port)/api/info" -TimeoutSec 5; if ($r) { $ok = $true; break } } catch {} }
  if (-not $ok) { throw "New version did not start." }
  Write-Host "Updated. Previous program kept at $prev (use -Rollback script below if needed)."
} catch {
  Write-Warning "Update failed: $_  Restoring previous program..."
  Get-Process crc-server -ErrorAction SilentlyContinue | Stop-Process -Force
  Get-ChildItem $Install -Exclude 'update-host.ps1' | Remove-Item -Recurse -Force
  Copy-Item "$prev\*" $Install -Recurse -Force
  schtasks /Run /TN "CRC Practice Manager" | Out-Null
  Write-Host "Rolled back. Data was not touched; the pre-update backup is in $BackupDir."
  exit 1
} finally { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }
