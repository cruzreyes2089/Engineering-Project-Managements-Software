<#
 Installs or updates CRC Practice Manager in C:\CRC-App, starts it automatically when you sign in, restarts it if it stops,
 and recreates the Windows Firewall rule. Easiest: double-click "Install or update CRC.bat" (it asks for Administrator rights).
 To UPDATE later: unzip the new build anywhere and double-click the same file in the NEW folder. Your data in C:\ProgramData\CRC is never touched.
 Optional: -BeforeSignIn starts it at boot as SYSTEM (backups to a network share may then fail: SYSTEM has no network sign-in).
#>
param(
  [string]$InstallDir = "C:\CRC-App",
  [switch]$BeforeSignIn
)
$ErrorActionPreference = "Stop"
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {   # ask Windows for Administrator rights, then run this same script again
  $a = @("-NoProfile","-ExecutionPolicy","Bypass","-File","`"$PSCommandPath`"","-InstallDir","`"$InstallDir`"")
  if ($BeforeSignIn) { $a += "-BeforeSignIn" }
  Start-Process powershell -Verb RunAs -ArgumentList $a; exit
}
try {
  $src = (Resolve-Path (Split-Path $PSScriptRoot -Parent)).Path.TrimEnd('\')
  if (-not (Test-Path (Join-Path $src "crc-server.exe"))) { throw "crc-server.exe was not found next to the 'windows' folder ($src). Run this file from the unzipped program folder." }
  $name = "CRC Practice Manager"
  $cfgPath = Join-Path $env:ProgramData "CRC\config.json"
  $port = 8750
  if (Test-Path $cfgPath) { try { $port = [int]((Get-Content $cfgPath -Raw | ConvertFrom-Json).port) } catch { $port = 8750 } }

  Write-Host "Stopping CRC if it is running..."
  $old = Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue
  if ($old) { Stop-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue }
  Get-Process crc-server -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Seconds 3

  $dest = $InstallDir.TrimEnd('\')
  if ($src -ine $dest) {
    if ((Test-Path $dest) -and (Get-ChildItem $dest -Force | Select-Object -First 1) -and -not (Test-Path (Join-Path $dest "crc-server.exe"))) {
      throw "$dest already exists and is not a CRC program folder. Rename or empty it first."
    }
    Write-Host "Copying the program to $dest ..."
    New-Item -ItemType Directory -Force $dest | Out-Null
    robocopy $src $dest /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying failed (robocopy code $LASTEXITCODE)." }
  }
  $exe = Join-Path $dest "crc-server.exe"

  if (-not (Test-Path $cfgPath)) {
    Write-Host ""
    Write-Host "The program is copied to $dest, but no company is set up on this PC yet." -ForegroundColor Yellow
    Write-Host "Double-click $exe once. Choose 1 (new company) or 2 (restore from a backup) and answer the questions."
    Write-Host "Then run 'Install or update CRC.bat' again to make it start automatically."
    return
  }

  Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
  $action   = New-ScheduledTaskAction -Execute $exe -Argument "serve" -WorkingDirectory $dest
  $trigger  = if ($BeforeSignIn) { New-ScheduledTaskTrigger -AtStartup } else { New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME" }
  $settings = New-ScheduledTaskSettingsSet -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero) -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
  $principal = if ($BeforeSignIn) { New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest } else { New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Highest }
  Register-ScheduledTask -TaskName $name -Action $action -Trigger $trigger -Settings $settings -Principal $principal | Out-Null

  Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue | Remove-NetFirewallRule
  New-NetFirewallRule -DisplayName $name -Direction Inbound -Protocol TCP -LocalPort $port -RemoteAddress LocalSubnet -Action Allow -Profile Private,Domain | Out-Null

  Start-ScheduledTask -TaskName $name
  $up = $false
  foreach ($i in 1..15) { Start-Sleep -Seconds 2; if (Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue) { $up = $true; break } }
  if ($up) {
    Write-Host ""
    Write-Host "Done. CRC is running at https://localhost:$port and starts $(if($BeforeSignIn){'at boot'}else{'each time you sign in'})." -ForegroundColor Green
    Write-Host "To update later: unzip the new build and double-click 'Install or update CRC.bat' in the new folder."
  } else {
    Write-Host "CRC did not start. Run $exe by hand in a Command Prompt to see the message, and send it to Claude." -ForegroundColor Yellow
  }
} catch { Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red }
Read-Host "Press Enter to close"
