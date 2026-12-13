using System.ComponentModel;
using System.Diagnostics;
using MagicMouse.Core;

namespace MagicMouse.App;

public enum ServiceState { NoDriver, DriverBusy, VersionMismatch, Disconnected, Enabling, Active, EnableFailed }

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
        Engine = new GestureEngine(new InputInjector(), settings);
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
        _appliedFlags = uint.MaxValue; // re-push flags on the next poll
    }

    private uint DesiredFlags =>
        DriverClient.FlagTranslate | (!_paused && Engine.HandlesButtons ? DriverClient.FlagSuppressButtons : 0);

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
                else if (info.Generation != enabledGeneration)
                {
                    // Fresh connection: switch multi-touch on (it resets every time).
                    SetState(ServiceState.Enabling);
                    Sleep(300);
                    try
                    {
                        _client.SetFeature(ReportParser.Mm1EnableMultitouch);
                        enabledGeneration = info.Generation;
                        enableAttempts = 0;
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
                    SetState(ServiceState.Active);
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
            catch (Exception)
            {
                return; // handle closed / cancelled; the worker reconnects
            }

            var report = ReportParser.Parse(buf.AsSpan(0, n));
            if (report is null) continue;
            LastReportMs = NowMs;
            if (!_paused) Engine.Process(report, NowMs);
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
