<#
.SYNOPSIS
  Detaches and removes the MagicMouseFilter driver. The mouse goes back to the plain Windows driver.
#>
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\DeviceFilters.ps1"
Assert-Admin

Get-Process MagicMouseWin -ErrorAction SilentlyContinue | Stop-Process -Force

$changed = [MmfSetupApi]::Update($DevicePattern, $ServiceName, $false)
if (Test-ServiceExists $ServiceName) {
    & sc.exe stop $ServiceName | Out-Null
    & sc.exe delete $ServiceName | Out-Host
}
[void](Remove-DanglingFilters)
Restart-MagicMouse (Get-PresentMagicMouse)

$target = Join-Path $env:SystemRoot "System32\drivers\$ServiceName.sys"
if (Test-Path $target) {
    try { Remove-Item $target -Force } catch { Write-Warning "Will be removable after a reboot: $target" }
}
Write-Host 'Removed. (Test mode stays on; turn it off with: bcdedit /set testsigning off)'
