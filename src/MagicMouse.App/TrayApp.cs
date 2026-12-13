using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using MagicMouse.Core;

namespace MagicMouse.App;

public sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly DeviceService _service;
    private readonly ToolStripMenuItem _pauseItem;
    private Settings _settings;
    private SettingsForm? _form;

    public TrayApp()
    {
        _settings = SettingsStore.Load();
        _service = new DeviceService(_settings);

        _pauseItem = new ToolStripMenuItem("Pause gestures", null, (_, _) => _service.Paused = !_service.Paused);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => _pauseItem.Checked = _service.Paused;

        _icon = new NotifyIcon
        {
            Icon = CreateIcon(),
            Text = "Magic Mouse",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowSettings(); };

        var sync = SynchronizationContext.Current;
        _service.Changed += () => sync?.Post(_ => UpdateTooltip(), null);
        UpdateTooltip();
    }

    private void UpdateTooltip()
    {
        var text = "Magic Mouse: " + Describe(_service);
        _icon.Text = text.Length > 127 ? text[..127] : text;
    }

    public static string Describe(DeviceService s) => s.State switch
    {
        ServiceState.NoDriver => "driver not installed or no Magic Mouse paired",
        ServiceState.DriverBusy => "driver in use by another program",
        ServiceState.VersionMismatch => "driver and app don't match (" + s.LastError + "): run install.ps1 from the same download",
        ServiceState.Disconnected when s.Info.HasInterrupt => "mouse connected, but its control channel is unknown: switch the mouse off and on",
        ServiceState.Disconnected => "mouse not connected (switch it on, or off and on)",
        ServiceState.Enabling => "enabling multi-touch…",
        ServiceState.EnableFailed => "could not enable multi-touch: " + s.LastError,
        ServiceState.NoTouchData => "connected, but the mouse sends no touch data (multi-touch not enabled)",
        ServiceState.Active when s.Paused => "paused",
        ServiceState.Active when s.TouchReports == 0 => "connected, waiting for touch data (touch the mouse)",
        ServiceState.Active => "active",
        _ => s.State.ToString(),
    };

    private void ShowSettings()
    {
        if (_form is { IsDisposed: false })
        {
            _form.Activate();
            return;
        }
        _form = new SettingsForm(_service, _settings, s =>
        {
            _settings = s;
            _service.UpdateSettings(s);
            try { SettingsStore.Save(s); }
            catch (Exception e) { _icon.ShowBalloonTip(3000, "Magic Mouse", "Could not save settings: " + e.Message, ToolTipIcon.Warning); }
        });
        _form.Show();
    }

    protected override void ExitThreadCore()
    {
        _form?.Close();
        _icon.Visible = false;
        _icon.Dispose();
        _service.Dispose();
        base.ExitThreadCore();
    }

    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint h);

    /// <summary>A small drawn mouse, so the app needs no image files.</summary>
    public static Icon CreateIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = new GraphicsPath();
            var r = new RectangleF(8, 2, 16, 28);
            path.AddArc(r.X, r.Y, 16, 16, 180, 180);
            path.AddLine(r.Right, r.Y + 8, r.Right, r.Bottom - 8);
            path.AddArc(r.X, r.Bottom - 16, 16, 16, 0, 180);
            path.CloseFigure();
            using var fill = new LinearGradientBrush(r, Color.White, Color.LightGray, 90f);
            g.FillPath(fill, path);
            using var pen = new Pen(Color.DimGray, 2f);
            g.DrawPath(pen, path);
            g.DrawLine(pen, 16, 4, 16, 12);
        }
        nint h = bmp.GetHicon();
        using var tmp = Icon.FromHandle(h);
        var icon = (Icon)tmp.Clone();
        DestroyIcon(h);
        return icon;
    }
}
