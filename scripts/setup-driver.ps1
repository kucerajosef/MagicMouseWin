<#
.SYNOPSIS
  Used by the installer. Runs install.ps1 and records the outcome for Setup to show.
.PARAMETER AtNextBoot
  Don't install now: register a one-time task that runs this script (as SYSTEM) at the
  next startup, once Test Mode is active.
.NOTES
  Exit codes: 0 = driver installed and loaded, 1 = failed, 2 = installed with warnings
  (e.g. Windows refused to load it). Details: %ProgramData%\MagicMouseWin\install-result.txt,
  full log: install.log next to it.
#>
param([switch]$AtNextBoot)

$ErrorActionPreference = 'Stop'
$TaskName = 'MagicMouseWin finish setup'
$dataDir = Join-Path $env:ProgramData 'MagicMouseWin'
New-Item -ItemType Directory -Force $dataDir | Out-Null
$resultFile = Join-Path $dataDir 'install-result.txt'
# Tells the tray app that a restart is still needed (removed when the boot task runs).
$pendingFile = Join-Path $dataDir 'restart-pending'

if ($AtNextBoot) {
    $ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $action = New-ScheduledTaskAction -Execute $ps -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
        -ExecutionTimeLimit (New-TimeSpan -Minutes 10)
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal `
        -Settings $settings -Force | Out-Null
    Set-Content -Path $resultFile -Encoding UTF8 -Value 'The driver will be installed at the next restart.'
    Set-Content -Path $pendingFile -Value ''
    exit 0
}

# One-shot: remove the boot task (if that's how we were started) before doing anything else.
Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $pendingFile -Force -ErrorAction SilentlyContinue

Start-Transcript -Path (Join-Path $dataDir 'install.log') -Force | Out-Null
$warnings = @()
$code = 0
try {
    & "$PSScriptRoot\install.ps1" -WarningVariable +warnings
    if ($warnings.Count -gt 0) { $code = 2 }
    $summary = if ($code -eq 0) { 'Driver installed.' } else { ($warnings | ForEach-Object { "$_" }) -join "`r`n" }
} catch {
    $code = 1
    $summary = $_.Exception.Message
    Write-Host "ERROR: $summary"
}
Stop-Transcript | Out-Null
Set-Content -Path $resultFile -Encoding UTF8 -Value $summary
exit $code
