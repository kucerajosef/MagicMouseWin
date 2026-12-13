using MagicMouse.Core;

namespace MagicMouse.App;

public sealed class SettingsForm : Form
{
    private readonly DeviceService _service;
    private Settings _settings;
    private readonly Action<Settings> _onChanged;
    private readonly List<Action> _refreshers = new();
    private bool _loading;

    private readonly Label _nameLabel = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!.FontFamily, 10f, FontStyle.Bold) };
    private readonly Label _statusLabel = new() { AutoSize = true, MaximumSize = new Size(230, 0) };
    private readonly Label _batteryLabel = new() { AutoSize = true };
    private readonly Label _diagLabel = new() { AutoSize = true, MaximumSize = new Size(230, 0), ForeColor = SystemColors.GrayText };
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
        copy.Click += (_, _) =>
        {
            Clipboard.SetText(_service.Diagnostics());
            copy.Text = "Copied!";
        };

        return Group("Device", _nameLabel, _statusLabel, _touchView, live, _batteryLabel, _battery, pause, reEnable, copy, _diagLabel);
    }

    private Control ScrollGroup() => Group("Scrolling",
        Check("Scrolling", s => s.ScrollEnabled, (s, v) => s.ScrollEnabled = v),
        Check("No horizontal scrolling", s => s.NoHorizontalScroll, (s, v) => s.NoHorizontalScroll = v, 1, s => s.ScrollEnabled),
        Check("Inverse vertical direction", s => s.InvertVertical, (s, v) => s.InvertVertical = v, 1, s => s.ScrollEnabled),
        Check("Inverse horizontal direction", s => s.InvertHorizontal, (s, v) => s.InvertHorizontal = v, 1, s => s.ScrollEnabled && !s.NoHorizontalScroll),
        Check("Scroll only vertically or horizontally", s => s.AxisLock, (s, v) => s.AxisLock = v, 1, s => s.ScrollEnabled && !s.NoHorizontalScroll),
        Check("No scrolling while the mouse moves", s => s.NoScrollWhileMoving, (s, v) => s.NoScrollWhileMoving = v, 1, s => s.ScrollEnabled),
        Check("Smooth scrolling", s => s.SmoothScrolling, (s, v) => s.SmoothScrolling = v, 1, s => s.ScrollEnabled),
        Check("Momentum (keep gliding after lift)", s => s.Momentum, (s, v) => s.Momentum = v, 1, s => s.ScrollEnabled),
        Slider("Speed", s => s.ScrollSpeed, (s, v) => s.ScrollSpeed = v, 0.25, 4, log: true, enabled: s => s.ScrollEnabled),
        Slider("Acceleration", s => s.ScrollAcceleration, (s, v) => s.ScrollAcceleration = v, 0, 1, enabled: s => s.ScrollEnabled),
        Combo("Fingers", s => s.ScrollFingers, (s, v) => s.ScrollFingers = v,
            new[] { ("Scroll with 1 or 2 fingers", ScrollFingers.OneOrTwo), ("Scroll with 1 finger", ScrollFingers.One), ("Scroll with 2 fingers", ScrollFingers.Two) },
            s => s.ScrollEnabled));

    private Control ClickGroup() => Group("Clicks",
        Check("Move cursor from the app (turn off only if the driver moves it)", s => s.AppMovesCursor, (s, v) => s.AppMovesCursor = v),
        Slider("Cursor speed", s => s.PointerSpeed, (s, v) => s.PointerSpeed = v, 0.1, 2, log: true, enabled: s => s.AppMovesCursor),
        Check("Middle click (click in the middle)", s => s.MiddleClick, (s, v) => s.MiddleClick = v),
        Slider("Zone width", s => s.MiddleZoneWidth, (s, v) => s.MiddleZoneWidth = v, 0.1, 0.6, enabled: s => s.MiddleClick));

    private static readonly (string, TapAction)[] TapActions =
    {
        ("Off", TapAction.None), ("Primary click", TapAction.Primary),
        ("Secondary click", TapAction.Secondary), ("Middle click", TapAction.Middle),
    };

    private Control TapGroup() => Group("Tap to click",
        Combo("1 finger tap", s => s.OneFingerTap, (s, v) => s.OneFingerTap = v, TapActions),
        Combo("2 finger tap", s => s.TwoFingerTap, (s, v) => s.TwoFingerTap = v, TapActions),
        Combo("3 finger tap", s => s.ThreeFingerTap, (s, v) => s.ThreeFingerTap = v, TapActions));

    private Control GestureGroup() => Group("Gestures",
        Check("1 finger fast swipe: Back / Forward", s => s.OneFingerSwipeBackForward, (s, v) => s.OneFingerSwipeBackForward = v),
        Check("Swap direction", s => s.SwapOneFingerSwipe, (s, v) => s.SwapOneFingerSwipe = v, 1, s => s.OneFingerSwipeBackForward),
        Slider("Sensitivity", s => s.OneFingerSwipeSensitivity, (s, v) => s.OneFingerSwipeSensitivity = v, 0, 1, enabled: s => s.OneFingerSwipeBackForward),
        Check("2 finger fast swipe: switch desktops", s => s.TwoFingerSwipeDesktops, (s, v) => s.TwoFingerSwipeDesktops = v),
        Check("Swap direction", s => s.SwapTwoFingerSwipe, (s, v) => s.SwapTwoFingerSwipe = v, 1, s => s.TwoFingerSwipeDesktops),
        Check("2 finger fast swipe up/down: Task View / Desktop", s => s.TwoFingerVerticalSwipe, (s, v) => s.TwoFingerVerticalSwipe = v),
        Slider("Sensitivity", s => s.TwoFingerSwipeSensitivity, (s, v) => s.TwoFingerSwipeSensitivity = v, 0, 1,
            enabled: s => s.TwoFingerSwipeDesktops || s.TwoFingerVerticalSwipe));

    private Control AppGroup()
    {
        var reset = new Button { Text = "Restore defaults", AutoSize = true };
        reset.Click += (_, _) =>
        {
            bool autostart = _settings.StartWithWindows;
            _settings = new Settings { StartWithWindows = autostart };
            Commit();
            Reload();
        };
        var folder = new LinkLabel { Text = "Open settings folder", AutoSize = true };
        folder.LinkClicked += (_, _) =>
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            System.Diagnostics.Process.Start("explorer.exe", SettingsStore.Folder);
        };
        return Group("App",
            Check("Start with Windows", s => s.StartWithWindows, (s, v) => s.StartWithWindows = v),
            new Label
            {
                AutoSize = true, MaximumSize = new Size(300, 0), ForeColor = SystemColors.GrayText,
                Text = "Left-handed mode and pointer speed: Windows Settings > Bluetooth & devices > Mouse.",
            },
            reset, folder);
    }

    // ------------------------------------------------------------------ helpers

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
