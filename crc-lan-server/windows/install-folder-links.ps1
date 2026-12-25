# Makes "Open in Windows" and "Open folder" work for the person signed in to this PC. No administrator needed.
# Easiest: double-click "Set up Open in Windows.bat". The installer does this by itself on the server PC.
#   .\install-folder-links.ps1 -Shares '\\HOST\Projects','\\HOST\Administration'
param([string[]]$Shares)
$ErrorActionPreference = 'Stop'
if (-not $Shares) {
  Write-Host 'Type the address of the shared Projects folder, for example \\SERVERNAME\Projects'
  Write-Host '(In the app: Projects, Open, Folders. It is the start of the address shown there.)'
  $Shares = @(Read-Host 'Shared folder')
}
$Shares = @($Shares | ForEach-Object { "$_".Trim().Trim('"').TrimEnd('\') } | Where-Object { $_ })
$wrong = @($Shares | Where-Object { $_ -notmatch '^\\\\[^\\/:*?"<>|]+\\[^\\/:*?"<>|]+(\\[^/:*?"<>|]+)?$' })
if (-not $Shares -or $wrong) { Write-Host 'The address must look like \\SERVERNAME\Projects. Nothing was changed.' -ForegroundColor Red; exit 1 }
$dir = Join-Path $env:LOCALAPPDATA 'CRCFolderLinks'; New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'crc-folder-handler.ps1') $dir -Force
$Shares | Set-Content (Join-Path $dir 'allowed-shares.txt')
$k = 'HKCU:\Software\Classes\crcfolder'
New-Item $k -Force | Out-Null; Set-ItemProperty $k '(default)' 'URL:CRC Folder'; Set-ItemProperty $k 'URL Protocol' ''
New-Item "$k\shell\open\command" -Force | Out-Null
Set-ItemProperty "$k\shell\open\command" '(default)' ('powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "{0}" "%1"' -f (Join-Path $dir 'crc-folder-handler.ps1'))
Write-Host "Open in Windows is ready on this PC for: $($Shares -join ', ')" -ForegroundColor Green
