# Run once on each workstation (no admin needed). Example:
#   .\install-folder-links.ps1 -Shares '\\HOST\CRC Projects','\\HOST\CRC Administration'
param([Parameter(Mandatory)][string[]]$Shares)
$dir = Join-Path $env:LOCALAPPDATA 'CRCFolderLinks'; New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'crc-folder-handler.ps1') $dir -Force
$Shares | Set-Content (Join-Path $dir 'allowed-shares.txt')
$k = 'HKCU:\Software\Classes\crcfolder'
New-Item $k -Force | Out-Null; Set-ItemProperty $k '(default)' 'URL:CRC Folder'; Set-ItemProperty $k 'URL Protocol' ''
New-Item "$k\shell\open\command" -Force | Out-Null
Set-ItemProperty "$k\shell\open\command" '(default)' ('powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "{0}" "%1"' -f (Join-Path $dir 'crc-folder-handler.ps1'))
Write-Host 'Installed. "Open folder" links in CRC now open Explorer.'
