# Opens a shared project folder in File Explorer when you press "Open in Windows" or "Open folder" in the app.
# Safety: only opens existing folders under the shares listed in allowed-shares.txt. Never launches files or programs.
# -Check only prints the folder it would open (used by the automatic tests).
param([Parameter(Mandatory)][string]$Url, [switch]$Check)
$ErrorActionPreference = 'Stop'
function Stop-With([string]$why) {
  if ($Check) { Write-Output "REFUSED: $why" } else { [void](New-Object -ComObject WScript.Shell).Popup($why, 0, 'Open in Windows', 48) }
  exit 1
}
$allowFile = Join-Path $PSScriptRoot 'allowed-shares.txt'
if (-not (Test-Path $allowFile)) { Stop-With 'This PC is not set up yet. Run "Set up Open in Windows.bat".' }
$m = [regex]::Match($Url, '^crcfolder://open/?\?p=(.+)$'); if (-not $m.Success) { Stop-With 'The link is not valid.' }
$path = [uri]::UnescapeDataString($m.Groups[1].Value).TrimEnd('/')
if ($path -notmatch '^\\\\[^\\]+\\[^\\]+' -or $path -match '\.\.' -or $path -match '[<>"|?*]') { Stop-With 'The folder address is not valid.' }
$allowed = Get-Content $allowFile | Where-Object { $_.Trim() } | ForEach-Object { $_.Trim().TrimEnd('\') }
if (-not ($allowed | Where-Object { $path -ieq $_ -or $path.StartsWith($_ + '\', [StringComparison]::OrdinalIgnoreCase) })) { Stop-With "This folder is not in a shared folder this PC may open:`n$path`n`nRun `"Set up Open in Windows.bat`" again if the shared folder changed." }
if (-not (Test-Path -LiteralPath $path -PathType Container)) { Stop-With "Windows cannot reach this folder:`n$path`n`nCheck that the server PC is on and that you can open the shared folder." }
if ($Check) { Write-Output "OPEN: $path"; exit 0 }
Start-Process -FilePath explorer.exe -ArgumentList "`"$path`""
