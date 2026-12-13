<#
.SYNOPSIS
  Used by the installer while the driver isn't Microsoft-signed: turns on Windows Test Mode
  (takes effect at the next restart) and schedules the driver installation for that restart.
  BitLocker, if on, is paused for one restart: changing boot settings would otherwise make
  Windows ask for the recovery key.
#>
$ErrorActionPreference = 'Stop'
$dataDir = Join-Path $env:ProgramData 'MagicMouseWin'
New-Item -ItemType Directory -Force $dataDir | Out-Null
$resultFile = Join-Path $dataDir 'install-result.txt'

# Pause BitLocker on the system drive for one restart. Fails harmlessly when it isn't on.
& manage-bde.exe -protectors -disable $env:SystemDrive -RebootCount 1 2>&1 | Out-Null

$out = (& bcdedit.exe /set testsigning on 2>&1) -join "`r`n"
if ($LASTEXITCODE -ne 0) {
    Set-Content -Path $resultFile -Encoding UTF8 -Value "bcdedit failed: $out"
    exit 1
}

& "$PSScriptRoot\setup-driver.ps1" -AtNextBoot
exit $LASTEXITCODE
