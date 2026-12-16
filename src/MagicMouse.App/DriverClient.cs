using System.ComponentModel;
using Microsoft.Win32.SafeHandles;

namespace MagicMouse.App;

/// <summary>Mirror of MMF_INFO in driver/MagicMouseFilter/Public.h.</summary>
public readonly record struct DriverInfo(uint Version, uint Channels, uint Generation, uint Flags, uint ReportsSeen, uint Dropped,
    uint InboundCapacity, uint InboundErrors, uint LastInboundStatus, uint Rewritten, uint StdReportLen, uint Mm2ReportLen)
{
    public const uint ControlChannel = 0x1, InterruptChannel = 0x2;   // MMF_CHANNEL_*
    public bool HasControl => (Channels & ControlChannel) != 0;
    public bool HasInterrupt => (Channels & InterruptChannel) != 0;
    public bool Connected => HasControl && HasInterrupt;
}

/// <summary>
/// Talks to the MagicMouseFilter driver through \\.\MagicMouseFilter.
/// The handle is overlapped, so a blocking Read on one thread doesn't hold
/// up IOCTLs from another.
/// </summary>
public sealed unsafe class DriverClient : IDisposable
{
    public const string DevicePath = @"\\.\MagicMouseFilter";
    public const int MaxReport = 128;                  // MMF_MAX_REPORT
    public const uint ExpectedVersion = 5;

    public const uint FlagTranslate = 0x1;             // MMF_FLAG_TRANSLATE
    public const uint FlagSuppressButtons = 0x2;       // MMF_FLAG_SUPPRESS_BUTTONS

    private const uint FileAnyAccess = 0, FileWriteAccess = 2;
    // CTL_CODE(FILE_DEVICE_UNKNOWN, 0x800 + fn, METHOD_BUFFERED, access)
    private static uint Ioctl(int fn, uint access) => (0x22u << 16) | (access << 14) | ((0x800u + (uint)fn) << 2);
    private static readonly uint IoctlGetInfo = Ioctl(0, FileAnyAccess);
    private static readonly uint IoctlSetFlags = Ioctl(1, FileWriteAccess);
    private static readonly uint IoctlSetFeature = Ioctl(2, FileWriteAccess);

    private readonly SafeFileHandle _h;

    private DriverClient(SafeFileHandle h) => _h = h;

    /// <summary>Returns null and the Win32 error if the driver isn't loaded (2) or is in use (5 / 32).</summary>
    public static DriverClient? TryOpen(out int error)
    {
        var h = Native.CreateFileW(DevicePath, Native.GENERIC_READ | Native.GENERIC_WRITE, 0, 0,
            Native.OPEN_EXISTING, Native.FILE_FLAG_OVERLAPPED, 0);
        if (h.IsInvalid)
        {
            error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            h.Dispose();
            return null;
        }
        error = 0;
        return new DriverClient(h);
    }

    public DriverInfo GetInfo()
    {
        const int n = 12;
        uint* info = stackalloc uint[n];
        new Span<uint>(info, n).Clear();
        Control(IoctlGetInfo, null, 0, info, n * sizeof(uint));   // an older driver fills only the first 6
        return new DriverInfo(info[0], info[1], info[2], info[3], info[4], info[5], info[6], info[7], info[8], info[9], info[10], info[11]);
    }

    public void SetFlags(uint flags) => Control(IoctlSetFlags, &flags, sizeof(uint), null, 0);

    public void SetFeature(byte[] report)
    {
        fixed (byte* p = report)
            Control(IoctlSetFeature, p, report.Length, null, 0);
    }

    /// <summary>Blocks until the driver has a report. Returns its length (report id first).</summary>
    public int Read(byte[] buffer)
    {
        if (buffer.Length < MaxReport) throw new ArgumentException("buffer too small");
        using var ev = new ManualResetEvent(false);
        var ov = new NativeOverlapped { EventHandle = ev.SafeWaitHandle.DangerousGetHandle() };
        fixed (byte* p = buffer)
        {
            if (!Native.ReadFile(_h, p, buffer.Length, out _, &ov))
            {
                int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if (err != Native.ERROR_IO_PENDING) throw new Win32Exception(err);
            }
            if (!Native.GetOverlappedResult(_h, &ov, out int read, true))
                throw new Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            return read;
        }
    }

    private void Control(uint code, void* inBuf, int inLen, void* outBuf, int outLen)
    {
        using var ev = new ManualResetEvent(false);
        var ov = new NativeOverlapped { EventHandle = ev.SafeWaitHandle.DangerousGetHandle() };
        if (!Native.DeviceIoControl(_h, code, inBuf, inLen, outBuf, outLen, out _, &ov))
        {
            int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            if (err != Native.ERROR_IO_PENDING) throw new Win32Exception(err);
        }
        if (!Native.GetOverlappedResult(_h, &ov, out _, true))
            throw new Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
    }

    public void Dispose()
    {
        if (_h.IsClosed) return;
        Native.CancelIoEx(_h, null);
        _h.Dispose();
    }
}
