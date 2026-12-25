# Runs the real installer on a throw-away Windows machine (GitHub Actions only): first install, update, go back, and a broken update that must undo itself.
param([Parameter(Mandatory)][string]$Program)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'This test replaces C:\ProgramData\CRC. It only runs on GitHub Actions.' }
$app = 'C:\CRC-Test'; $data = 'C:\ProgramData\CRC\data\crc.db'
function Check($ok, $what) { if ($ok) { Write-Host "PASS $what" } else { throw "FAIL $what" } }
function Run-Installer($folder, [string[]]$extra) {
  & powershell -NoProfile -ExecutionPolicy Bypass -File "$folder\windows\install-or-update-crc.ps1" -InstallDir $app -BeforeSignIn -NoPrompt @extra | Out-Host
  return $LASTEXITCODE
}
function Up { $r = & curl.exe -s -k -m 5 https://localhost:8750/api/info; return ($r -join '') -match '"initialized"\s*:\s*true' }
function Sql($q) { $r = python -c "import sqlite3,sys; c=sqlite3.connect(r'$data'); r=c.execute(sys.argv[1]).fetchall(); c.commit(); print(r[0][0] if r else '')" $q; return "$r" }

$v = @{}; foreach ($n in 1..3) { $v[$n] = "$env:RUNNER_TEMP\v$n"; Copy-Item -Recurse $Program $v[$n]; Set-Content "$($v[$n])\version-mark.txt" "v$n" }
Copy-Item "$env:SystemRoot\System32\where.exe" "$($v[3])\crc-server.exe" -Force      # version 3 cannot start
function Mark($d) { (Get-Content "$d\version-mark.txt").Trim() }

Check ((Run-Installer $v[1]) -eq 0) 'program copied before a company exists'
python -c "from crc import launcher; launcher.do_setup('Installer Test','owner','Temp-Pass-1234',r'C:\CRC-Test-Files',hosts=['localhost'])"
Check ((Run-Installer $v[1]) -eq 0 -and (Up)) 'first install runs'
New-SmbShare -Name CRCTest -Path 'C:\CRC-Test-Files\Projects' -ReadAccess Everyone | Out-Null; $share = "\\$env:COMPUTERNAME\CRCTest"
New-Item -ItemType Directory -Force 'C:\CRC-Test-Files\Projects\2026\26-0001 - 7 Test Ave, Ventura' | Out-Null
Sql "INSERT INTO Settings VALUES('ProjectsUnc','$share')" | Out-Null
Sql "INSERT INTO Clients(CompanyName,Status) VALUES('Before update','Active')" | Out-Null
Check ((Run-Installer $v[2]) -eq 0 -and (Up) -and (Mark $app) -eq 'v2') 'update runs the new version'
Check ((Mark "$app.previous") -eq 'v1') 'old program kept'
$open = Get-ChildItem 'C:\ProgramData\CRC' -Recurse -Force | ForEach-Object { (Get-Acl $_.FullName).Access } | Where-Object { $_.AccessControlType -eq 'Allow' -and $_.IdentityReference -match '\\Users$|Everyone|Authenticated' }
Check (-not $open) 'other Windows users cannot read the database, keys or passphrase'
$cmd = (Get-ItemProperty 'HKCU:\Software\Classes\crcfolder\shell\open\command').'(default)'; $h = "$env:LOCALAPPDATA\CRCFolderLinks\crc-folder-handler.ps1"
Check ($cmd -like "*$h*%1*") 'the update set up Open in Windows'
function Link($p) { return "$(& powershell -NoProfile -ExecutionPolicy Bypass -File $h "crcfolder://open?p=$([uri]::EscapeDataString($p))" -Check)" }
$good = "$share\2026\26-0001 - 7 Test Ave, Ventura"
Check ((Link $good) -eq "OPEN: $good") 'Open in Windows finds a project folder with spaces and a comma'
Check ((Link "$share\nope") -like 'REFUSED*' -and (Link "\\$env:COMPUTERNAME\C$") -like 'REFUSED*' -and (Link "$share\..\C$") -like 'REFUSED*' -and (Link 'C:\Windows') -like 'REFUSED*') 'Open in Windows refuses everything else'
Check ((Get-ChildItem 'C:\ProgramData\CRC\before-update' -Recurse -Filter crc.db).Count -ge 1) 'database copied before the update'
Check ((Sql "SELECT COUNT(*) FROM Clients") -eq '1') 'data still there after the update'
Check ((Run-Installer $v[2] @('-Rollback')) -eq 0 -and (Up) -and (Mark $app) -eq 'v1' -and (Mark "$app.previous") -eq 'v2') 'go back to the previous version'
Check ((Run-Installer $v[2]) -eq 0 -and (Mark $app) -eq 'v2') 'update again'
$code = Run-Installer $v[3]
Check ($code -eq 1 -and (Up) -and (Mark $app) -eq 'v2') 'broken update undoes itself and the old version runs'
Check ((Sql "SELECT CompanyName FROM Clients") -eq 'Before update' -and (Sql "PRAGMA integrity_check") -eq 'ok') 'database intact after the failed update'
Get-Process crc-server -ErrorAction SilentlyContinue | Stop-Process -Force
Unregister-ScheduledTask -TaskName 'CRC Practice Manager' -Confirm:$false
Write-Host 'All installer checks passed.'
