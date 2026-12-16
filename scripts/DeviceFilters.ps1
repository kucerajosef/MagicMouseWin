# Shared helper: add/remove a LowerFilters entry on the Magic Mouse's Bluetooth HID device node.
# Dot-source this file; it isn't meant to be run directly.

$script:ServiceName = 'MagicMouseFilter'

# Bluetooth HID service UUID + Apple vendor id. PID 030D = Magic Mouse (2009),
# 0269 = Magic Mouse 2 (2015, Lightning), 0323 = Magic Mouse (2024, USB-C).
# The vendor id is prefixed by its source: 0002 = USB-IF (Apple = 05AC),
# 0001 = Bluetooth SIG (Apple = 004C). Mice may report either, so accept both.
# Only Bluetooth: a Magic Mouse used over its charging cable isn't filtered.
$script:DevicePattern = 'BTHENUM\\\{00001124-0000-1000-8000-00805F9B34FB\}_VID&(000205AC|0001004C)_PID&(030D|0269|0323)'

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class MmfSetupApi
{
    const int DIGCF_ALLCLASSES = 0x4;
    const int SPDRP_LOWERFILTERS = 0x12;

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetupDiGetClassDevsW(IntPtr cls, string enumerator, IntPtr parent, int flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA data, StringBuilder id, int size, out int required);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, int prop, out int type, byte[] buf, int size, out int required);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, int prop, byte[] buf, int size);
    [DllImport("setupapi.dll")]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    // Returns the instance ids it changed.
    public static List<string> Update(string idRegex, string filter, bool add)
    {
        var changed = new List<string>();
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, "BTHENUM", IntPtr.Zero, DIGCF_ALLCLASSES);
        if (set == new IntPtr(-1)) throw new System.ComponentModel.Win32Exception();
        try
        {
            var data = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
            for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
            {
                var sb = new StringBuilder(512);
                int req;
                if (!SetupDiGetDeviceInstanceIdW(set, ref data, sb, sb.Capacity, out req)) continue;
                string id = sb.ToString();
                if (!System.Text.RegularExpressions.Regex.IsMatch(id, idRegex, System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;

                var filters = new List<string>();
                int type;
                var buf = new byte[4096];
                if (SetupDiGetDeviceRegistryPropertyW(set, ref data, SPDRP_LOWERFILTERS, out type, buf, buf.Length, out req))
                    foreach (var f in Encoding.Unicode.GetString(buf, 0, req).Split('\0'))
                        if (f.Length > 0) filters.Add(f);

                bool has = filters.Exists(f => string.Equals(f, filter, StringComparison.OrdinalIgnoreCase));
                if (add == has) continue;
                if (add) filters.Add(filter);
                else filters.RemoveAll(f => string.Equals(f, filter, StringComparison.OrdinalIgnoreCase));

                byte[] value = Encoding.Unicode.GetBytes(string.Join("\0", filters) + "\0\0");
                bool ok = filters.Count == 0
                    ? SetupDiSetDeviceRegistryPropertyW(set, ref data, SPDRP_LOWERFILTERS, null, 0)
                    : SetupDiSetDeviceRegistryPropertyW(set, ref data, SPDRP_LOWERFILTERS, value, value.Length);
                if (!ok) throw new System.ComponentModel.Win32Exception();
                changed.Add(id);
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return changed;
    }
}
'@

# Lower filters on the mouse whose driver service no longer exists (for example left behind by
# an uninstalled Magic Mouse utility). Windows can't start a device with a missing filter: the
# mouse then shows "driver error". Removes them and returns their names.
function Remove-DanglingFilters {
    $removed = @()
    $devices = Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -match $DevicePattern }
    foreach ($dev in $devices) {
        $filters = (Get-PnpDeviceProperty -InstanceId $dev.InstanceId -KeyName DEVPKEY_Device_LowerFilters -ErrorAction SilentlyContinue).Data
        foreach ($f in @($filters)) {
            if (-not $f) { continue }
            if (-not (Test-ServiceExists $f)) {
                Write-Warning "Removing leftover filter '$f' from the mouse (its driver is not installed)."
                [void][MmfSetupApi]::Update($DevicePattern, $f, $false)
                $removed += $f
            }
        }
    }
    return $removed
}

# Instance ids of matching mice that are present (working or failed), so they can be restarted.
function Get-PresentMagicMouse {
    Get-PnpDevice -ErrorAction SilentlyContinue |
        Where-Object { $_.InstanceId -match $DevicePattern -and $_.Status -in 'OK', 'Error', 'Degraded' } |
        ForEach-Object InstanceId
}

# True if a service (driver) with this name is registered. The registry is used because
# Get-Service doesn't reliably see kernel drivers in Windows PowerShell 5.1.
function Test-ServiceExists([string]$Name) {
    Test-Path -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Services\$Name"
}

# A deleted service whose driver is still loaded keeps its registry key (with DeleteFlag)
# until the driver unloads; Windows then removes the key.
function Test-ServicePendingDelete([string]$Name) {
    $key = "HKLM:\SYSTEM\CurrentControlSet\Services\$Name"
    (Test-Path -LiteralPath $key) -and
        ($null -ne (Get-ItemProperty -LiteralPath $key -Name DeleteFlag -ErrorAction SilentlyContinue))
}

function Wait-ServiceGone([string]$Name, [int]$Seconds = 15) {
    for ($i = 0; $i -lt $Seconds; $i++) {
        if (-not (Test-ServiceExists $Name)) { return $true }
        Start-Sleep -Seconds 1
    }
    -not (Test-ServiceExists $Name)
}

function Restart-MagicMouse([string[]]$InstanceIds) {
    foreach ($id in $InstanceIds) {
        Write-Host "Restarting $id"
        & pnputil.exe /restart-device "$id" | Out-Null
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "Could not restart the device automatically. Turn the mouse off and on (or reboot)."
        }
    }
}

function Assert-Admin {
    $p = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run this script from an elevated (Administrator) PowerShell.'
    }
}
