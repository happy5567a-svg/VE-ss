using GTScan.Models;
using GTScan.Services;

namespace GTScan.Controls;

/// <summary>
/// nav33: the Start / Stop / tick plumbing shared by the Blueprint v3 live screens (cluster, fuel-trim map, spark &amp;
/// knock). It streams a fixed list of ECM PIDs as DPIDs through LiveStreamHub, the same way Race dash does. ACTIVE when
/// started ($2C, $AA, $3E): it only runs after the user taps Start, and the page stops it when it disappears.
/// </summary>
public sealed class LiveFeed
{
    private readonly IReadOnlyList<PidDefinition> _pids;
    private readonly IDispatcher _dispatcher;
    private readonly Action _tick;
    private IDispatcherTimer? _timer;

    public bool Running { get; private set; }
    public bool Busy { get; private set; }
    public string Status { get; private set; } = "Tap Start to stream (transmits). Leaving this screen stops it.";
    public event Action? Changed;

    public LiveFeed(IDispatcher dispatcher, IEnumerable<PidDefinition> pids, Action tick, int intervalMs = 200)
    {
        _dispatcher = dispatcher;
        _pids = pids.ToList();
        _tick = tick;
        Interval = TimeSpan.FromMilliseconds(intervalMs);
    }

    public TimeSpan Interval { get; }

    public bool TryGet(PidDefinition def, out double value)
    {
        value = 0;
        if (!LiveStreamHub.Stream.TryGetValue(GmlanModuleTarget.Ecm, def.PidCode, out var v)) return false;
        value = v.Value;
        return true;
    }

    public double FramesPerSecond => LiveStreamHub.Stream.FramesPerSecond(GmlanModuleTarget.Ecm);

    public async Task ToggleAsync()
    {
        if (Busy) return;
        if (Running) { await StopAsync(); return; }
        var scantool = UiKit.Service<IScantoolService>();
        if (!scantool.IsConnected) { Set("Connect first."); return; }
        if (scantool.MonitorSilent || scantool.BusQuiet) { Set("A listen-only capture holds the bus. Stop it first."); return; }
        await StartAsync();
    }

    private async Task StartAsync()
    {
        Busy = true;
        Set("Starting the stream (transmitting)…");
        try
        {
            var result = await LiveStreamHub.Stream.StartDynamicStreamAsync(GmlanModuleTarget.Ecm, _pids);
            Running = LiveStreamHub.Stream.IsStreaming;
            Status = Running ? (result.Ok ? "Streaming" : result.Message) : (result.Ok ? "Couldn't start the stream." : result.Message);
            if (Running)
            {
                _timer ??= _dispatcher.CreateTimer();
                _timer.Interval = Interval;
                _timer.Tick -= OnTick;
                _timer.Tick += OnTick;
                _timer.Start();
            }
        }
        catch (Exception ex)
        {
            Running = false;
            Status = "Couldn't start: " + ex.Message;
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    public async Task StopAsync()
    {
        if (!Running) return;
        Busy = true;
        _timer?.Stop();
        try { await LiveStreamHub.Stream.StopStreamAsync(); } catch { /* the stream page reports its own errors */ }
        Running = false;
        Busy = false;
        Set("Stopped. Tap Start to stream again.");
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!LiveStreamHub.Stream.IsStreaming)
        {
            _timer?.Stop();
            Running = false;
            Set("The stream stopped.");
            return;
        }
        Status = $"Streaming · {FramesPerSecond:0} frames/s · ACTIVE (transmitting)";
        _tick();
        Changed?.Invoke();
    }

    private void Set(string status)
    {
        Status = status;
        Changed?.Invoke();
    }
}
