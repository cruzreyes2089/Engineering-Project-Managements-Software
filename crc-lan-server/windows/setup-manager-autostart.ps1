<#
 Starts Manager.io Server automatically (at sign-in; or at boot with -BeforeSignIn), restarts it if it stops,
 and recreates the Windows Firewall rule. Run once in an ADMINISTRATOR PowerShell:
   powershell -ExecutionPolicy Bypass -File .\setup-manager-autostart.ps1 -ExePath "C:\Manager\ManagerServer.exe"
 Optional: -Port 5000  -DataPath "C:\ProgramData\Manager"  -AllowFrom "192.168.4.0/24"
#>
param(
  [Parameter(Mandatory=$true)][string]$ExePath,
  [int]$Port = 5000,
  [string]$DataPath = "",
  [string]$AllowFrom = "LocalSubnet",
  [switch]$BeforeSignIn   # run as SYSTEM at boot; REQUIRES -DataPath (Manager data under SYSTEM is separate from your user data)
)
$ErrorActionPreference = "Stop"
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw "Run this in an Administrator PowerShell." }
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
Start-ScheduledTask -TaskName $name
Write-Host "Done. Manager starts $(if($BeforeSignIn){"at boot"}else{"when you sign in"}) on port $Port (LAN: $AllowFrom). Test: http://localhost:$Port"
Write-Host "Default mode uses your own Manager data and starts at sign-in. Turn on Windows auto sign-in or use -BeforeSignIn (needs -DataPath) if the PC reboots unattended."
