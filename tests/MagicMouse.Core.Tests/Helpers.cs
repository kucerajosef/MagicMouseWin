using MagicMouse.Core;

namespace MagicMouse.Core.Tests;

/// <summary>Builds raw Magic Mouse 1 reports (the inverse of ReportParser).</summary>
public static class Mm1
{
    public record struct Finger(int Id, int X, int Y, byte State = 0x40, int Major = 40);

    public static byte[] Report(int dx = 0, int dy = 0, bool left = false, bool right = false, params Finger[] fingers)
    {
        var r = new byte[6 + 8 * fingers.Length];
        r[0] = 0x29;
        r[1] = (byte)(dx & 0xFF);
        r[2] = (byte)(dy & 0xFF);
        r[3] = (byte)((left ? 1 : 0) | (right ? 2 : 0) | (((dx >> 8) & 3) << 2) | (((dy >> 8) & 3) << 4));
        for (int i = 0; i < fingers.Length; i++)
        {
            var f = fingers[i];
            var t = r.AsSpan(6 + i * 8, 8);
            int rawY = -f.Y;
            t[0] = (byte)(f.X & 0xFF);
            t[1] = (byte)(((f.X >> 8) & 0x0F) | ((rawY & 0x0F) << 4));
            t[2] = (byte)((rawY >> 4) & 0xFF);
            t[3] = (byte)f.Major;
            t[4] = (byte)(f.Major / 2);
            t[5] = (byte)(((f.Id & 3) << 6) | 10);
            t[6] = (byte)(((f.Id >> 2) & 3) | ((0 + 32) << 2));
            t[7] = f.State;
        }
        return r;
    }

    public static MouseReport Parse(byte[] raw) => ReportParser.Parse(raw)!;
}

/// <summary>Builds raw Magic Mouse 2 reports (0x12): same touch layout, 14-byte header.</summary>
public static class Mm2
{
    public static byte[] Report(int dx = 0, int dy = 0, bool left = false, bool right = false, params Mm1.Finger[] fingers)
    {
        var mm1 = Mm1.Report(0, 0, false, false, fingers);
        var r = new byte[14 + 8 * fingers.Length];
        r[0] = 0x12;
        r[1] = (byte)((left ? 1 : 0) | (right ? 2 : 0));
        r[2] = (byte)dx; r[3] = (byte)(dx >> 8);
        r[4] = (byte)dy; r[5] = (byte)(dy >> 8);
        mm1.AsSpan(6).CopyTo(r.AsSpan(14));
        return r;
    }

    public static byte[] Plain(int dx, int dy, bool left = false) =>
        new byte[] { 0x12, (byte)(left ? 1 : 0), (byte)dx, (byte)(dx >> 8), (byte)dy, (byte)(dy >> 8), 0, 0 };
}

public sealed class Recorder : IInputSink
{
    public readonly List<string> Events = new();
    public int WheelTotal, HWheelTotal;
    public readonly List<int> Wheels = new();

    public void Wheel(int delta) { WheelTotal += delta; Wheels.Add(delta); }
    public void HWheel(int delta) => HWheelTotal += delta;
    public int MoveX, MoveY;
    public void Move(int dx, int dy) { MoveX += dx; MoveY += dy; }
    public void Button(MouseButton button, bool down) => Events.Add($"{button}{(down ? "Down" : "Up")}");
    public void KeyCombo(params ushort[] keys) => Events.Add("Keys:" + string.Join("+", keys.Select(k => k.ToString("X2"))));
}

/// <summary>Drives an engine with a finger path at ~90 Hz.</summary>
public sealed class Rig
{
    public readonly Recorder Out = new();
    public readonly GestureEngine Engine;
    public double T;

    public Rig(Settings? s = null) => Engine = new GestureEngine(Out, s ?? new Settings());

    public void Send(params Mm1.Finger[] fingers) => SendRaw(Mm1.Report(0, 0, false, false, fingers));

    public void SendRaw(byte[] raw)
    {
        Engine.Process(Mm1.Parse(raw), T);
        T += 11;
    }

    /// <summary>Move fingers linearly from their start offsets by (dx, dy) over the given frames.</summary>
    public void Drag(int frames, int dx, int dy, params Mm1.Finger[] start)
    {
        for (int i = 0; i <= frames; i++)
        {
            var f = start.Select(s => s with
            {
                X = s.X + dx * i / frames,
                Y = s.Y + dy * i / frames,
                State = (byte)(i == 0 ? 0x30 : 0x40),
            }).ToArray();
            Send(f);
        }
    }

    public void Lift() => Send();
}
