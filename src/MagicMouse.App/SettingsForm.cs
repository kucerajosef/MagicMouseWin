using MagicMouse.Core;

namespace MagicMouse.App;

public sealed class SettingsForm : Form
{
    private readonly DeviceService _service;
    private Settings _settings;
    private readonly Action<Settings> _onChanged;
    private readonly List<Action> _refreshers = new();
    private bool _loading;
    private readonly ToolTip _tips = new() { AutoPopDelay = 30000, InitialDelay = 400, ReshowDelay = 100 };

    private readonly Label _nameLabel = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!.FontFamily, 10f, FontStyle.Bold) };
    private readonly Label _statusLabel = new() { AutoSize = true, MaximumSize = new Size(230, 0) };
    private readonly Label _batteryLabel = new() { AutoSize = true };
    // Technical numbers: hidden until "Show details", always included in "Copy diagnostics".
    private readonly Label _diagLabel = new() { AutoSize = true, MaximumSize = new Size(280, 0), ForeColor = SystemColors.GrayText, Visible = false };
    private readonly ProgressBar _battery = new() { Width = 220, Height = 14, Maximum = 100 };
    private readonly TouchView _touchView = new() { Width = 220, Height = 260, BackColor = SystemColors.Window };
    private readonly System.Windows.Forms.Timer _statusTimer = new() { Interval = 1000 };
    private DateTime _lastBatteryQuery = DateTime.MinValue;

    public SettingsForm(DeviceService service, Settings settings, Action<Settings> onChanged)
    {
        _service = service;
        _settings = settings.Clone();
        _onChanged = onChanged;

        Text = "Magic Mouse for Windows";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterScreen;
        Font = SystemFonts.MessageBoxFont!;
        Icon = TrayApp.CreateIcon();
        Padding = new Padding(8);

        var grid = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill };
        grid.Controls.Add(Column(DeviceGroup()), 0, 0);
        grid.Controls.Add(Column(ScrollGroup(), ClickGroup(), TapGroup()), 1, 0);
        grid.Controls.Add(Column(GestureGroup(), AppGroup()), 2, 0);
        Controls.Add(grid);

        _touchView.Source = () => _service.Engine.CurrentTouches;
        _statusTimer.Tick += (_, _) => UpdateStatus();
        _statusTimer.Start();
        _service.Changed += OnServiceChanged;

        Reload();
        UpdateStatus();
    }

    // ------------------------------------------------------------------ groups

    private Control DeviceGroup()
    {
        var live = new CheckBox { Text = "Live touches", AutoSize = true };
        live.CheckedChanged += (_, _) => _touchView.Live = live.Checked;

        var pause = new CheckBox { Text = "Pause gestures", AutoSize = true, Checked = _service.Paused };
        pause.CheckedChanged += (_, _) => _service.Paused = pause.Checked;

        var reEnable = new Button { Text = "Re-enable multi-touch", AutoSize = true };
        reEnable.Click += (_, _) => _service.ReEnable();

        var copy = new Button { Text = "Copy diagnostics", AutoSize = true };
        copy.Click += async (_, _) =>
        {
            Clipboard.SetText(BugReport());
            copy.Text = "Copied! Paste it into your report";
            await Task.Delay(2500);
            if (!copy.IsDisposed) copy.Text = "Copy diagnostics";
        };

        var details = new LinkLabel { Text = "Show details", AutoSize = true };
        details.LinkClicked += (_, _) =>
        {
            _diagLabel.Visible = !_diagLabel.Visible;
            details.Text = _diagLabel.Visible ? "Hide details" : "Show details";
        };

        Tip(_touchView, "Picture of the mouse surface. With \"Live touches\" on, each finger shows as a blue oval\n(grey = palm or edge contact, ignored). The shaded strip is the middle-click zone.");
        Tip(live, "Show your fingers on the picture above in real time. Only for checking; it changes nothing.");
        Tip(pause, "Temporarily stop scrolling, swipes and taps. The cursor and normal clicks keep working.");
        Tip(reEnable, "Send the \"turn on multi-touch\" command to the mouse again.\nUse it if scrolling stops working, e.g. after the mouse went to sleep.");
        Tip(copy, "Copy technical details to the clipboard, to paste into a bug report:\nthe app and driver status, your Windows version and your settings. No personal data.");
        Tip(details, "Show the technical numbers behind the status (for troubleshooting).");
        return Group("Device", _nameLabel, _statusLabel, _touchView, live, _batteryLabel, _battery, pause, reEnable, copy, details, _diagLabel);
    }

    private Control ScrollGroup() => Group("Scrolling",
        Tip(Check("Scrolling", s => s.ScrollEnabled, (s, v) => s.ScrollEnabled = v), "Scroll by sliding a finger on the top of the mouse."),
        Tip(Check("No horizontal scrolling", s => s.NoHorizontalScroll, (s, v) => s.NoHorizontalScroll = v, 1, s => s.ScrollEnabled), "Only scroll up and down. Sideways finger movement is ignored."),
        Tip(Check("Inverse vertical direction", s => s.InvertVertical, (s, v) => s.InvertVertical = v, 1, s => s.ScrollEnabled), "Off: finger toward the front scrolls up, like a mouse wheel.\nOn: the page follows your finger, like a touchscreen (\"natural\" scrolling)."),
        Tip(Check("Inverse horizontal direction", s => s.InvertHorizontal, (s, v) => s.InvertHorizontal = v, 1, s => s.ScrollEnabled && !s.NoHorizontalScroll), "Swap the direction of sideways scrolling."),
        Tip(Check("Scroll only vertically or horizontally", s => s.AxisLock, (s, v) => s.AxisLock = v, 1, s => s.ScrollEnabled && !s.NoHorizontalScroll), "Lock each scroll to the first direction you move in,\nso a slightly diagonal swipe does not also scroll sideways."),
        Tip(Check("No scrolling while the mouse moves", s => s.NoScrollWhileMoving, (s, v) => s.NoScrollWhileMoving = v, 1, s => s.ScrollEnabled), "Ignore finger movement while you are moving the mouse itself.\nHelps if pages scroll by accident when you move the cursor."),
        Tip(Check("Smooth scrolling", s => s.SmoothScrolling, (s, v) => s.SmoothScrolling = v, 1, s => s.ScrollEnabled), "On: scroll in small, smooth steps (apps that support it scroll pixel by pixel).\nOff: scroll in whole wheel notches, like a classic mouse wheel."),
        Tip(Check("Momentum (keep gliding after lift)", s => s.Momentum, (s, v) => s.Momentum = v, 1, s => s.ScrollEnabled), "After a quick flick, keep scrolling for a moment and slow down, like on a phone.\nMoving the mouse or touching it again stops the glide."),
        Tip(Slider("Speed", s => s.ScrollSpeed, (s, v) => s.ScrollSpeed = v, 0.25, 4, log: true, enabled: s => s.ScrollEnabled), "How far a page scrolls for a given finger movement. Left = slower, right = faster."),
        Tip(Slider("Acceleration", s => s.ScrollAcceleration, (s, v) => s.ScrollAcceleration = v, 0, 1, enabled: s => s.ScrollEnabled), "How much faster scrolling gets when you move the finger quickly.\nLeft = always the same speed; right = fast flicks scroll much further."),
        Tip(Slider("Click guard", s => s.ClickScrollGuard, (s, v) => s.ClickScrollGuard = v, 0, 1, enabled: s => s.ScrollEnabled), "Stops pages from scrolling a little when you click: your finger rolls slightly as you press the mouse.\nScrolling starts only after the finger has really moved, not right after a click, and starts over when the finger rests.\nLeft = off (scrolling starts immediately); right = more protection, but scrolling needs a slightly longer movement to start."),
        Tip(Combo("Fingers", s => s.ScrollFingers, (s, v) => s.ScrollFingers = v,
            new[] { ("Scroll with 1 or 2 fingers", ScrollFingers.OneOrTwo), ("Scroll with 1 finger", ScrollFingers.One), ("Scroll with 2 fingers", ScrollFingers.Two) },
            s => s.ScrollEnabled), "How many fingers scroll. \"1 finger\" avoids accidental scrolling when two fingers rest on the mouse;\n\"2 fingers\" avoids it when one finger rests there."));

    private Control ClickGroup() => Group("Clicks",
        Tip(Check("Move cursor from the app (turn off only if the driver moves it)", s => s.AppMovesCursor, (s, v) => s.AppMovesCursor = v), "Needed while multi-touch is on: the mouse then sends its movement in a format Windows\ndoes not understand, so the app moves the cursor. Leave this on."),
        Tip(Slider("Cursor speed", s => s.PointerSpeed, (s, v) => s.PointerSpeed = v, 0.1, 2, log: true, enabled: s => s.AppMovesCursor), "How fast the cursor moves. Left = slower, right = faster.\nWindows' own pointer speed and \"Enhance pointer precision\" also apply on top of this."),
        Tip(Check("Middle click (click in the middle)", s => s.MiddleClick, (s, v) => s.MiddleClick = v), "Pressing with your finger in the middle of the mouse gives a middle click\n(open a link in a new tab, close a tab, ...). The zone is shaded on the picture."),
        Tip(Slider("Zone width", s => s.MiddleZoneWidth, (s, v) => s.MiddleZoneWidth = v, 0.1, 0.6, enabled: s => s.MiddleClick), "Width of the middle-click zone. Left = narrow strip, right = wide."));

    private static readonly (string, TapAction)[] TapActions =
    {
        ("Off", TapAction.None), ("Primary click", TapAction.Primary),
        ("Secondary click", TapAction.Secondary), ("Middle click", TapAction.Middle),
    };

    private Control TapGroup() => Group("Tap to click",
        Tip(Combo("1 finger tap", s => s.OneFingerTap, (s, v) => s.OneFingerTap = v, TapActions), "What a light tap with one finger does (touching without pressing the button).\nOff is safest: just resting a finger can count as a tap."),
        Tip(Combo("2 finger tap", s => s.TwoFingerTap, (s, v) => s.TwoFingerTap = v, TapActions), "What a light tap with two fingers at once does."),
        Tip(Combo("3 finger tap", s => s.ThreeFingerTap, (s, v) => s.ThreeFingerTap = v, TapActions), "What a light tap with three fingers at once does."));

    private Control GestureGroup() => Group("Gestures",
        Tip(Check("1 finger fast swipe: Back / Forward", s => s.OneFingerSwipeBackForward, (s, v) => s.OneFingerSwipeBackForward = v), "A quick sideways flick with one finger goes Back or Forward in the browser and Explorer."),
        Tip(Check("Swap direction", s => s.SwapOneFingerSwipe, (s, v) => s.SwapOneFingerSwipe = v, 1, s => s.OneFingerSwipeBackForward), "Reverse which flick direction does what."),
        Tip(Slider("Sensitivity", s => s.OneFingerSwipeSensitivity, (s, v) => s.OneFingerSwipeSensitivity = v, 0, 1, enabled: s => s.OneFingerSwipeBackForward), "How easily the flick triggers. Right = a shorter flick is enough (but it also triggers by accident more often)."),
        Tip(Check("2 finger fast swipe: switch desktops", s => s.TwoFingerSwipeDesktops, (s, v) => s.TwoFingerSwipeDesktops = v), "A quick sideways flick with two fingers switches between Windows virtual desktops."),
        Tip(Check("Swap direction", s => s.SwapTwoFingerSwipe, (s, v) => s.SwapTwoFingerSwipe = v, 1, s => s.TwoFingerSwipeDesktops), "Reverse which flick direction does what."),
        Tip(Check("2 finger fast swipe up/down: Task View / Desktop", s => s.TwoFingerVerticalSwipe, (s, v) => s.TwoFingerVerticalSwipe = v), "A quick flick with two fingers: up (away from you) opens Task View, down shows the desktop."),
        Tip(Slider("Sensitivity", s => s.TwoFingerSwipeSensitivity, (s, v) => s.TwoFingerSwipeSensitivity = v, 0, 1,
            enabled: s => s.TwoFingerSwipeDesktops || s.TwoFingerVerticalSwipe), "How easily the flick triggers. Right = a shorter flick is enough (but it also triggers by accident more often)."));

    private Control AppGroup()
    {
        var reset = new Button { Text = "Restore defaults", AutoSize = true };
        Tip(reset, "Put every setting back to its default (except \"Start with Windows\").");
        reset.Click += (_, _) =>
        {
            bool autostart = _settings.StartWithWindows;
            _settings = new Settings { StartWithWindows = autostart };
            Commit();
            Reload();
        };
        var folder = new LinkLabel { Text = "Open settings folder", AutoSize = true };
        Tip(folder, "Open the folder with settings.json, where the app keeps your settings.");
        folder.LinkClicked += (_, _) =>
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            System.Diagnostics.Process.Start("explorer.exe", SettingsStore.Folder);
        };
        var support = new Button { Text = "Support on Ko-fi…", AutoSize = true };
        Tip(support, "Open Ko-fi in your browser to buy me a coffee. Support is optional.");
        support.Click += (_, _) => TrayApp.OpenKoFi();
        return Group("App",
            Tip(Check("Start with Windows", s => s.StartWithWindows, (s, v) => s.StartWithWindows = v), "Start the app automatically when you sign in. Without the app, scrolling and gestures do not work."),
            new Label
            {
                AutoSize = true, MaximumSize = new Size(300, 0), ForeColor = SystemColors.GrayText,
                Text = "Left-handed mode, pointer speed and \"Enhance pointer precision\": Windows Settings > Bluetooth & devices > Mouse. Hover over any option for an explanation.",
            },
            reset, folder, support);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Attach a tooltip to a control and everything in it (label and slider of a row).</summary>
    private T Tip<T>(T control, string text) where T : Control
    {
        _tips.SetToolTip(control, text);
        foreach (Control child in control.Controls) Tip(child, text);
        return control;
    }

    private static Control Column(params Control[] children)
    {
        var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(4) };
        col.Controls.AddRange(children);
        return col;
    }

    private static GroupBox Group(string title, params Control[] children)
    {
        var flow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false,
            Dock = DockStyle.Fill, Padding = new Padding(4),
        };
        flow.Controls.AddRange(children);
        var box = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(300, 0) };
        box.Controls.Add(flow);
        return box;
    }

    private CheckBox Check(string text, Func<Settings, bool> get, Action<Settings, bool> set,
        int indent = 0, Func<Settings, bool>? enabled = null)
    {
        var cb = new CheckBox { Text = text, AutoSize = true, Margin = new Padding(3 + indent * 18, 2, 3, 2) };
        cb.CheckedChanged += (_, _) => { if (!_loading) { set(_settings, cb.Checked); Commit(); } };
        _refreshers.Add(() =>
        {
            cb.Checked = get(_settings);
            cb.Enabled = enabled?.Invoke(_settings) ?? true;
        });
        return cb;
    }

    private Control Slider(string label, Func<Settings, double> get, Action<Settings, double> set,
        double min, double max, bool log = false, Func<Settings, bool>? enabled = null)
    {
        var bar = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 190, AutoSize = false, Height = 30 };
        var lbl = new Label { Text = label, AutoSize = false, Width = 90, TextAlign = ContentAlignment.MiddleLeft, Height = 30 };

        double ToValue(int pos) => log
            ? min * Math.Pow(max / min, pos / 100.0)
            : min + (max - min) * pos / 100.0;
        int ToPos(double v) => (int)Math.Round(Math.Clamp(log
            ? Math.Log(v / min) / Math.Log(max / min) * 100
            : (v - min) / (max - min) * 100, 0, 100));

        bar.ValueChanged += (_, _) => { if (!_loading) { set(_settings, ToValue(bar.Value)); Commit(); } };
        _refreshers.Add(() =>
        {
            bar.Value = ToPos(get(_settings));
            bar.Enabled = lbl.Enabled = enabled?.Invoke(_settings) ?? true;
        });

        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(18, 0, 0, 0) };
        row.Controls.Add(lbl);
        row.Controls.Add(bar);
        return row;
    }

    private Control Combo<T>(string label, Func<Settings, T> get, Action<Settings, T> set,
        (string Text, T Value)[] items, Func<Settings, bool>? enabled = null)
    {
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };
        foreach (var (text, _) in items) combo.Items.Add(text);
        var lbl = new Label { Text = label, AutoSize = false, Width = 90, TextAlign = ContentAlignment.MiddleLeft, Height = 26 };

        combo.SelectedIndexChanged += (_, _) =>
        {
            if (!_loading && combo.SelectedIndex >= 0) { set(_settings, items[combo.SelectedIndex].Value); Commit(); }
        };
        _refreshers.Add(() =>
        {
            var current = get(_settings);
            combo.SelectedIndex = Math.Max(0, Array.FindIndex(items, i => EqualityComparer<T>.Default.Equals(i.Value, current)));
            combo.Enabled = lbl.Enabled = enabled?.Invoke(_settings) ?? true;
        });

        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        row.Controls.Add(lbl);
        row.Controls.Add(combo);
        return row;
    }

    private void Commit()
    {
        _onChanged(_settings.Clone());
        Reload(); // refresh enabled states
    }

    private void Reload()
    {
        _loading = true;
        try
        {
            foreach (var r in _refreshers) r();
            _touchView.ShowMiddleZone = _settings.MiddleClick;
            _touchView.MiddleZoneWidth = _settings.MiddleZoneWidth;
        }
        finally
        {
            _loading = false;
        }
    }

    // ------------------------------------------------------------------ status

    /// <summary>What "Copy diagnostics" puts on the clipboard.</summary>
    private string BugReport() =>
        "MagicMouseWin diagnostics\r\n" +
        $"Status: {TrayApp.Describe(_service)}\r\n" +
        $"Windows: {System.Runtime.InteropServices.RuntimeInformation.OSDescription} " +
        $"({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}), {BootState.Summary}\r\n" +
        _service.Diagnostics() + "\r\n" +
        "Settings:\r\n" + _settings.ToJson() + "\r\n";

    private void OnServiceChanged()
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(UpdateStatus);
    }

    private void UpdateStatus()
    {
        _statusLabel.Text = TrayApp.Describe(_service);
        _diagLabel.Text = _service.Diagnostics();

        if (DateTime.UtcNow - _lastBatteryQuery > TimeSpan.FromSeconds(60))
        {
            _lastBatteryQuery = DateTime.UtcNow;
            Task.Run(HidInfo.Query).ContinueWith(t =>
            {
                if (IsDisposed || !IsHandleCreated || t.IsFaulted) return;
                var (name, battery) = t.Result;
                BeginInvoke(() =>
                {
                    _nameLabel.Text = name ?? "Magic Mouse";
                    _batteryLabel.Text = battery is { } b ? $"Battery: {b}%" : "Battery: unknown";
                    _battery.Value = battery ?? 0;
                    _battery.Visible = battery is not null;
                });
            });
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _service.Changed -= OnServiceChanged;
        _statusTimer.Dispose();
        base.OnFormClosed(e);
    }
}
