using MagicMouse.Core;
using Xunit;
using F = MagicMouse.Core.Tests.Mm1.Finger;

namespace MagicMouse.Core.Tests;

public class EngineTests
{
    private static Settings Quiet() => new()
    {
        Momentum = false,
        OneFingerSwipeBackForward = false,
        TwoFingerSwipeDesktops = false,
        ScrollAcceleration = 0,
        PointerSpeed = 1,
        ClickScrollGuard = 0,
    };

    private static Settings Guarded()
    {
        var s = Quiet();
        s.ClickScrollGuard = 0.5;   // default: 80 sensor units to start, 150 ms after a release
        return s;
    }

    /// <summary>One finger at (0, y) moving by dy per report, button as given.</summary>
    private static void Roll(Rig rig, int frames, ref int y, int dy, bool left)
    {
        for (int i = 0; i < frames; i++)
        {
            y += dy;
            rig.SendRaw(Mm1.Report(0, 0, left, false, new F(1, 0, y)));
        }
    }

    [Fact]
    public void Finger_roll_while_clicking_does_not_scroll()
    {
        var rig = new Rig(Guarded());
        int y = 500;
        rig.Send(new F(1, 0, y, 0x30));
        Roll(rig, 6, ref y, -10, left: false);  // finger rolls as the press builds up (60 units)
        Roll(rig, 5, ref y, -10, left: true);   // the click
        Roll(rig, 3, ref y, -10, left: false);  // springing back after release
        Assert.Equal(0, rig.Out.WheelTotal);
    }

    [Fact]
    public void Click_guard_still_lets_a_real_scroll_through()
    {
        var rig = new Rig(Guarded());
        rig.Drag(30, 0, -600, new F(1, 0, 500));
        Assert.InRange(rig.Out.WheelTotal, 450, 540);   // the first ~80 units start the scroll
    }

    [Fact]
    public void No_scroll_right_after_a_click()
    {
        var rig = new Rig(Guarded());
        int y = 500;
        rig.Send(new F(1, 0, y, 0x30));
        Roll(rig, 2, ref y, 0, left: true);
        Roll(rig, 10, ref y, -10, left: false);  // 100 units within ~110 ms of the release
        Assert.Equal(0, rig.Out.WheelTotal);
        Roll(rig, 20, ref y, -10, left: false);  // then a real scroll
        Assert.True(rig.Out.WheelTotal > 50);
    }

    [Fact]
    public void Resting_finger_needs_to_travel_again_before_scrolling()
    {
        var rig = new Rig(Guarded());
        int y = 900;
        rig.Send(new F(1, 0, y, 0x30));
        Roll(rig, 30, ref y, -20, left: false);  // scroll
        int scrolled = rig.Out.WheelTotal;
        Assert.True(scrolled > 400);
        Roll(rig, 30, ref y, 0, left: false);    // finger rests ~330 ms
        Roll(rig, 6, ref y, -10, left: false);   // roll before a click
        Assert.Equal(scrolled, rig.Out.WheelTotal);
    }

    [Fact]
    public void Finger_toward_front_scrolls_up()
    {
        var rig = new Rig(Quiet());
        rig.Drag(30, 0, -600, new F(1, 0, 500));
        rig.Lift();
        Assert.InRange(rig.Out.WheelTotal, 550, 600);
        Assert.Equal(0, rig.Out.HWheelTotal);
    }

    [Fact]
    public void Invert_flips_direction()
    {
        var s = Quiet();
        s.InvertVertical = true;
        var rig = new Rig(s);
        rig.Drag(30, 0, -600, new F(1, 0, 500));
        Assert.True(rig.Out.WheelTotal < -500);
    }

    [Fact]
    public void Horizontal_scroll_only_when_enabled()
    {
        var rig = new Rig(Quiet());
        rig.Drag(40, 600, 0, new F(1, -300, 0));
        Assert.Equal(0, rig.Out.HWheelTotal);

        var s = Quiet();
        s.NoHorizontalScroll = false;
        rig = new Rig(s);
        rig.Drag(40, 600, 0, new F(1, -300, 0));
        Assert.True(rig.Out.HWheelTotal > 400);
        Assert.Equal(0, rig.Out.WheelTotal);   // axis lock
    }

    [Fact]
    public void Notched_mode_sends_whole_notches()
    {
        var s = Quiet();
        s.SmoothScrolling = false;
        var rig = new Rig(s);
        rig.Drag(30, 0, -700, new F(1, 0, 500));
        Assert.NotEmpty(rig.Out.Wheels);
        Assert.All(rig.Out.Wheels, w => Assert.Equal(0, w % 120));
    }

    [Fact]
    public void Finger_count_filter()
    {
        var s = Quiet();
        s.ScrollFingers = ScrollFingers.Two;
        var rig = new Rig(s);
        rig.Drag(30, 0, -600, new F(1, 0, 500));
        Assert.Equal(0, rig.Out.WheelTotal);
        rig.Lift();
        rig.Drag(30, 0, -600, new F(1, -200, 500), new F(2, 200, 500));
        Assert.True(rig.Out.WheelTotal > 400);
    }

