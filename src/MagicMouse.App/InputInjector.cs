using MagicMouse.Core;
using static MagicMouse.App.Native;

namespace MagicMouse.App;

/// <summary>Sends the gesture engine's output to Windows with SendInput.</summary>
public sealed unsafe class InputInjector : IInputSink
{
    // Tags our own events so they can be recognised in hooks if ever needed.
    private const nint Signature = 0x4D4D5749; // "MMWI"

    // Diagnostics
    public long Moves, MoveTravel, Sent, Failed;
    public int LastError;

    public void Wheel(int delta) => Mouse(MOUSEEVENTF_WHEEL, delta);
    public void HWheel(int delta) => Mouse(MOUSEEVENTF_HWHEEL, delta);

    public void Move(int dx, int dy)
    {
        var input = new INPUT { type = INPUT_MOUSE };
        input.u.mi = new MOUSEINPUT { dx = dx, dy = dy, dwFlags = MOUSEEVENTF_MOVE, dwExtraInfo = Signature };
        Interlocked.Increment(ref Moves);
        Interlocked.Add(ref MoveTravel, Math.Abs(dx) + Math.Abs(dy));
        Send(&input, 1);
    }

    public void Button(MouseButton button, bool down)
    {
        uint flags = (button, down) switch
        {
            (MouseButton.Left, true) => MOUSEEVENTF_LEFTDOWN,
            (MouseButton.Left, false) => MOUSEEVENTF_LEFTUP,
            (MouseButton.Right, true) => MOUSEEVENTF_RIGHTDOWN,
            (MouseButton.Right, false) => MOUSEEVENTF_RIGHTUP,
            (MouseButton.Middle, true) => MOUSEEVENTF_MIDDLEDOWN,
            _ => MOUSEEVENTF_MIDDLEUP,
        };
        Mouse(flags, 0);
    }

    public void KeyCombo(params ushort[] keys)
    {
        int n = keys.Length * 2;
        INPUT* inputs = stackalloc INPUT[n];
        for (int i = 0; i < keys.Length; i++)
        {
            inputs[i] = Key(keys[i], false);
            inputs[n - 1 - i] = Key(keys[i], true);
        }
        Send(inputs, n);
    }

    private static INPUT Key(ushort vk, bool up)
    {
        bool extended = vk is Vk.Left or Vk.Right or Vk.LWin or Vk.BrowserBack or Vk.BrowserForward;
        var input = new INPUT { type = INPUT_KEYBOARD };
        input.u.ki = new KEYBDINPUT
        {
            wVk = vk,
            dwFlags = (extended ? KEYEVENTF_EXTENDEDKEY : 0) | (up ? KEYEVENTF_KEYUP : 0),
            dwExtraInfo = Signature,
        };
        return input;
    }

    private void Mouse(uint flags, int data)
    {
        var input = new INPUT { type = INPUT_MOUSE };
        input.u.mi = new MOUSEINPUT { dwFlags = flags, mouseData = unchecked((uint)data), dwExtraInfo = Signature };
        Send(&input, 1);
    }

    private void Send(INPUT* inputs, int n)
    {
        Interlocked.Increment(ref Sent);
        if (SendInput((uint)n, inputs, sizeof(INPUT)) != (uint)n)
        {
            // 0 with no error usually means another program (UIPI: an elevated window) blocked it.
            LastError = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            Interlocked.Increment(ref Failed);
        }
    }
}
