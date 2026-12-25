<#
 Installs or updates the app in C:\CRC-App, starts it automatically when you sign in, restarts it if it stops,
 and recreates the Windows Firewall rule. Easiest: double-click "Install or update.bat" (it asks for Administrator rights).
 To UPDATE later: unzip the new build into a NEW folder and double-click the same file there. Your data in C:\ProgramData\CRC is not replaced.
 Every update first saves a copy of the database and of the old program. If the new version does not start, both are put back by themselves.
 To go back later: double-click "Go back to previous version.bat" (-Rollback). It changes the program only; your data stays as it is now.
 Optional: -BeforeSignIn starts it at boot as SYSTEM (backups to a network share may then fail: SYSTEM has no network sign-in). -NoPrompt: do not wait for Enter.
#>
param(
  [string]$InstallDir = "C:\CRC-App",
  [switch]$BeforeSignIn,
  [switch]$Rollback,
  [switch]$NoPrompt
)
$ErrorActionPreference = "Stop"
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {   # ask Windows for Administrator rights, then run this same script again
  $a = @("-NoProfile","-ExecutionPolicy","Bypass","-File","`"$PSCommandPath`"","-InstallDir","`"$InstallDir`"")
  if ($BeforeSignIn) { $a += "-BeforeSignIn" }
  if ($Rollback) { $a += "-Rollback" }
  Start-Process powershell -Verb RunAs -ArgumentList $a; exit
}
$name = "CRC Practice Manager"   # internal name of the task and firewall rule; keep it, older versions look for it when going back
$result = 1

function Stop-Crc {
  if (Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue) { Stop-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue }
  Get-Process crc-server -ErrorAction SilentlyContinue | Stop-Process -Force
  foreach ($i in 1..20) { if (-not (Get-Process crc-server -ErrorAction SilentlyContinue)) { break }; Start-Sleep -Milliseconds 500 }
  Start-Sleep -Seconds 1
}
function Copy-Program([string]$from, [string]$to) {
  New-Item -ItemType Directory -Force $to | Out-Null
  robocopy $from $to /MIR /R:3 /W:2 /NFL /NDL /NJH /NJS /NP | Out-Null
  if ($LASTEXITCODE -ge 8) { throw "Copying $from to $to failed (robocopy code $LASTEXITCODE)." }
}
function Start-Crc([int]$port) {   # true only when the app really answers, not just when the port is open
  try { Start-ScheduledTask -TaskName $name } catch { return $false }
  foreach ($i in 1..30) {
    Start-Sleep -Seconds 2
    $r = & "$env:SystemRoot\System32\curl.exe" -s -k -m 5 "https://localhost:$port/api/info" 2>$null
    if ($r -and ($r -join "") -match '"initialized"\s*:\s*true') { return $true }
  }
  return $false
}

try {
  $dest = $InstallDir.TrimEnd('\')
  $prev = "$dest.previous"
  $exe = Join-Path $dest "crc-server.exe"
  $cfgPath = Join-Path $env:ProgramData "CRC\config.json"
  $cfg = $null
  if (Test-Path $cfgPath) { $cfg = Get-Content $cfgPath -Raw | ConvertFrom-Json }
  $port = 8750
  if ($cfg -and $cfg.port) { $port = [int]$cfg.port }
  $hadProgram = Test-Path $exe

  if ($Rollback) {
    if (-not (Test-Path (Join-Path $prev "crc-server.exe"))) { throw "There is no saved previous version in $prev." }
    Write-Host "Going back to the previous version (your data stays as it is now)..."
    Stop-Crc
    $swap = "$dest.swap"
    Copy-Program $dest $swap; Copy-Program $prev $dest; Copy-Program $swap $prev; Remove-Item $swap -Recurse -Force
    if (Start-Crc $port) { Write-Host "Done. The previous version is running at https://localhost:$port. Run this again to switch back." -ForegroundColor Green; $result = 0 }
    else { Write-Host "The previous version did not start. Run this again to switch back, and tell Claude." -ForegroundColor Red }
    return
  }

  $src = (Resolve-Path (Split-Path $PSScriptRoot -Parent)).Path.TrimEnd('\')
  if (-not (Test-Path (Join-Path $src "crc-server.exe"))) { throw "crc-server.exe was not found next to the 'windows' folder ($src). Run this file from the unzipped program folder." }
  if (($src -ine $dest) -and (Test-Path $dest) -and (Get-ChildItem $dest -Force | Select-Object -First 1) -and -not $hadProgram) {
    throw "$dest already exists and is not this app's program folder. Rename or empty it first."
  }

  Write-Host "Stopping the app if it is running..."
  Stop-Crc

  # 1. Safety copy of the database (nothing has been changed yet)
  $snap = $null
  if ($cfg -and (Test-Path (Join-Path $cfg.data "crc.db"))) {
    $keep = Join-Path $env:ProgramData "CRC\before-update"
    $snap = Join-Path $keep (Get-Date -Format "yyyyMMdd-HHmmss")
    Write-Host "Saving a copy of the database in $snap ..."
    try {
      New-Item -ItemType Directory -Force $snap | Out-Null
      foreach ($f in Get-ChildItem $cfg.data -Filter "crc.db*") {
        Copy-Item $f.FullName $snap
        if ((Get-Item (Join-Path $snap $f.Name)).Length -ne $f.Length) { throw "The copy of $($f.Name) is not complete." }
      }
    } catch {
      $why = $_.Exception.Message
      if ($hadProgram) { [void](Start-Crc $port) }
      throw "The database could not be copied, so nothing was updated: $why"
    }
    Get-ChildItem $keep -Directory | Sort-Object Name -Descending | Select-Object -Skip 5 | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
  }

  # 2. Keep the old program, then copy the new one
  $failed = $null; $canGoBack = $false
  if ($src -ine $dest) {
    try {
      if ($hadProgram) { Write-Host "Keeping the old program in $prev ..."; Copy-Program $dest $prev; $canGoBack = $true }
      Write-Host "Copying the new program to $dest ..."
      Copy-Program $src $dest
    } catch { $failed = $_.Exception.Message }
  }

  if (-not $cfg -and -not $failed) {
    Write-Host ""
    Write-Host "The program is copied to $dest, but no company is set up on this PC yet." -ForegroundColor Yellow
    Write-Host "Double-click $exe once. Choose 1 (new company) or 2 (restore from a backup) and answer the questions."
    Write-Host "Then run 'Install or update.bat' again to make it start automatically."
    $result = 0
    return
  }

  # 3. Start automatically, open the firewall, start and check
  if (-not $failed) {
    Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
    $action   = New-ScheduledTaskAction -Execute $exe -Argument "serve" -WorkingDirectory $dest
    $trigger  = if ($BeforeSignIn) { New-ScheduledTaskTrigger -AtStartup } else { New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME" }
    $settings = New-ScheduledTaskSettingsSet -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero) -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    $principal = if ($BeforeSignIn) { New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest } else { New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Highest }
    Register-ScheduledTask -TaskName $name -Action $action -Trigger $trigger -Settings $settings -Principal $principal | Out-Null
    Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    New-NetFirewallRule -DisplayName $name -Direction Inbound -Protocol TCP -LocalPort $port -RemoteAddress LocalSubnet -Action Allow -Profile Private,Domain | Out-Null
    # The database, the certificate keys and the backup passphrase: only administrators, Windows itself and the person who runs the app may read them.
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value; $home_ = Join-Path $env:ProgramData "CRC"
    if (-not "$($cfg.root)\".StartsWith("$home_\", [StringComparison]::OrdinalIgnoreCase)) {
      & icacls $home_ /inheritance:r /grant:r "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-18:(OI)(CI)F" "*${me}:(OI)(CI)F" /Q | Out-Null
      if ($LASTEXITCODE -ne 0) { Write-Host "The app data folder $home_ could not be closed to other Windows users of this PC." -ForegroundColor Yellow }
    }
    Write-Host "Starting and checking the new version (up to a minute)..."
    if (-not (Start-Crc $port)) { $failed = "The new version did not start." }
  }

  if (-not $failed) {      # "Open in Windows" for the person signed in. A problem here never stops the update.
    try {
      $shares = @(& $exe shares 2>$null | Where-Object { $_ -like '\\*' })
      if ($shares) { & (Join-Path $dest "windows\install-folder-links.ps1") -Shares $shares }
      else { Write-Host "Open in Windows is not set up: write the shared folder addresses in Settings, then run this file again." }
    } catch { Write-Host "Open in Windows could not be set up: $($_.Exception.Message)" -ForegroundColor Yellow }
  }

  if (-not $failed) {
    Write-Host ""
    Write-Host "Done. The app is running at https://localhost:$port and starts $(if($BeforeSignIn){'at boot'}else{'each time you sign in'})." -ForegroundColor Green
    if ($canGoBack) { Write-Host "The old version is kept. To return to it: 'Go back to previous version.bat' in $dest\windows." }
    Write-Host "To update later: unzip the new build into a new folder and double-click 'Install or update.bat' there."
    $result = 0
  } elseif ($canGoBack) {
    Write-Host "$failed Putting the old version and its database back..." -ForegroundColor Yellow
    Stop-Crc
    Copy-Program $prev $dest
    if ($snap) {
      Get-ChildItem $cfg.data -Filter "crc.db*" | Remove-Item -Force
      Copy-Item (Join-Path $snap "crc.db*") $cfg.data
    }
    if (Start-Crc $port) { Write-Host "The old version is running again and no data was lost. Tell Claude: '$failed'" -ForegroundColor Yellow }
    else { Write-Host "The old version did not start either. The database copy is safe in $snap. Tell Claude." -ForegroundColor Red }
  } else {
    Write-Host "$failed Run $exe by hand in a Command Prompt to see the message, and send it to Claude. $(if($snap){"The database copy is safe in $snap."})" -ForegroundColor Red
  }
} catch { Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red }
finally {
  if (-not $NoPrompt) { Read-Host "Press Enter to close" | Out-Null }
  if ($NoPrompt) { exit $result }
}
