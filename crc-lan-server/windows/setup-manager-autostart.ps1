<#
 Starts Manager.io Server automatically (at sign-in; or at boot with -BeforeSignIn), restarts it if it stops,
 and recreates the Windows Firewall rule. Easiest: double-click "Setup Manager auto-start.bat" (it asks for Administrator rights and finds ManagerServer.exe itself).
 Or run: powershell -ExecutionPolicy Bypass -File .\setup-manager-autostart.ps1 [-ExePath "C:\Manager\ManagerServer.exe"]
 Optional: -Port 5000  -DataPath "C:\ProgramData\Manager"  -AllowFrom "192.168.4.0/24"
#>
param(
  [string]$ExePath = "",
  [int]$Port = 5000,
  [string]$DataPath = "",
  [string]$AllowFrom = "LocalSubnet",
  [switch]$BeforeSignIn   # run as SYSTEM at boot; REQUIRES -DataPath (Manager data under SYSTEM is separate from your user data)
)
$ErrorActionPreference = "Stop"
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {   # ask Windows for Administrator rights, then run this same script again
  $a = @("-NoProfile","-ExecutionPolicy","Bypass","-File","`"$PSCommandPath`"","-Port",$Port,"-AllowFrom","`"$AllowFrom`"")
  if ($ExePath) { $a += @("-ExePath","`"$ExePath`"") }
  if ($DataPath) { $a += @("-DataPath","`"$DataPath`"") }
  if ($BeforeSignIn) { $a += "-BeforeSignIn" }
  Start-Process powershell -Verb RunAs -ArgumentList $a; exit
}
try {
  if (-not $ExePath) {   # look in the usual places, newest first
    $roots = @("$env:USERPROFILE\Downloads","$env:USERPROFILE\Desktop","$env:USERPROFILE\Documents","C:\Manager","C:\Program Files","D:\")
    $found = foreach ($r in $roots) { if (Test-Path $r) { Get-ChildItem $r -Filter ManagerServer.exe -Recurse -Depth 3 -ErrorAction SilentlyContinue } }
    $found = @($found | Sort-Object LastWriteTime -Descending)
    if ($found.Count -ge 1) { $ExePath = $found[0].FullName; Write-Host "Found Manager: $ExePath" }
    else {
      Add-Type -AssemblyName System.Windows.Forms
      $d = New-Object System.Windows.Forms.OpenFileDialog; $d.Title = "Select ManagerServer.exe"; $d.Filter = "ManagerServer.exe|ManagerServer.exe"
      if ($d.ShowDialog() -ne "OK") { throw "No file chosen." }
      $ExePath = $d.FileName
    }
  }
  if (-not (Test-Path $ExePath)) { throw "ManagerServer.exe not found at $ExePath" }
$ExePath = (Resolve-Path $ExePath).Path
$args2 = "--urls `"http://*:$Port`""
if ($DataPath) { $args2 += " --path `"$DataPath`"" }
$name = "Manager.io Server"
Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
$action   = New-ScheduledTaskAction -Execute $ExePath -Argument $args2 -WorkingDirectory (Split-Path $ExePath)
if ($BeforeSignIn -and -not $DataPath) { throw "-BeforeSignIn runs as SYSTEM, which has its own empty Manager data. Copy your Manager data to a shared folder (for example C:\ProgramData\Manager) and pass -DataPath." }
$trigger  = if ($BeforeSignIn) { New-ScheduledTaskTrigger -AtStartup } else { New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME" }
$settings = New-ScheduledTaskSettingsSet -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero) -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
$principal = if ($BeforeSignIn) { New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest } else { New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited }
Register-ScheduledTask -TaskName $name -Action $action -Trigger $trigger -Settings $settings -Principal $principal | Out-Null
# Firewall rule (recreated every run; safe to re-run if Windows or an antivirus removes it)
Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName $name -Direction Inbound -Protocol TCP -LocalPort $Port -RemoteAddress $AllowFrom -Action Allow -Profile Private,Domain | Out-Null
Get-Process ManagerServer -ErrorAction SilentlyContinue | Stop-Process -Force   # replace a copy started by hand (it would hold the port)
Start-Sleep -Seconds 2
Start-ScheduledTask -TaskName $name
Write-Host "Done. Manager starts $(if($BeforeSignIn){"at boot"}else{"when you sign in"}) on port $Port (LAN: $AllowFrom). Test: http://localhost:$Port"
Write-Host "Default mode uses your own Manager data and starts at sign-in. Turn on Windows auto sign-in or use -BeforeSignIn (needs -DataPath) if the PC reboots unattended."
} catch { Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red }
Read-Host "Press Enter to close"