    [Fact]
    public void No_scroll_while_button_held()
    {
        var rig = new Rig(Quiet());
        for (int i = 0; i < 30; i++)
            rig.SendRaw(Mm1.Report(0, 0, true, false, new F(1, 0, 500 - i * 20)));
        Assert.Equal(0, rig.Out.WheelTotal);
    }

    [Fact]
    public void Fast_one_finger_swipe_right_goes_back_once()
    {
        var s = Quiet();
        s.OneFingerSwipeBackForward = true;
        var rig = new Rig(s);
        rig.Drag(8, 900, 0, new F(1, -500, 0));
        rig.Lift();
        Assert.Equal(new[] { "Keys:A6" }, rig.Out.Events);
    }

    [Fact]
    public void Swap_one_finger_swipe_goes_forward()
    {
        var s = Quiet();
        s.OneFingerSwipeBackForward = true;
        s.SwapOneFingerSwipe = true;
        var rig = new Rig(s);
        rig.Drag(8, 900, 0, new F(1, -500, 0));
        Assert.Equal(new[] { "Keys:A7" }, rig.Out.Events);
    }

    [Fact]
    public void Slow_swipe_is_not_a_gesture()
    {
        var s = Quiet();
        s.OneFingerSwipeBackForward = true;
        var rig = new Rig(s);
        rig.Drag(80, 900, 0, new F(1, -500, 0));   // ~900 ms
        Assert.Empty(rig.Out.Events);
    }

    [Fact]
    public void Two_finger_swipe_left_goes_to_next_desktop()
    {
        var s = Quiet();
        s.TwoFingerSwipeDesktops = true;
        var rig = new Rig(s);
        rig.Drag(8, -900, 0, new F(1, 300, -200), new F(2, 600, 200));
        Assert.Equal(new[] { "Keys:5B+11+27" }, rig.Out.Events);
    }

    [Fact]
    public void Two_finger_vertical_swipe_opens_task_view()
    {
        var s = Quiet();
        s.TwoFingerVerticalSwipe = true;
        s.ScrollEnabled = false;
        var rig = new Rig(s);
        rig.Drag(8, 0, -900, new F(1, -200, 600), new F(2, 200, 600));
        Assert.Equal(new[] { "Keys:5B+09" }, rig.Out.Events);
    }

    [Theory]
    [InlineData(TapAction.Primary, "LeftDown,LeftUp")]
    [InlineData(TapAction.Secondary, "RightDown,RightUp")]
    [InlineData(TapAction.None, "")]
    public void One_finger_tap(TapAction action, string expected)
    {
        var s = Quiet();
        s.OneFingerTap = action;
        var rig = new Rig(s);
        rig.Send(new F(1, 0, 0, 0x30));
        rig.Send(new F(1, 5, 3));
        rig.Send(new F(1, 6, 3));
        rig.Lift();
        Assert.Equal(expected, string.Join(",", rig.Out.Events));
    }

    [Fact]
    public void Long_touch_is_not_a_tap()
    {
        var s = Quiet();
        s.OneFingerTap = TapAction.Primary;
        var rig = new Rig(s);
        for (int i = 0; i < 40; i++) rig.Send(new F(1, 0, 0));
        rig.Lift();
        Assert.Empty(rig.Out.Events);
    }

    [Fact]
    public void Three_finger_tap()
    {
        var s = Quiet();
        s.ThreeFingerTap = TapAction.Middle;
        var rig = new Rig(s);
        var f = new[] { new F(1, -400, 0), new F(2, 0, 0), new F(3, 400, 0) };
        rig.Send(f);
        rig.Send(f);
        rig.Lift();
        Assert.Equal("MiddleDown,MiddleUp", string.Join(",", rig.Out.Events));
    }

    [Fact]
    public void Middle_click_in_center_zone()
    {
        var s = Quiet();
        s.MiddleClick = true;
        var rig = new Rig(s);
        Assert.True(rig.Engine.HandlesButtons);

        rig.SendRaw(Mm1.Report(0, 0, true, false, new F(1, 80, 0)));
        rig.SendRaw(Mm1.Report(0, 0, false, false, new F(1, 80, 0)));
        // Off to the left: a normal left click
        rig.SendRaw(Mm1.Report(0, 0, true, false, new F(1, -900, 0)));
        rig.SendRaw(Mm1.Report(0, 0, false, false, new F(1, -900, 0)));
        // Right side: hardware says right
        rig.SendRaw(Mm1.Report(0, 0, false, true, new F(1, 1000, 0)));
        rig.SendRaw(Mm1.Report(0, 0, false, false, new F(1, 1000, 0)));

        Assert.Equal("MiddleDown,MiddleUp,LeftDown,LeftUp,RightDown,RightUp", string.Join(",", rig.Out.Events));
    }

    [Fact]
    public void Buttons_untouched_when_middle_click_off()
    {
        var q = Quiet();
        q.AppMovesCursor = false;
        var rig = new Rig(q);
        Assert.False(rig.Engine.HandlesButtons);
        rig.SendRaw(Mm1.Report(0, 0, true, false, new F(1, 80, 0)));
        rig.SendRaw(Mm1.Report(0, 0, false, false, new F(1, 80, 0)));
        Assert.Empty(rig.Out.Events);
    }

