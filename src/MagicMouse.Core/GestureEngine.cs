namespace MagicMouse.Core;

/// <summary>
/// Turns the stream of Magic Mouse reports into scroll, swipe, click and tap
/// actions. It doesn't depend on Windows: time is passed in (milliseconds,
/// monotonic) and output goes to an <see cref="IInputSink"/>, so it can be
/// unit-tested and replayed.
/// </summary>
public sealed class GestureEngine
{
    // Tunables (sensor units are ~40 per mm).
    public const double BaseScrollGain = 1.0;      // wheel units per sensor unit
    public const double SwipeWindowMs = 300;
    public const double TapMaxDurationMs = 250;
    public const double TapMaxTravel = 70;
    public const double TapMaxMouseMove = 40;
    public const double AxisLockDistance = 40;
    public const double MomentumDecayMs = 350;
    public const double MomentumMinVelocity = 0.15; // wheel units per ms to start
    public const double MomentumStopVelocity = 0.02;
    /// <summary>Moving the mouse this far (sensor units) stops momentum scrolling, so it
    /// does not carry on into whatever window the cursor moves over.</summary>
    public const double MomentumCancelMove = 20;
    // Click guard: a finger rolls a little when you press the mouse. Scrolling only
    // starts after this much travel (sensor units, ~43 per mm) at ClickScrollGuard = 1...
    public const double GuardMaxStartTravel = 160;
    // ...not within this long after a button is released...
    public const double GuardMaxReleaseHoldMs = 300;
    // ...and has to start over after the finger rests this long (movement below
    // GuardRestMove per report counts as resting).
    public const double GuardRestMs = 250;
    public const double GuardRestMove = 2;

    private readonly IInputSink _out;
    private readonly object _lock = new();
    private Settings _s;

    // Per contact session (first finger down .. last finger up)
    private bool _inSession;
    private double _sessionStart;
    private int _maxFingers;
    private bool _clickedInSession, _swipeFired, _scrolledInSession;
    private double _mouseTravelInSession;
    private readonly Dictionary<int, (int X, int Y, double T)> _start = new();
    private readonly Dictionary<int, double> _maxTravel = new();
    private Dictionary<int, Touch> _prev = new();
    private int _axis;                 // 0 undecided, 1 vertical, 2 horizontal
    private double _lockX, _lockY;

    // Scrolling
    private double _accV, _accH;       // fractional wheel accumulators
    private double _velV, _velH;       // wheel units per ms
    private double _lastScrollT = double.NegativeInfinity;
    private bool _momentum;
    private double _lastTick;
    private double _momentumMove;

    // Click guard
    private bool _scrollArmed;
    private double _guardTravel;
    private double _lastFingerMotionT = double.NegativeInfinity;
    private double _releaseT = double.NegativeInfinity;
    private bool _buttonDown;

    private double _lastMoveT = double.NegativeInfinity;
    private double _moveRemX, _moveRemY;   // sub-pixel remainder of scaled cursor movement

    // Buttons (only used when HandlesButtons)
    private bool _hwLeft, _hwRight;
    private MouseButton? _leftAs, _rightAs;

    private Touch[] _current = Array.Empty<Touch>();

    public GestureEngine(IInputSink output, Settings settings)
    {
        _out = output;
        _s = settings.Clone();
    }

    /// <summary>
    /// True when the app must generate clicks itself, so the driver has to
    /// hide the hardware buttons from Windows.
    /// </summary>
    public bool HandlesButtons
    {
        get { lock (_lock) return _s.MiddleClick || _s.AppMovesCursor; }
    }

    /// <summary>Snapshot of the touches in the latest report (for the live view).</summary>
    public Touch[] CurrentTouches
    {
        get { lock (_lock) return _current; }
    }

    public void UpdateSettings(Settings settings)
    {
        lock (_lock)
        {
            bool wasHandling = _s.MiddleClick || _s.AppMovesCursor;
            _s = settings.Clone();
            if (wasHandling && !(_s.MiddleClick || _s.AppMovesCursor)) ReleaseInjectedButtons();
        }
    }

    private void MoveCursor(int dx, int dy)
    {
        double k = Math.Clamp(_s.PointerSpeed, 0.1, 2);
        _moveRemX += dx * k;
        _moveRemY += dy * k;
        int ix = (int)Math.Truncate(_moveRemX), iy = (int)Math.Truncate(_moveRemY);
        _moveRemX -= ix;
        _moveRemY -= iy;
        if (ix != 0 || iy != 0) _out.Move(ix, iy);
    }

