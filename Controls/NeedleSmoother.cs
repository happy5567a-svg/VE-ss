using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;

namespace GTScan.Controls;

/// <summary>
/// Glides a gauge's shown value towards each new reading instead of jumping. The value
/// eases in (exponential, about 90 ms to cover most of the gap) and stops as soon as it has
/// caught up, so readings streaming at 30 per second never restart an animation: the target
/// just moves and the needle keeps chasing it.
///
/// Every gauge on screen shares one frame clock, so five gauges step and redraw together in
/// one tick instead of five timers drifting against each other and the display.
/// </summary>
internal sealed class NeedleSmoother
{
    private const double TimeConstantMs = 90;

    // The shared clock and the smoothers still moving. Both only touched on the UI thread.
    private static readonly List<NeedleSmoother> Moving = new();
    private static IDispatcherTimer? _clock;
    private static long _lastTick;

    private readonly BindableObject _host;
    private readonly Action _redraw;
    private double _target;
    private double _epsilon = 1e-6;
    private bool _primed;

    public NeedleSmoother(BindableObject host, Action redraw)
    {
        _host = host;
        _redraw = redraw;
    }

    /// <summary>The value to draw this frame.</summary>
    public double Current { get; private set; }

    public void SetTarget(double target, double range)
    {
        if (double.IsNaN(target) || double.IsInfinity(target)) return;
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => SetTarget(target, range));
            return;
        }

        _target = target;
        _epsilon = Math.Max(Math.Abs(range) * 0.0015, 1e-6);

        // First reading, or motion switched off: show it straight away.
        if (!_primed || !GTScan.Services.AppSettings.Animations)
        {
            _primed = true;
            Current = target;
            Moving.Remove(this);
            _redraw();
            return;
        }

        if (Math.Abs(_target - Current) <= _epsilon) return;
        if (!Moving.Contains(this)) Moving.Add(this);
        if (!StartClock())
        {
            Moving.Remove(this);
            Current = target;
            _redraw();
        }
    }

    private bool StartClock()
    {
        if (_clock is null)
        {
            var dispatcher = _host.Dispatcher ?? Application.Current?.Dispatcher;
            if (dispatcher is null) return false;
            _clock = dispatcher.CreateTimer();
            _clock.Interval = TimeSpan.FromMilliseconds(16);
            _clock.IsRepeating = true;
            _clock.Tick += (_, _) => StepAll();
        }
        if (!_clock.IsRunning)
        {
            _lastTick = Environment.TickCount64;
            _clock.Start();
        }
        return true;
    }

    private static void StepAll()
    {
        long now = Environment.TickCount64;
        double dt = Math.Clamp(now - _lastTick, 1, 100);
        _lastTick = now;
        double k = 1 - Math.Exp(-dt / TimeConstantMs);

        for (int i = Moving.Count - 1; i >= 0; i--)
        {
            var s = Moving[i];
            double gap = s._target - s.Current;
            if (Math.Abs(gap) <= s._epsilon)
            {
                s.Current = s._target;
                Moving.RemoveAt(i);
            }
            else
            {
                s.Current += gap * k;
            }
            s._redraw();
        }

        // Nothing left moving: stop ticking until the next reading arrives.
        if (Moving.Count == 0) _clock?.Stop();
    }
}
