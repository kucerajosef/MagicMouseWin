using System.ComponentModel;
using System.Diagnostics;
using MagicMouse.Core;

namespace MagicMouse.App;

public enum ServiceState { NoDriver, DriverBusy, VersionMismatch, Disconnected, Enabling, Active, EnableFailed, NoTouchData }

/// <summary>MagicMouse2 also covers the USB-C model: same protocol.</summary>
public enum MouseModel { Unknown, MagicMouse1, MagicMouse2 }

/// <summary>
/// Keeps the driver connection alive: reads reports into the gesture engine,
/// turns multi-touch on after every reconnect, and pushes the right flags.
/// </summary>
public sealed class DeviceService : IDisposable
{
    public GestureEngine Engine { get; }
    public ServiceState State { get; private set; } = ServiceState.NoDriver;
    public string? LastError { get; private set; }
    public DriverInfo Info { get; private set; }
    public double LastReportMs { get; private set; } = double.NegativeInfinity;
    /// <summary>Model of the connected mouse, from the reports it sends (or a guess before the first one).</summary>
    public MouseModel Model => _model;
    private volatile MouseModel _model;
    /// <summary>All reports read from the driver / those carrying finger data (0x29 / 0x12).</summary>
    public long Reports => Interlocked.Read(ref _reports);
    public long TouchReports => Interlocked.Read(ref _touchReports);
    public int EnableAttempts { get; private set; }
    private long _reports, _touchReports;
    private volatile bool _forceEnable;

    /// <summary>Send the multi-touch enable command again on the next poll.</summary>
    public void ReEnable() => _forceEnable = true;

    public string Diagnostics()
    {
        var i = Info;
        return $"App {typeof(DeviceService).Assembly.GetName().Version} | state {State} | model {Model}" +
               (LastError is null ? "" : $" ({LastError})") + "\r\n" +
               $"Driver v{i.Version}, control channel {(i.HasControl ? "yes" : "no")}, interrupt channel {(i.HasInterrupt ? "yes" : "no")}, generation {i.Generation}, " +
               $"flags 0x{i.Flags:X}, driver reports {i.ReportsSeen}, dropped {i.Dropped}\r\n" +
               $"Receive buffer {i.InboundCapacity}, receive errors {i.InboundErrors}" +
               (i.InboundErrors > 0 ? $" (last 0x{i.LastInboundStatus:X8})" : "") +
               $", rewritten {i.Rewritten}, 0x10 length {i.StdReportLen}, 0x12 length {i.Mm2ReportLen}\r\n" +
               $"App reports {Reports}, touch reports {TouchReports}, enable attempts {EnableAttempts}, cursor by {(_settings.AppMovesCursor ? "app" : "driver")}\r\n" +
               $"HID: {HidLayout ??= HidInfo.Layout()}\r\n" +
               $"Input: moves {_injector.Moves} (travel {_injector.MoveTravel}), sent {_injector.Sent}, failed {_injector.Failed}" +
               (_injector.Failed > 0 ? $" (error {_injector.LastError})" : "") +
               $", unparsed {_unparsed}{(_lastUnparsed is null ? "" : $" (last {_lastUnparsed})")}, reader errors {_readerErrors}" +
               (_lastReaderError is null ? "" : $" ({_lastReaderError})");
    }
    private string? HidLayout;
    private readonly InputInjector _injector;
    private long _unparsed, _readerErrors;
    private string? _lastUnparsed, _lastReaderError;
    public double NowMs => _clock.Elapsed.TotalMilliseconds;
    public event Action? Changed;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _worker, _ticker;
    private readonly object _gate = new();
    private DriverClient? _client;
    private Thread? _reader;
    private volatile bool _paused;
    private uint _appliedFlags = uint.MaxValue;