    /// <param name="gestures">False while paused: only the pointer and plain clicks are handled.</param>
    public void Process(MouseReport r, double t, bool gestures = true)
    {
        lock (_lock)
        {
            // Touch reports carry the movement once multi-touch is on; Windows
            // never sees them as mouse input, so move the cursor here.
            if (_s.AppMovesCursor && r.HasTouchData && (r.Dx != 0 || r.Dy != 0))
                MoveCursor(r.Dx, r.Dy);

            double move = Math.Abs(r.Dx) + Math.Abs(r.Dy);
            if (move > 2) _lastMoveT = t;
            if (_inSession) _mouseTravelInSession += move;
            if (_momentum && (_momentumMove += move) > MomentumCancelMove) StopMomentum();

            bool down = r.Left || r.Right;
            if (down)
            {
                _clickedInSession = true;
                _momentum = false;
                DisarmScroll();
            }
            else if (_buttonDown)
            {
                _releaseT = t;
            }
            _buttonDown = down;

            if (_s.MiddleClick || _s.AppMovesCursor)
            {
                Edge(ref _hwLeft, r.Left, MouseButton.Left, ref _leftAs, r.Touches);
                Edge(ref _hwRight, r.Right, MouseButton.Right, ref _rightAs, r.Touches);
            }
            else
            {
                _hwLeft = r.Left;
                _hwRight = r.Right;
            }

            if (!r.HasTouchData) return;
            _current = r.Touches.ToArray();
            if (!gestures) return;
            ProcessTouches(r, t);
        }
    }

    /// <summary>Call regularly (every ~8-16 ms) to run momentum scrolling.</summary>
    public void Tick(double t)
    {
        lock (_lock)
        {
            if (!_momentum) return;
            double dt = Math.Max(0, t - _lastTick);
            _lastTick = t;
            EmitScroll(_velV * dt, _velH * dt);
            double decay = Math.Exp(-dt / MomentumDecayMs);
            _velV *= decay;
            _velH *= decay;
            if (Math.Abs(_velV) < MomentumStopVelocity && Math.Abs(_velH) < MomentumStopVelocity)
                StopMomentum();
        }
    }

    private void StopMomentum()
    {
        _momentum = false;
        _velV = _velH = 0;
        _accV = _accH = 0;
    }

    public bool IsMomentumActive
    {
        get { lock (_lock) return _momentum; }
    }

    // ------------------------------------------------------------------

    private void ProcessTouches(MouseReport r, double t)
    {
        var active = new Dictionary<int, Touch>();
        foreach (var touch in r.Touches)
            if (touch.IsActive) active[touch.Id] = touch;

        if (active.Count == 0)
        {
            if (_inSession) EndSession(t);
            _prev = active;
            return;
        }

        if (!_inSession) BeginSession(t);

        foreach (var a in active.Values)
        {
            if (!_start.TryGetValue(a.Id, out var st))
            {
                st = (a.X, a.Y, t);
                _start[a.Id] = st;
            }
            double travel = Math.Sqrt(Sq(a.X - st.X) + Sq(a.Y - st.Y));
            _maxTravel[a.Id] = Math.Max(_maxTravel.GetValueOrDefault(a.Id), travel);
        }
        _maxFingers = Math.Max(_maxFingers, active.Count);

        // Movement only counts while the same fingers stay down; when one is
        // added or lifted the centroid jumps, so skip that frame.
        bool sameSet = _prev.Count == active.Count && active.Keys.All(_prev.ContainsKey);
        double cdx = 0, cdy = 0;
        if (sameSet)
        {
            foreach (var a in active.Values)
            {
                cdx += a.X - _prev[a.Id].X;
                cdy += a.Y - _prev[a.Id].Y;
            }
            cdx /= active.Count;
            cdy /= active.Count;
        }
        _prev = active;
        if (!sameSet) return;

        bool buttonHeld = r.Left || r.Right;
        if (buttonHeld) return;  // click-drag must not scroll

        if (!_swipeFired) TrySwipe(active, t);
        if (_swipeFired) return;

        if (!_s.ScrollEnabled || !FingerCountAllowed(active.Count)) return;
        if (_s.NoScrollWhileMoving && t - _lastMoveT < 150) return;
        if (!PassClickGuard(cdx, cdy, t)) return;
        Scroll(cdx, cdy, t);
    }

