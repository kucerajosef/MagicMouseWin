namespace MagicMouse.Core;

public enum MouseButton { Left, Right, Middle }

public static class Vk
{
    public const ushort Tab = 0x09, Control = 0x11, Left = 0x25, Right = 0x27,
        D = 0x44, LWin = 0x5B, BrowserBack = 0xA6, BrowserForward = 0xA7;
}

/// <summary>Where the gesture engine sends its output (SendInput on Windows, a recorder in tests).</summary>
public interface IInputSink
{
    /// <summary>Vertical wheel; positive scrolls up (WHEEL_DELTA = 120 per notch).</summary>
    void Wheel(int delta);
    /// <summary>Horizontal wheel; positive scrolls right.</summary>
    void HWheel(int delta);
    void Button(MouseButton button, bool down);
    /// <summary>Relative pointer movement in mouse units (Windows applies pointer speed/acceleration).</summary>
    void Move(int dx, int dy);
    /// <summary>Press the keys in order, then release them in reverse order.</summary>
    void KeyCombo(params ushort[] keys);
}
