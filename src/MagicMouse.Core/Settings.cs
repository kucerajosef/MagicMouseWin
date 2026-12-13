using System.Text.Json;
using System.Text.Json.Serialization;

namespace MagicMouse.Core;

public enum ScrollFingers { One, Two, OneOrTwo }
public enum TapAction { None, Primary, Secondary, Middle }

public sealed class Settings
{
    // Scrolling
    public bool ScrollEnabled { get; set; } = true;
    public bool NoHorizontalScroll { get; set; } = true;
    public bool InvertVertical { get; set; }
    public bool InvertHorizontal { get; set; }
    /// <summary>Lock each scroll gesture to the axis it starts on.</summary>
    public bool AxisLock { get; set; } = true;
    public bool NoScrollWhileMoving { get; set; }
    /// <summary>Send fine-grained wheel deltas instead of whole 120-unit notches.</summary>
    public bool SmoothScrolling { get; set; } = true;
    /// <summary>Keep scrolling (and slow down) after the finger lifts.</summary>
    public bool Momentum { get; set; } = true;
    /// <summary>Scroll speed multiplier, 0.25 .. 4.</summary>
    public double ScrollSpeed { get; set; } = 1.0;
    /// <summary>Scroll acceleration, 0 .. 1.</summary>
    public double ScrollAcceleration { get; set; } = 0.5;
    public ScrollFingers ScrollFingers { get; set; } = ScrollFingers.OneOrTwo;
    /// <summary>
    /// Click guard, 0 .. 1: ignore the small finger roll of a click. Higher = more
    /// finger travel needed before scrolling starts (0 = scroll immediately).
    /// </summary>
    public double ClickScrollGuard { get; set; } = 0.5;

    // Pointer
    /// <summary>
    /// Move the cursor and click from the app instead of letting the driver turn
    /// touch reports back into normal mouse reports. Needs the app running.
    /// </summary>
    public bool AppMovesCursor { get; set; } = true;
    /// <summary>Cursor speed multiplier when the app moves the cursor, 0.1 .. 2.</summary>
    public double PointerSpeed { get; set; } = 0.5;

    // Clicks
    public bool MiddleClick { get; set; }
    /// <summary>Width of the middle-click zone as a fraction of the surface width.</summary>
    public double MiddleZoneWidth { get; set; } = 0.3;

    // Swipes (sensitivity 0 .. 1, higher = shorter swipe needed)
    public bool OneFingerSwipeBackForward { get; set; } = true;
    public bool SwapOneFingerSwipe { get; set; }
    public double OneFingerSwipeSensitivity { get; set; } = 0.5;
    public bool TwoFingerSwipeDesktops { get; set; } = true;
    public bool SwapTwoFingerSwipe { get; set; }
    public double TwoFingerSwipeSensitivity { get; set; } = 0.5;
    /// <summary>Fast two-finger swipe up opens Task View, down shows the desktop.</summary>
    public bool TwoFingerVerticalSwipe { get; set; }

    // Tap to click
    public TapAction OneFingerTap { get; set; } = TapAction.None;
    public TapAction TwoFingerTap { get; set; } = TapAction.None;
    public TapAction ThreeFingerTap { get; set; } = TapAction.None;

    // App
    public bool StartWithWindows { get; set; }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static Settings FromJson(string json) =>
        JsonSerializer.Deserialize<Settings>(json, Json) ?? new Settings();

    public Settings Clone() => FromJson(ToJson());
}