    /// <summary>
    /// Keeps the small finger roll of a click from scrolling: scrolling starts only
    /// after the finger has really travelled, not right after a click, and starts
    /// over when the finger rests (it may be about to click).
    /// </summary>
    private bool PassClickGuard(double dx, double dy, double t)
    {
        double guard = Math.Clamp(_s.ClickScrollGuard, 0, 1);
        if (guard == 0) return true;

        double m = Math.Abs(dy) + (_s.NoHorizontalScroll ? 0 : Math.Abs(dx));
        if (_scrollArmed && t - _lastFingerMotionT > GuardRestMs) DisarmScroll();
        if (m >= GuardRestMove) _lastFingerMotionT = t;
        if (_scrollArmed) return true;

        if (t - _releaseT < guard * GuardMaxReleaseHoldMs) return false;
        _guardTravel += m;
        if (_guardTravel < guard * GuardMaxStartTravel) return false;
        _scrollArmed = true;
        return true;
    }

    private void DisarmScroll()
    {
        _scrollArmed = false;
        _guardTravel = 0;
        _accV = _accH = 0;
    }

    private void BeginSession(double t)
    {
        _inSession = true;
        _sessionStart = t;
        _maxFingers = 0;
        _clickedInSession = _swipeFired = _scrolledInSession = false;
        _mouseTravelInSession = 0;
        _start.Clear();
        _maxTravel.Clear();
        _axis = 0;
        _lockX = _lockY = 0;
        _scrollArmed = false;
        _guardTravel = 0;
        _accV = _accH = 0;
        _velV = _velH = 0;
        _momentum = false;
    }

    private void EndSession(double t)
    {
        _inSession = false;

        bool isTap = !_clickedInSession && !_swipeFired
                     && t - _sessionStart <= TapMaxDurationMs
                     && _mouseTravelInSession <= TapMaxMouseMove
                     && _maxTravel.Values.All(v => v <= TapMaxTravel);
        if (isTap)
        {
            var action = _maxFingers switch
            {
                1 => _s.OneFingerTap,
                2 => _s.TwoFingerTap,
                3 => _s.ThreeFingerTap,
                _ => TapAction.None,
            };
            MouseButton? b = action switch
            {
                TapAction.Primary => MouseButton.Left,
                TapAction.Secondary => MouseButton.Right,
                TapAction.Middle => MouseButton.Middle,
                _ => null,
            };
            if (b is { } button)
            {
                _out.Button(button, true);
                _out.Button(button, false);
            }
        }

        if (_scrolledInSession && _s.Momentum && t - _lastScrollT < 60
            && (Math.Abs(_velV) >= MomentumMinVelocity || Math.Abs(_velH) >= MomentumMinVelocity))
        {
            _momentum = true;
            _momentumMove = 0;
            _lastTick = t;
        }
    }

    private bool FingerCountAllowed(int n) => _s.ScrollFingers switch
    {
        ScrollFingers.One => n == 1,
        ScrollFingers.Two => n == 2,
        _ => n is 1 or 2,
    };

    private void TrySwipe(Dictionary<int, Touch> active, double t)
    {
        int n = active.Count;
        bool one = n == 1 && _s.OneFingerSwipeBackForward;
        bool two = n == 2 && (_s.TwoFingerSwipeDesktops || _s.TwoFingerVerticalSwipe);
        if (!one && !two) return;

        double sx = 0, sy = 0, oldest = t;
        foreach (var a in active.Values)
        {
            var st = _start[a.Id];
            sx += a.X - st.X;
            sy += a.Y - st.Y;
            oldest = Math.Min(oldest, st.T);
        }
        sx /= n;
        sy /= n;
        if (t - oldest > SwipeWindowMs) return;

        double sens = Math.Clamp(n == 1 ? _s.OneFingerSwipeSensitivity : _s.TwoFingerSwipeSensitivity, 0, 1);
        double threshold = 1000 - 650 * sens;   // 1000 (hard) .. 350 (easy) sensor units

        if (Math.Abs(sx) >= threshold && Math.Abs(sx) > 2 * Math.Abs(sy))
        {
            // Like macOS: swiping to the right goes back / to the previous desktop.
            bool towardRight = sx > 0;
            if (n == 1)
            {
                if (_s.SwapOneFingerSwipe) towardRight = !towardRight;
                _out.KeyCombo(towardRight ? Vk.BrowserBack : Vk.BrowserForward);
            }
            else if (_s.TwoFingerSwipeDesktops)
            {
                if (_s.SwapTwoFingerSwipe) towardRight = !towardRight;
                _out.KeyCombo(Vk.LWin, Vk.Control, towardRight ? Vk.Left : Vk.Right);
            }
            else return;
            FireSwipe();
        }
        else if (n == 2 && _s.TwoFingerVerticalSwipe
                 && Math.Abs(sy) >= threshold && Math.Abs(sy) > 2 * Math.Abs(sx))
        {
            // Y grows toward the user: negative = swipe up / away.
            if (sy < 0) _out.KeyCombo(Vk.LWin, Vk.Tab);
            else _out.KeyCombo(Vk.LWin, Vk.D);
            FireSwipe();
        }
    }

