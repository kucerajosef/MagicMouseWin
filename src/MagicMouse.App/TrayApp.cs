using MagicMouse.Core;

namespace MagicMouse.App;

public sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly DeviceService _service;
    private readonly ToolStripMenuItem _pauseItem;
    private Settings _settings;
    private SettingsForm? _form;

    private const string KoFiUrl = "https://ko-fi.com/joku157600";
    private const string WebsiteUrl = "https://kucerajosef.github.io/MagicMouseWin/";

    public TrayApp()
    {
        _settings = SettingsStore.Load();
        _service = new DeviceService(_settings);

        _pauseItem = new ToolStripMenuItem("Pause gestures", null, (_, _) => _service.Paused = !_service.Paused);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Website and help…", null, (_, _) => OpenUrl(WebsiteUrl));
        menu.Items.Add("Support on Ko-fi…", null, (_, _) => OpenKoFi());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => _pauseItem.Checked = _service.Paused;

        _icon = new NotifyIcon
        {
            Icon = CreateIcon(SystemInformation.SmallIconSize),
            Text = "Magic Mouse",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowSettings(); };

        var sync = SynchronizationContext.Current;
        _service.Changed += () => sync?.Post(_ => UpdateTooltip(), null);
        UpdateTooltip();
    }

    private bool _restartHintShown, _blockedHintShown;

    private void UpdateTooltip()
    {
        var text = "Magic Mouse: " + Describe(_service);
        _icon.Text = text.Length > 127 ? text[..127] : text;

        if (_service.State == ServiceState.NoDriver && RestartPending && !_restartHintShown)
        {
            _restartHintShown = true;
            _icon.ShowBalloonTip(15000, "Restart to finish installing",
                "Restart Windows to finish installing the MagicMouseWin driver. Until then the Magic Mouse works as a normal mouse, without scrolling.",
                ToolTipIcon.Info);
        }
        else if (_service.State == ServiceState.NoDriver && !RestartPending
                 && BootState.DriverBlockedReason is { } reason && !_blockedHintShown)
        {
            _blockedHintShown = true;
            _icon.ShowBalloonTip(30000, reason + ": the driver can't start",
                BootState.SecureBootOn == true
                    ? "Windows only loads this preview driver in Test Mode, which Secure Boot doesn't allow. " +
                      "Turn Secure Boot off in the BIOS/UEFI again, or uninstall MagicMouseWin to use the Magic Mouse as a normal mouse."
                    : "Windows only loads this preview driver in Test Mode, and Windows started without it. " +
                      "Run MagicMouseWin Setup again (it turns Test Mode back on), or as administrator run " +
                      "\"bcdedit /set testsigning on\" and restart. If Memory integrity is on, turn it off first.",
                ToolTipIcon.Warning);
        }
    }

    /// <summary>
    /// Setup turned on Test Mode and installs the driver at the next restart
    /// (scripts/setup-driver.ps1). Only counts if the marker was written since Windows
    /// started: after the restart the boot task may still be busy removing it.
    /// </summary>
    private static bool RestartPending
    {
        get
        {
            var marker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "MagicMouseWin", "restart-pending");
            if (!File.Exists(marker)) return false;
            var bootedUtc = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
            return File.GetLastWriteTimeUtc(marker) > bootedUtc;
        }
    }

    public static string Describe(DeviceService s) => s.State switch
    {
        ServiceState.NoDriver when RestartPending => "restart Windows to finish installing the driver",
        ServiceState.NoDriver when BootState.DriverBlockedReason is { } reason =>
            reason + ", so Windows blocks the preview driver (see the README)",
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

    internal static void OpenKoFi() => OpenUrl(KoFiUrl);

    private static void OpenUrl(string url)
    {
        try
        {
            using var browser = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            MessageBox.Show($"Could not open your browser. You can visit {url} manually.",
                "MagicMouseWin", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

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

    /// <summary>
    /// The app icon (assets/MagicMouseWin.ico, embedded). Pass a size to get the closest
    /// image, e.g. SystemInformation.SmallIconSize for the tray.
    /// </summary>
    public static Icon CreateIcon(Size? size = null)
    {
        using var stream = typeof(TrayApp).Assembly.GetManifestResourceStream("MagicMouseWin.ico")
            ?? throw new InvalidOperationException("icon resource missing");
        return size is { } s ? new Icon(stream, s) : new Icon(stream);
    }
}
