# Opens a CRC shared folder in Explorer when you click "Open folder" in the CRC web page.
# Safety: only opens existing folders under the shares listed in allowed-shares.txt. Never launches files or programs.
param([Parameter(Mandatory)][string]$Url)
$ErrorActionPreference = 'Stop'
$allowFile = Join-Path $PSScriptRoot 'allowed-shares.txt'
if (-not (Test-Path $allowFile)) { exit 1 }
$m = [regex]::Match($Url, '^crcfolder://open\?p=(.+)$'); if (-not $m.Success) { exit 1 }
$path = [uri]::UnescapeDataString($m.Groups[1].Value).TrimEnd('/')
if ($path -notmatch '^\\\\[^\\]+\\[^\\]+' -or $path -match '\.\.' -or $path -match '[<>"|?*]') { exit 1 }
$allowed = Get-Content $allowFile | Where-Object { $_.Trim() } | ForEach-Object { $_.Trim().TrimEnd('\') }
if (-not ($allowed | Where-Object { $path -ieq $_ -or $path.StartsWith($_ + '\', [StringComparison]::OrdinalIgnoreCase) })) { exit 1 }
if (-not (Test-Path -LiteralPath $path -PathType Container)) { exit 1 }
Start-Process -FilePath explorer.exe -ArgumentList "`"$path`""