    private void FireSwipe()
    {
        _swipeFired = true;
        _momentum = false;
        _accV = _accH = 0;
        _velV = _velH = 0;
    }

    private void Scroll(double dx, double dy, double t)
    {
        bool allowH = !_s.NoHorizontalScroll;
        if (!allowH) dx = 0;

        if (allowH && _s.AxisLock)
        {
            if (_axis == 0)
            {
                _lockX += Math.Abs(dx);
                _lockY += Math.Abs(dy);
                if (_lockX + _lockY < AxisLockDistance) return;
                _axis = _lockY >= _lockX ? 1 : 2;
            }
            if (_axis == 1) dx = 0; else dy = 0;
        }

        double speed = Math.Abs(dx) + Math.Abs(dy);
        if (speed == 0) return;
        double gain = BaseScrollGain * Math.Clamp(_s.ScrollSpeed, 0.1, 10)
                      * (1 + Math.Clamp(_s.ScrollAcceleration, 0, 1) * Math.Min(speed / 40.0, 3));

        // Wheel-like by default: finger toward the front (dy < 0) scrolls up.
        double v = -dy * gain;
        if (_s.InvertVertical) v = -v;
        double h = dx * gain;
        if (_s.InvertHorizontal) h = -h;

        EmitScroll(v, h);

        double dt = t - _lastScrollT;
        if (dt > 100 || dt <= 0)
        {
            _velV = _velH = 0;
            dt = Math.Max(dt, 1);
            if (dt > 100) dt = 11; // first frame of a gesture: assume ~90 Hz
        }
        _velV = 0.6 * _velV + 0.4 * (v / dt);
        _velH = 0.6 * _velH + 0.4 * (h / dt);
        _lastScrollT = t;
        _scrolledInSession = true;
    }

    private void EmitScroll(double v, double h)
    {
        int step = _s.SmoothScrolling ? 1 : 120;
        _accV += v;
        _accH += h;
        int outV = (int)(_accV / step) * step;
        int outH = (int)(_accH / step) * step;
        _accV -= outV;
        _accH -= outH;
        if (outV != 0) _out.Wheel(outV);
        if (outH != 0) _out.HWheel(outH);
    }

    private void Edge(ref bool state, bool now, MouseButton hw, ref MouseButton? pressedAs, IReadOnlyList<Touch> touches)
    {
        if (now == state) return;
        state = now;
        if (now)
        {
            pressedAs = _s.MiddleClick && IsMiddleTouch(touches) ? MouseButton.Middle : hw;
            _out.Button(pressedAs.Value, true);
        }
        else if (pressedAs is { } b)
        {
            _out.Button(b, false);
            pressedAs = null;
        }
    }

    private bool IsMiddleTouch(IReadOnlyList<Touch> touches)
    {
        Touch? pressing = null;
        foreach (var t in touches)
            if (t.IsActive && (pressing is null || t.Major > pressing.Value.Major))
                pressing = t;
        if (pressing is null) return false;

        double center = (ReportParser.MinX + ReportParser.MaxX) / 2.0;
        double halfZone = Math.Clamp(_s.MiddleZoneWidth, 0.05, 1) * (ReportParser.MaxX - ReportParser.MinX) / 2;
        return Math.Abs(pressing.Value.X - center) <= halfZone;
    }

    private void ReleaseInjectedButtons()
    {
        if (_leftAs is { } l) _out.Button(l, false);
        if (_rightAs is { } r) _out.Button(r, false);
        _leftAs = _rightAs = null;
    }

    private static double Sq(double v) => v * v;
}
