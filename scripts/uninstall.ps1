<#
.SYNOPSIS
  Detaches and removes the MagicMouseFilter driver. The mouse goes back to the plain Windows driver.
#>
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\DeviceFilters.ps1"
Assert-Admin

Get-Process MagicMouseWin -ErrorAction SilentlyContinue | Stop-Process -Force

# Detach first and restart the mouse so the driver unloads; only then delete the service.
# (Deleting a loaded driver's service leaves it "marked for deletion" until it unloads.)
$changed = [MmfSetupApi]::Update($DevicePattern, $ServiceName, $false)
[void](Remove-DanglingFilters)
Restart-MagicMouse (Get-PresentMagicMouse)
if (Test-ServiceExists $ServiceName) {
    & sc.exe stop $ServiceName | Out-Null
    & sc.exe delete $ServiceName | Out-Host
    if (-not (Wait-ServiceGone $ServiceName 10)) {
        Write-Warning 'The driver is still loaded; Windows removes it when the mouse disconnects or after a reboot.'
    }
}

# A pending "finish setup after restart" task from the installer.
Unregister-ScheduledTask -TaskName 'MagicMouseWin finish setup' -Confirm:$false -ErrorAction SilentlyContinue

# Stop trusting the test certificate install.ps1 added for this driver build.
$cer = Join-Path $PSScriptRoot 'MagicMouseFilter.cer'
if (Test-Path $cer) {
    $thumb = (New-Object Security.Cryptography.X509Certificates.X509Certificate2 $cer).Thumbprint
    foreach ($storeName in 'Root', 'TrustedPublisher') {
        $store = New-Object Security.Cryptography.X509Certificates.X509Store $storeName, 'LocalMachine'
        $store.Open('ReadWrite')
        $store.Certificates | Where-Object Thumbprint -eq $thumb | ForEach-Object { $store.Remove($_) }
        $store.Close()
    }
}

$target = Join-Path $env:SystemRoot "System32\drivers\$ServiceName.sys"
if (Test-Path $target) {
    try { Remove-Item $target -Force } catch { Write-Warning "Will be removable after a reboot: $target" }
}
Write-Host 'Removed. (Test mode stays on; turn it off with: bcdedit /set testsigning off)'
