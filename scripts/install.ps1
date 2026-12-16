<#
.SYNOPSIS
  Installs the MagicMouseFilter driver and attaches it to every paired Magic Mouse (2009, Magic Mouse 2 and USB-C model).
.PARAMETER DriverPath
  Path to MagicMouseFilter.sys (default: next to this script, or ..\driver\...\x64\Release).
#>
[CmdletBinding()]
param([string]$DriverPath)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\DeviceFilters.ps1"
Assert-Admin

if (-not $DriverPath) {
    $candidates = @(
        "$PSScriptRoot\MagicMouseFilter.sys",
        "$PSScriptRoot\..\driver\MagicMouseFilter\x64\Release\MagicMouseFilter.sys",
        "$PSScriptRoot\..\driver\MagicMouseFilter\x64\Release\MagicMouseFilter\MagicMouseFilter.sys"
    )
    $DriverPath = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $DriverPath) { throw 'MagicMouseFilter.sys not found. Build the driver or pass -DriverPath.' }
}
$DriverPath = (Resolve-Path $DriverPath).Path

# 1. Driver signature. Without a Microsoft-signed driver, Windows must be in test mode.
$sig = Get-AuthenticodeSignature $DriverPath
if ($sig.Status -eq 'NotSigned') {
    throw "The driver isn't signed. Run scripts\sign-driver.ps1 first."
}
# Test signing must be active in the *running* boot: bcdedit only changes the next boot.
$bootOptions = (Get-ItemProperty HKLM:\SYSTEM\CurrentControlSet\Control).SystemStartOptions
$bcd = (& bcdedit.exe /enum '{current}') -join "`n"
if ($bootOptions -notmatch 'TESTSIGNING') {
    if ($bcd -match 'testsigning\s+Yes') {
        throw 'Test signing is enabled but not active yet. Reboot (you should then see "Test Mode" on the desktop) and run this script again.'
    }
    throw @'
Test signing is OFF, so Windows will refuse to load a self-signed driver.
Enable it, then reboot:   bcdedit /set testsigning on
(Secure Boot must be off in the BIOS/UEFI for this to work.)
'@
}

# Memory integrity (HVCI) can block test-signed drivers. It is only mentioned here; whether it
# really blocked the driver shows up as problem code 52 in the check at the end.
$hvciRunning = $false
try {
    $dg = Get-CimInstance -Namespace root\Microsoft\Windows\DeviceGuard -ClassName Win32_DeviceGuard -ErrorAction Stop
    $hvciRunning = @($dg.SecurityServicesRunning) -contains 2
} catch { }

# Trust the test certificate the driver was signed with (shipped next to the .sys by the build).
$cer = Join-Path (Split-Path $DriverPath) 'MagicMouseFilter.cer'
if (Test-Path $cer) {
    foreach ($store in 'Root', 'TrustedPublisher') {
        & certutil.exe -f -addstore $store $cer | Out-Null
        if ($LASTEXITCODE -ne 0) { Write-Warning "Could not add the test certificate to $store." }
    }
}

# 2. Copy the binary and register the kernel service.
$target = Join-Path $env:SystemRoot "System32\drivers\$ServiceName.sys"
if (Test-ServicePendingDelete $ServiceName) {
    # A previous uninstall deleted the service while the driver was loaded. Unload it now,
    # otherwise Windows removes the service later and the mouse fails with code 19.
    Write-Host 'Waiting for the previous driver to unload...'
    [void]([MmfSetupApi]::Update($DevicePattern, $ServiceName, $false))
    Restart-MagicMouse (Get-PresentMagicMouse)
    if (-not (Wait-ServiceGone $ServiceName 15)) {
        throw 'The previous driver is still loaded. Switch the mouse off, or reboot, then run install.ps1 again.'
    }
}
$existing = Test-ServiceExists $ServiceName
$sameFile = (Test-Path $target) -and
    ((Get-FileHash $target).Hash -eq (Get-FileHash $DriverPath).Hash)
if (-not $sameFile) {
    try {
        Copy-Item $DriverPath $target -Force
    } catch [System.IO.IOException] {
        # An older version is loaded. Close the app (its handle keeps the driver loaded) and
        # detach the filter so the driver unloads; step 3 attaches it again.
        Write-Host 'Updating the driver in use: unloading the old version first...'
        Get-Process MagicMouseWin -ErrorAction SilentlyContinue | Stop-Process -Force
        [void]([MmfSetupApi]::Update($DevicePattern, $ServiceName, $false))
        Restart-MagicMouse (Get-PresentMagicMouse)
        $copied = $false
        for ($i = 0; $i -lt 15 -and -not $copied; $i++) {
            Start-Sleep -Seconds 1
            try { Copy-Item $DriverPath $target -Force; $copied = $true } catch [System.IO.IOException] { }
        }
        if (-not $copied) {
            throw 'The old driver is still in use. Switch the mouse off (or restart Windows) and install again.'
        }
    }
}
if (-not $existing) {
    & sc.exe create $ServiceName type= kernel start= demand error= normal binPath= "System32\drivers\$ServiceName.sys" DisplayName= "Magic Mouse filter" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'sc.exe create failed' }
}

# 3. Attach as a lower filter to the mouse's Bluetooth HID device, after removing filters
#    left behind by other (uninstalled) Magic Mouse tools.
[void](Remove-DanglingFilters)
$changed = [MmfSetupApi]::Update($DevicePattern, $ServiceName, $true)
$all = Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -match $DevicePattern }
if (-not $all) {
    throw 'No paired Magic Mouse found. Pair it in Windows Bluetooth settings, then install again.'
}
Write-Host "Filter attached to: $($all.InstanceId -join ', ')"

# 4. Restart the device so the filter loads (a file in use is also replaced this way).
Restart-MagicMouse (Get-PresentMagicMouse)

# 5. Report whether Windows actually started the driver.
Start-Sleep -Seconds 3
foreach ($id in Get-PresentMagicMouse) {
    $code = (Get-PnpDeviceProperty -InstanceId $id -KeyName DEVPKEY_Device_ProblemCode -ErrorAction SilentlyContinue).Data
    if ($code -and $code -ne 0) {
        $hint = switch ($code) {
            52 {
                if ($hvciRunning) { 'Windows rejected the driver signature. Memory integrity is on: turn it off (Windows Security > Device security > Core isolation) and reboot.' }
                else { 'Windows rejected the driver signature (test mode not active or untrusted certificate).' }
            }
            39 { 'A filter driver could not be loaded. Run uninstall.ps1 to get the mouse working again.' }
            19 { 'The driver service is missing. Run install.ps1 again.' }
            default { 'Run uninstall.ps1 to get the mouse working again.' }
        }
        Write-Warning "The mouse reports problem code $code. $hint"
    }
}
if (-not (Test-ServiceExists $ServiceName)) {
    throw 'The driver service disappeared during installation. Run install.ps1 again.'
}
$state = (& sc.exe query $ServiceName | Select-String 'STATE').ToString().Trim()
Write-Host "Driver: $state"
if ($state -notmatch 'RUNNING') {
    Write-Host 'If the mouse is switched off, switch it on: the driver starts when the mouse connects.'
}

Write-Host ''
Write-Host 'Done. Start MagicMouseWin.exe; the tray icon should say "active".'