    [Fact]
    public void App_moves_cursor_and_clicks_from_touch_reports()
    {
        var rig = new Rig(Quiet());   // AppMovesCursor is on by default
        Assert.True(rig.Engine.HandlesButtons);
        rig.SendRaw(Mm1.Report(5, -3, false, false, new F(1, 80, 0)));
        rig.SendRaw(Mm1.Report(-300, 200, false, false));
        Assert.Equal((-295, 197), (rig.Out.MoveX, rig.Out.MoveY));
        // Middle click is off: a press in the middle is a plain left click.
        rig.SendRaw(Mm1.Report(0, 0, true, false, new F(1, 80, 0)));
        rig.SendRaw(Mm1.Report(0, 0, false, false, new F(1, 80, 0)));
        Assert.Equal("LeftDown,LeftUp", string.Join(",", rig.Out.Events));
    }

    [Fact]
    public void Cursor_speed_scales_movement_and_keeps_fractions()
    {
        var s = Quiet();
        s.PointerSpeed = 0.5;
        var rig = new Rig(s);
        for (int i = 0; i < 4; i++)
            rig.SendRaw(Mm1.Report(3, -1, false, false, new F(1, 80, 0)));
        Assert.Equal((6, -2), (rig.Out.MoveX, rig.Out.MoveY));
    }

    [Fact]
    public void Paused_engine_still_moves_cursor_but_no_gestures()
    {
        var rig = new Rig(Quiet());
        rig.Engine.Process(Mm1.Parse(Mm1.Report(7, 0, false, false, new F(1, 0, 0, 0x30))), 0, gestures: false);
        for (int i = 1; i < 20; i++)
            rig.Engine.Process(Mm1.Parse(Mm1.Report(0, 0, false, false, new F(1, 0, i * 60, 0x40))), i * 11, gestures: false);
        Assert.Equal(7, rig.Out.MoveX);
        Assert.Equal(0, rig.Out.WheelTotal);
    }

    [Fact]
    public void Momentum_continues_after_lift_and_stops()
    {
        var s = Quiet();
        s.Momentum = true;
        var rig = new Rig(s);
        rig.Drag(10, 0, -600, new F(1, 0, 500));
        rig.Lift();
        int afterLift = rig.Out.WheelTotal;
        Assert.True(rig.Engine.IsMomentumActive);
        for (int i = 0; i < 400 && rig.Engine.IsMomentumActive; i++)
        {
            rig.T += 10;
            rig.Engine.Tick(rig.T);
        }
        Assert.False(rig.Engine.IsMomentumActive);
        Assert.True(rig.Out.WheelTotal > afterLift + 100);
    }

    [Fact]
    public void Moving_the_mouse_stops_momentum()
    {
        var s = Quiet();
        s.Momentum = true;
        var rig = new Rig(s);
        rig.Drag(10, 0, -600, new F(1, 0, 500));
        rig.Lift();
        Assert.True(rig.Engine.IsMomentumActive);
        rig.SendRaw(Mm1.Report(3, 2, false, false));   // tiny jitter keeps it going
        Assert.True(rig.Engine.IsMomentumActive);
        rig.SendRaw(Mm1.Report(25, 0, false, false));
        Assert.False(rig.Engine.IsMomentumActive);
        int total = rig.Out.WheelTotal;
        rig.T += 50;
        rig.Engine.Tick(rig.T);
        Assert.Equal(total, rig.Out.WheelTotal);
    }

    [Fact]
    public void New_touch_stops_momentum()
    {
        var s = Quiet();
        s.Momentum = true;
        var rig = new Rig(s);
        rig.Drag(10, 0, -600, new F(1, 0, 500));
        rig.Lift();
        Assert.True(rig.Engine.IsMomentumActive);
        rig.Send(new F(2, 0, 0, 0x30));
        Assert.False(rig.Engine.IsMomentumActive);
    }

    [Fact]
    public void No_scroll_while_mouse_moving_option()
    {
        var s = Quiet();
        s.NoScrollWhileMoving = true;
        var rig = new Rig(s);
        for (int i = 0; i < 30; i++)
            rig.SendRaw(Mm1.Report(20, 0, false, false, new F(1, 0, 500 - i * 20)));
        Assert.Equal(0, rig.Out.WheelTotal);
    }

    [Fact]
    public void Settings_roundtrip_json()
    {
        var s = new Settings { ScrollSpeed = 2.5, TwoFingerTap = TapAction.Secondary, ScrollFingers = ScrollFingers.Two };
        var back = Settings.FromJson(s.ToJson());
        Assert.Equal(2.5, back.ScrollSpeed);
        Assert.Equal(TapAction.Secondary, back.TwoFingerTap);
        Assert.Equal(ScrollFingers.Two, back.ScrollFingers);
        Assert.Contains("\"Secondary\"", s.ToJson());
    }
}