    public DeviceService(Settings settings)
    {
        _injector = new InputInjector();
        Engine = new GestureEngine(_injector, settings);
        _settings = settings.Clone();
        _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "MagicMouse worker" };
        _ticker = new Thread(TickLoop) { IsBackground = true, Name = "MagicMouse momentum" };
        _worker.Start();
        _ticker.Start();
    }

    public bool Paused
    {
        get => _paused;
        set { _paused = value; _appliedFlags = uint.MaxValue; Changed?.Invoke(); }
    }

    public void UpdateSettings(Settings s)
    {
        Engine.UpdateSettings(s);
        _settings = s.Clone();
        _appliedFlags = uint.MaxValue; // re-push flags on the next poll
    }

    private uint DesiredFlags =>
        (_settings.AppMovesCursor ? 0 : DriverClient.FlagTranslate) |
        ((_settings.AppMovesCursor || (!_paused && Engine.HandlesButtons)) ? DriverClient.FlagSuppressButtons : 0);
    private volatile Settings _settings;

    private void SetState(ServiceState s, string? error = null)
    {
        if (State == s && LastError == error) return;
        State = s;
        LastError = error;
        Changed?.Invoke();
    }

    private void WorkerLoop()
    {
        uint enabledGeneration = 0;
        int enableAttempts = 0;
        double enabledAt = 0;
        long touchesAtEnable = 0;
        int verifyRetries = 0;

        while (!_stop.IsCancellationRequested)
        {
            if (_client is null)
            {
                var c = DriverClient.TryOpen(out int err);
                if (c is null)
                {
                    SetState(err is 5 or 32 ? ServiceState.DriverBusy : ServiceState.NoDriver, new Win32Exception(err).Message);
                    Sleep(2000);
                    continue;
                }
                lock (_gate) _client = c;
                _appliedFlags = uint.MaxValue;
                enabledGeneration = 0;
                _reader = new Thread(ReaderLoop) { IsBackground = true, Name = "MagicMouse reader" };
                _reader.Start(c);
            }

            try
            {
                var info = _client.GetInfo();
                Info = info;
                if (info.Version != DriverClient.ExpectedVersion)
                {
                    SetState(ServiceState.VersionMismatch, $"driver interface v{info.Version}, app expects v{DriverClient.ExpectedVersion}");
                    Sleep(5000);
                    continue;
                }

                uint flags = DesiredFlags;
                if (flags != _appliedFlags)
                {
                    _client.SetFlags(flags);
                    _appliedFlags = flags;
                }

                if (!info.Connected)
                {
                    SetState(ServiceState.Disconnected);
                }
                else if (info.Generation != enabledGeneration || _forceEnable)
                {
                    if (_forceEnable) { _forceEnable = false; verifyRetries = 0; }
                    if (info.Generation != enabledGeneration) _model = MouseModel.Unknown; // maybe another mouse
                    // Fresh connection: switch multi-touch on (it resets every time).
                    SetState(ServiceState.Enabling);
                    Sleep(300);
                    try
                    {
                        EnableAttempts++;
                        _client.SetFeature(EnableCommand());
                        enabledGeneration = info.Generation;
                        enableAttempts = 0;
                        enabledAt = NowMs;
                        touchesAtEnable = TouchReports;
                        SetState(ServiceState.Active);
                    }
                    catch (Win32Exception e) when (++enableAttempts < 5)
                    {
                        LastError = e.Message;
                    }
                    catch (Win32Exception e)
                    {
                        enabledGeneration = info.Generation; // give up until the next reconnect
                        enableAttempts = 0;
                        SetState(ServiceState.EnableFailed, e.Message);
                    }
                }
                else if (State is not ServiceState.EnableFailed)
                {
                    // The enable command was accepted; check that finger data actually arrives.
                    // (The mouse only sends it while a finger is on the surface, so allow time.)
                    bool noTouches = TouchReports == touchesAtEnable;
                    if (noTouches && NowMs - enabledAt > 4000)
                    {
                        if (verifyRetries < 3)
                        {
                            verifyRetries++;
                            _forceEnable = true;
                        }
                        else
                        {
                            SetState(ServiceState.NoTouchData);
                        }
                    }
                    else if (!noTouches)
                    {
                        verifyRetries = 0;
                        SetState(ServiceState.Active);
                    }
                }
            }
            catch (Win32Exception e)
            {
                // Driver went away (device removed, driver unloaded): reopen.
                DropClient();
                SetState(ServiceState.NoDriver, e.Message);
            }

            Sleep(500);
        }
        DropClient();
    }

    /// <summary>
    /// Multi-touch switch for the connected model. Before the mouse has sent
    /// anything, guess from Windows' device list, else alternate: the check for
    /// finger data re-sends it, and by then the reports have told us the model.
    /// </summary>
    private byte[] EnableCommand()
    {
        var model = _model;
        if (model == MouseModel.Unknown) model = HidInfo.Model();
        if (model == MouseModel.Unknown) model = EnableAttempts % 2 == 1 ? MouseModel.MagicMouse1 : MouseModel.MagicMouse2;
        return model == MouseModel.MagicMouse2 ? ReportParser.Mm2EnableMultitouch : ReportParser.Mm1EnableMultitouch;
    }

    private void ReaderLoop(object? state)
    {
        var client = (DriverClient)state!;
        var buf = new byte[DriverClient.MaxReport];
        while (!_stop.IsCancellationRequested)
        {
            int n;
            try
            {
                n = client.Read(buf);
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref _readerErrors);
                _lastReaderError = e.Message;
                if (_stop.IsCancellationRequested || !ReferenceEquals(client, _client)) return; // closed: worker reopened
                Thread.Sleep(50);
                continue;
            }

            if (n > 0)
            {
                if (buf[0] == ReportParser.Mm2ReportId) _model = MouseModel.MagicMouse2;
                else if (buf[0] is ReportParser.StandardReportId or ReportParser.Mm1TouchReportId) _model = MouseModel.MagicMouse1;
            }
            var report = ReportParser.Parse(buf.AsSpan(0, n));
            if (report is null)
            {
                Interlocked.Increment(ref _unparsed);
                _lastUnparsed = $"{n} bytes: {Convert.ToHexString(buf, 0, Math.Min(n, 8))}";
                continue;
            }
            LastReportMs = NowMs;
            Interlocked.Increment(ref _reports);
            if (report.HasTouchData) Interlocked.Increment(ref _touchReports);
            Engine.Process(report, NowMs, gestures: !_paused);
        }
    }

    private void TickLoop()
    {
        bool fineTimer = false;
        while (!_stop.IsCancellationRequested)
        {
            bool active = Engine.IsMomentumActive;
            if (active != fineTimer)
            {
                // 1 ms timer resolution only while momentum is running.
                if (active) Native.timeBeginPeriod(1); else Native.timeEndPeriod(1);
                fineTimer = active;
            }
            if (active) Engine.Tick(NowMs);
            Thread.Sleep(active ? 8 : 30);
        }
        if (fineTimer) Native.timeEndPeriod(1);
    }

    private void DropClient()
    {
        lock (_gate)
        {
            _client?.Dispose();
            _client = null;
        }
    }

    private void Sleep(int ms) => _stop.Token.WaitHandle.WaitOne(ms);

    public void Dispose()
    {
        _stop.Cancel();
        DropClient();
        _worker.Join(2000);
        _ticker.Join(1000);
    }
}
