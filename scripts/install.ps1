<#
.SYNOPSIS
  Installs the MagicMouseFilter driver and attaches it to every paired Magic Mouse (2009).
.PARAMETER DriverPath
  Path to MagicMouseFilter.sys (default: next to this script, or ..\driver\...\x64\Release).
#>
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
$bcd = (& bcdedit.exe /enum '{current}') -join "`n"
if ($bcd -notmatch 'testsigning\s+Yes') {
    Write-Warning @'
Test signing is OFF, so Windows will refuse to load a self-signed driver.
Enable it and reboot:   bcdedit /set testsigning on
(Secure Boot must be off in the BIOS/UEFI for test signing to work.)
'@
}

# 2. Copy the binary and register the kernel service.
$target = Join-Path $env:SystemRoot "System32\drivers\$ServiceName.sys"
$existing = Test-ServiceExists $ServiceName
Copy-Item $DriverPath $target -Force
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
    throw 'No paired Magic Mouse (2009) found. Pair it in Windows Bluetooth settings, then run this script again.'
}
Write-Host "Filter attached to: $($all.InstanceId -join ', ')"

# 4. Restart the device so the filter loads (a file in use is also replaced this way).
Restart-MagicMouse (Get-PresentMagicMouse)

Write-Host ''
Write-Host 'Done. Start MagicMouseWin.exe; the tray icon should say "active".'
