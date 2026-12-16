using System.Runtime.InteropServices;
using static MagicMouse.App.Native;

namespace MagicMouse.App;

/// <summary>
/// Name and battery level through the normal Windows HID stack. Best effort:
/// Windows keeps the mouse collection itself locked, so this only works for
/// collections it lets us open.
/// </summary>
public static unsafe class HidInfo
{
    // Bluetooth HID paths look like
    // \\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&000205ac_pid&030d&col02#...
    // Vendor id is 0002+05AC (USB-IF) or 0001+004C (Bluetooth SIG), depending on the mouse.
    // Product ids: 030D Magic Mouse (2009), 0269 Magic Mouse 2 (2015), 0323 Magic Mouse (USB-C, 2024).
    private static readonly string[] Mm1Ids = { "030d" };
    private static readonly string[] Mm2Ids = { "0269", "0323" };
    private static readonly string[] Patterns = Mm1Ids.Concat(Mm2Ids)
        .SelectMany(pid => new[] { $"_vid&0001004c_pid&{pid}", $"_vid&000205ac_pid&{pid}", $"vid_05ac&pid_{pid}" }).ToArray();

    /// <summary>
    /// Which model is connected, judged by the HID devices Windows has for it.
    /// Unknown if none or both kinds are present.
    /// </summary>
    public static MouseModel Model()
    {
        bool mm1 = false, mm2 = false;
        try
        {
            foreach (var path in FindPaths())
            {
                var p = path.ToLowerInvariant();
                if (Mm1Ids.Any(id => p.Contains("pid&" + id) || p.Contains("pid_" + id))) mm1 = true;
                if (Mm2Ids.Any(id => p.Contains("pid&" + id) || p.Contains("pid_" + id))) mm2 = true;
            }
        }
        catch (Exception)
        {
            return MouseModel.Unknown;
        }
        return mm1 == mm2 ? MouseModel.Unknown : mm1 ? MouseModel.MagicMouse1 : MouseModel.MagicMouse2;
    }

    /// <summary>Apple battery feature report used by its Bluetooth mice and keyboards.</summary>
    private const byte BatteryReportId = 0x47;

    public static (string? Name, int? Battery) Query()
    {
        string? name = null;
        int? battery = null;
        char* buf = stackalloc char[128];
        foreach (var path in FindPaths())
        {
            using var h = Open(path);
            if (h is null) continue;

            if (name is null)
            {
                new Span<char>(buf, 128).Clear();
                if (HidD_GetProductString(h, buf, 256))
                {
                    var s = new string(buf).TrimEnd('\0');
                    if (s.Length > 0) name = s;
                }
            }

            battery ??= ReadBattery(h);
            if (name is not null && battery is not null) break;
        }
        return (name, battery);
    }

    /// <summary>
    /// Usage page:usage and input report length (incl. report id) of each HID
    /// collection of the mouse, e.g. "0001:0002 in 8". For diagnostics.
    /// </summary>
    public static string Layout()
    {
        var parts = new List<string>();
        try
        {
            foreach (var path in FindPaths())
            {
                using var h = Open(path);
                if (h is null) { parts.Add("(no access)"); continue; }
                if (!HidD_GetPreparsedData(h, out nint pp)) { parts.Add("(no caps)"); continue; }
                try
                {
                    if (HidP_GetCaps(pp, out var caps) == 0x00110000)
                        parts.Add($"{caps.UsagePage:X4}:{caps.Usage:X4} in {caps.InputReportByteLength}");
                }
                finally
                {
                    HidD_FreePreparsedData(pp);
                }
            }
        }
        catch (Exception e)
        {
            parts.Add(e.GetType().Name);
        }
        return parts.Count == 0 ? "no collections found" : string.Join(", ", parts);
    }

    private static int? ReadBattery(Microsoft.Win32.SafeHandles.SafeFileHandle h)
    {
        if (!HidD_GetPreparsedData(h, out nint pp)) return null;
        try
        {
            if (HidP_GetCaps(pp, out var caps) != 0x00110000 /* HIDP_STATUS_SUCCESS */ || caps.FeatureReportByteLength < 2)
                return null;
            var buf = new byte[caps.FeatureReportByteLength];
            buf[0] = BatteryReportId;
            fixed (byte* p = buf)
                if (!HidD_GetFeature(h, p, buf.Length)) return null;
            return buf[1] <= 100 ? buf[1] : null;
        }
        finally
        {
            HidD_FreePreparsedData(pp);
        }
    }

    private static Microsoft.Win32.SafeHandles.SafeFileHandle? Open(string path)
    {
        foreach (uint access in new[] { GENERIC_READ | GENERIC_WRITE, 0u })
        {
            var h = CreateFileW(path, access, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, 0, 0);
            if (!h.IsInvalid) return h;
            h.Dispose();
        }
        return null;
    }

    public static List<string> FindPaths()
    {
        var result = new List<string>();
        HidD_GetHidGuid(out Guid hid);
        nint set = SetupDiGetClassDevsW(ref hid, 0, 0, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == -1) return result;
        try
        {
            var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, 0, ref hid, i, ref data); i++)
            {
                SetupDiGetDeviceInterfaceDetailW(set, ref data, null, 0, out int size, 0);
                if (size <= 4) continue;
                var detailBuf = new byte[size];
                fixed (byte* detail = detailBuf)
                {
                    *(int*)detail = IntPtr.Size == 8 ? 8 : 6; // sizeof(SP_DEVICE_INTERFACE_DETAIL_DATA_W)
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, size, out _, 0)) continue;
                    var path = new string((char*)(detail + 4));
                    var lower = path.ToLowerInvariant();
                    if (Patterns.Any(lower.Contains)) result.Add(path);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return result;
    }
}
