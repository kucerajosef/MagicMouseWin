<#
.SYNOPSIS
  Detaches and removes the MagicMouseFilter driver. The mouse goes back to the plain Windows driver.
#>
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\DeviceFilters.ps1"
Assert-Admin

Get-Process MagicMouseWin -ErrorAction SilentlyContinue | Stop-Process -Force

$changed = [MmfSetupApi]::Update($DevicePattern, $ServiceName, $false)
Restart-MagicMouse ((Get-PnpDevice -ErrorAction SilentlyContinue |
    Where-Object { $_.InstanceId -match $DevicePattern -and $_.Status -eq 'OK' }).InstanceId)

if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
    & sc.exe stop $ServiceName | Out-Null
    & sc.exe delete $ServiceName | Out-Host
}
$target = Join-Path $env:SystemRoot "System32\drivers\$ServiceName.sys"
if (Test-Path $target) {
    try { Remove-Item $target -Force } catch { Write-Warning "Will be removable after a reboot: $target" }
}
Write-Host 'Removed. (Test mode stays on; turn it off with: bcdedit /set testsigning off)'
