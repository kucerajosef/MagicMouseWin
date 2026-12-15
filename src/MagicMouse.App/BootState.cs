using Microsoft.Win32;

namespace MagicMouse.App;

/// <summary>
/// Whether Windows can load the preview (test-signed) driver: it needs Test Mode, and
/// Test Mode is ignored while Secure Boot is on. Read from the registry; no admin needed.
/// </summary>
public static class BootState
{
    /// <summary>True/false, or null if unknown (legacy BIOS, no access).</summary>
    public static bool? SecureBootOn
    {
        get
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
                return key?.GetValue("UEFISecureBootEnabled") is int v ? v == 1 : null;
            }
            catch (Exception) { return null; }
        }
    }

    /// <summary>Test Mode active in the running boot (not just set for the next one).</summary>
    public static bool? TestModeActive
    {
        get
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control");
                return key?.GetValue("SystemStartOptions") is string s
                    ? s.Contains("TESTSIGNING", StringComparison.OrdinalIgnoreCase)
                    : null;
            }
            catch (Exception) { return null; }
        }
    }

    /// <summary>Why Windows won't load the preview driver, or null if nothing blocks it.</summary>
    public static string? DriverBlockedReason =>
        SecureBootOn == true ? "Secure Boot is on"
        : TestModeActive == false ? "Test Mode is off"
        : null;

    public static string Summary =>
        $"Secure Boot {Describe(SecureBootOn, "on", "off")}, Test Mode {Describe(TestModeActive, "active", "not active")}";

    private static string Describe(bool? v, string yes, string no) => v is null ? "unknown" : v.Value ? yes : no;
}
