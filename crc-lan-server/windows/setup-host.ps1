# Run as Administrator on the HOST. Edit paths first. Does not disable Defender or firewall.
$Root='D:\CRC Engineering'; $Staff='CRC-Staff'; $Mgr='CRC-Managers'   # create these local/domain groups first
New-SmbShare -Name 'CRC Projects' -Path "$Root\Projects" -ChangeAccess $Staff,$Mgr
New-SmbShare -Name 'CRC Administration' -Path "$Root\Administration" -ChangeAccess $Mgr
icacls "$Root\Administration" /inheritance:r /grant:r "Administrators:(OI)(CI)F" "${Mgr}:(OI)(CI)M" "SYSTEM:(OI)(CI)F"
icacls "$Root\Projects" /grant "${Staff}:(OI)(CI)M"
New-NetFirewallRule -DisplayName 'CRC Server 8750' -Direction Inbound -Protocol TCP -LocalPort 8750 -RemoteAddress LocalSubnet -Action Allow
