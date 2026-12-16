namespace MagicMouse.Core;

/// <summary>Contact state from the top nibble of touch byte 7 (see hid-magicmouse.c).</summary>
public enum TouchState : byte
{
    None = 0x00,
    Start = 0x30,
    Drag = 0x40,
}

/// <summary>
/// One finger on the Magic Mouse surface. Coordinates are raw sensor units:
/// X grows to the right (about -1100..1258), Y grows toward the user / back of
/// the mouse (about -2047..1589). Roughly 40 units per millimetre.
/// </summary>
public readonly record struct Touch(
    int Id, int X, int Y, int Major, int Minor, int Size, int Orientation, byte RawState)
{
    public TouchState State => (TouchState)(RawState & 0xF0);

    /// <summary>Finger is firmly on the surface (not hovering or lifting).</summary>
    public bool IsActive => State is TouchState.Start or TouchState.Drag;
}

public sealed record MouseReport(int Dx, int Dy, bool Left, bool Right, IReadOnlyList<Touch> Touches, bool HasTouchData);

public static class ReportParser
{
    public const byte StandardReportId = 0x10;
    public const byte Mm1TouchReportId = 0x29;
    /// <summary>Magic Mouse 2: plain (8 bytes) and multi-touch (14 + 8 per finger) reports.</summary>
    public const byte Mm2ReportId = 0x12;

    public const int MinX = -1100, MaxX = 1258, MinY = -1589, MaxY = 2047;

    /// <summary>Feature report that turns on multi-touch reporting (Magic Mouse 1).</summary>
    public static readonly byte[] Mm1EnableMultitouch = { 0xD7, 0x01 };

    /// <summary>Feature report that turns on multi-touch reporting (Magic Mouse 2 and the USB-C model).</summary>
    public static readonly byte[] Mm2EnableMultitouch = { 0xF1, 0x02, 0x01 };

    /// <summary>
    /// Parse one input report, starting at the report id (the HIDP 0xA1 header
    /// already removed). Returns null for reports that are not understood.
    /// </summary>
    public static MouseReport? Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length == 0) return null;

        switch (d[0])
        {
            case Mm1TouchReportId:
            {
                // 6 bytes of prefix, then N * 8 bytes of touch data.
                if (d.Length < 6 || (d.Length - 6) % 8 != 0) return null;
                int dx = (int)(((uint)(d[3] & 0x0C) << 28) | ((uint)d[1] << 22)) >> 22;
                int dy = (int)(((uint)(d[3] & 0x30) << 26) | ((uint)d[2] << 22)) >> 22;
                int n = (d.Length - 6) / 8;
                var touches = new Touch[n];
                for (int i = 0; i < n; i++)
                    touches[i] = ParseMm1Touch(d.Slice(6 + i * 8, 8));
                return new MouseReport(dx, dy, (d[3] & 1) != 0, (d[3] & 2) != 0, touches, true);
            }
            case Mm2ReportId:
            {
                // id, buttons, X int16 LE, Y int16 LE, 2 bytes: 8 bytes plain.
                // Multi-touch: 14-byte header (same first 6 bytes), then N * 8 bytes of
                // touch data in the same layout as Magic Mouse 1.
                bool plain = d.Length == 8;
                if (!plain && (d.Length < 14 || (d.Length - 14) % 8 != 0)) return null;
                int dx = (short)(d[2] | (d[3] << 8));
                int dy = (short)(d[4] | (d[5] << 8));
                int n = plain ? 0 : (d.Length - 14) / 8;
                var touches = new Touch[n];
                for (int i = 0; i < n; i++)
                    touches[i] = ParseMm1Touch(d.Slice(14 + i * 8, 8));
                return new MouseReport(dx, dy, (d[1] & 1) != 0, (d[1] & 2) != 0, touches, !plain);
            }
            case StandardReportId:
            {
                // buttons(1) X(int16 LE) Y(int16 LE)
                if (d.Length < 6) return null;
                int dx = (short)(d[2] | (d[3] << 8));
                int dy = (short)(d[4] | (d[5] << 8));
                return new MouseReport(dx, dy, (d[1] & 1) != 0, (d[1] & 2) != 0, Array.Empty<Touch>(), false);
            }
            default:
                return null;
        }
    }

    public static Touch ParseMm1Touch(ReadOnlySpan<byte> t)
    {
        int id = ((t[6] << 2) | (t[5] >> 6)) & 0xF;
        int x = (t[1] << 28 | t[0] << 20) >> 20;                    // 12-bit signed
        int y = -((t[2] << 24 | t[1] << 16) >> 20);                 // 12-bit signed, flipped
        int size = t[5] & 0x3F;
        int orientation = (t[6] >> 2) - 32;
        return new Touch(id, x, y, t[3], t[4], size, orientation, t[7]);
    }
}
