namespace GTScan.Controls;

/// <summary>
/// edge1 (8 Dec 2026): "edge lighting" round the screen, Galaxy style, for the Programming page.
/// <list type="bullet">
/// <item>LIVE, idle: a red glow that breathes slowly.</item>
/// <item>Working: the red breathes faster and green fills in round the edge as the progress goes, starting
///   top centre and running clockwise, with a bright head where it's up to.</item>
/// <item>Done: the whole edge goes green and pulses a few times; failed: red flashes. Then back to idle.</item>
/// <item>Dry run: the same, in a dim blue instead of red, so it never looks LIVE.</item>
/// </list>
/// Touches pass straight through it (InputTransparent). It only animates while it has something to show.
/// </summary>
public sealed class EdgeGlow : GraphicsView
{
    private enum Phase { Off, Idle, Running, Success, Failure }

    private readonly Glow _d = new();
    private IDispatcherTimer? _timer;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private Phase _phase = Phase.Off;
    private bool _live;
    private double _phaseStart;

    public EdgeGlow()
    {
        Drawable = _d;
        InputTransparent = true;
        BackgroundColor = Colors.Transparent;
        ZIndex = 100;
    }

    /// <summary>LIVE switched on/off (idle red edge when on and nothing is running).</summary>
    public bool Live
    {
        get => _live;
        set
        {
            _live = value;
            if (_phase is Phase.Off or Phase.Idle) Go(value ? Phase.Idle : Phase.Off);
            else Invalidate();
        }
    }

    /// <summary>Something started (a read, a write, AFM…): <paramref name="live"/> = red, else dim blue.</summary>
    public void Begin(bool live)
    {
        _d.Live = live;
        _d.Progress = 0;
        Go(Phase.Running);
    }

    public double Progress
    {
        get => _d.Progress;
        set { _d.Progress = Math.Clamp(value, 0, 1); }
    }

    /// <summary>Finished: green sweep and pulse on success, red flash on failure, then back to idle.</summary>
    public void Finish(bool ok)
    {
        if (ok) _d.Progress = 1;
        Go(ok ? Phase.Success : Phase.Failure);
    }

    private void Go(Phase p)
    {
        _phase = p;
        _phaseStart = _clock.Elapsed.TotalSeconds;
        if (p == Phase.Idle) _d.Live = true;
        if (p == Phase.Off) { _timer?.Stop(); _d.Visible = false; Invalidate(); return; }
        _d.Visible = true;
        var disp = Dispatcher ?? Application.Current?.Dispatcher;
        if (_timer is null && disp is not null)
        {
            _timer = disp.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(33);
            _timer.Tick += (_, _) => Tick();
        }
        if (_timer is { IsRunning: false }) _timer.Start();
        Tick();
    }

    private void Tick()
    {
        double t = _clock.Elapsed.TotalSeconds, since = t - _phaseStart;
        switch (_phase)
        {
            case Phase.Idle:
                _d.Mode = 0; _d.Pulse = Breathe(t, 2.6, 0.45, 1.0); _d.Progress = 0;
                break;
            case Phase.Running:
                _d.Mode = 1; _d.Pulse = Breathe(t, 1.3, 0.55, 1.0); _d.Head = Breathe(t, 0.5, 0.6, 1.0);
                break;
            case Phase.Success:
                _d.Mode = 2;
                // three green pulses (about 2.4 s), then hold 1.5 s, then fade back to idle/off
                _d.Pulse = since < 2.4 ? Breathe(since, 0.8, 0.5, 1.0) : since < 3.9 ? 1.0 : Math.Max(0, 1 - (since - 3.9) / 0.8);
                if (since > 4.7) { Go(_live ? Phase.Idle : Phase.Off); return; }
                break;
            case Phase.Failure:
                _d.Mode = 3;
                _d.Pulse = since < 1.8 ? (Math.Sin(since * Math.PI * 2 / 0.3) > 0 ? 1.0 : 0.25) : 1.0;
                if (since > 3.0) { Go(_live ? Phase.Idle : Phase.Off); return; }
                break;
        }
        Invalidate();
    }

    /// <summary>A smooth 0..1 breath between <paramref name="lo"/> and <paramref name="hi"/>.</summary>
    private static double Breathe(double t, double period, double lo, double hi) =>
        lo + (hi - lo) * (0.5 - 0.5 * Math.Cos(t * 2 * Math.PI / period));

    private sealed class Glow : IDrawable
    {
        public bool Visible;
        public bool Live = true;
        /// <summary>0 idle, 1 running, 2 success, 3 failure.</summary>
        public int Mode;
        public double Pulse = 1, Head = 1, Progress;

        static readonly Color Red = Color.FromArgb("#FF1744");
        static readonly Color Green = Color.FromArgb("#00E676");
        static readonly Color Blue = Color.FromArgb("#2F6BFF");

        public void Draw(ICanvas canvas, RectF r)
        {
            if (!Visible || r.Width < 10 || r.Height < 10) return;
            var pts = Perimeter(r, inset: 3f, radius: Math.Min(38f, Math.Min(r.Width, r.Height) / 4), step: 3f);
            int n = pts.Count;
            Color baseC = Mode == 2 ? Green : Live ? Red : Blue;
            float a = (float)Pulse * (Live || Mode >= 2 ? 1f : 0.6f);

            if (Mode == 1 && Progress > 0)
            {
                int g = (int)Math.Round(n * Progress);
                Stroke(canvas, pts, g, n, baseC, a);      // what's left: red (blue in a dry run)
                Stroke(canvas, pts, 0, g, Green, 1f);      // done: green, steady
                if (g > 0 && g < n) Spark(canvas, pts[g - 1], (float)Head);
            }
            else Stroke(canvas, pts, 0, n, baseC, a);
        }

        /// <summary>Soft glow: wide faint strokes under a crisp one.</summary>
        static void Stroke(ICanvas c, List<PointF> p, int from, int to, Color col, float alpha)
        {
            if (to - from < 2) return;
            var path = new PathF();
            path.MoveTo(p[from]);
            for (int i = from + 1; i < to; i++) path.LineTo(p[i]);
            if (from == 0 && to == p.Count) path.Close();
            c.StrokeLineCap = LineCap.Round;
            c.StrokeLineJoin = LineJoin.Round;
            foreach (var (w, k) in new[] { (16f, 0.10f), (10f, 0.18f), (6f, 0.35f), (3f, 1f) })
            {
                c.StrokeColor = col.WithAlpha(alpha * k);
                c.StrokeSize = w;
                c.DrawPath(path);
            }
        }

        static void Spark(ICanvas c, PointF at, float head)
        {
            foreach (var (rad, k) in new[] { (14f, 0.15f), (8f, 0.35f), (4f, 1f) })
            {
                c.FillColor = Colors.White.WithAlpha(head * k);
                c.FillCircle(at.X, at.Y, rad);
            }
        }

        /// <summary>Points round a rounded rectangle, clockwise from top centre, about <paramref name="step"/> apart.</summary>
        static List<PointF> Perimeter(RectF r, float inset, float radius, float step)
        {
            float l = r.Left + inset, t = r.Top + inset, rt = r.Right - inset, b = r.Bottom - inset, rad = radius;
            var pts = new List<PointF>();
            void Line(float x0, float y0, float x1, float y1)
            {
                float len = MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                int k = Math.Max(1, (int)(len / step));
                for (int i = 0; i < k; i++) pts.Add(new PointF(x0 + (x1 - x0) * i / k, y0 + (y1 - y0) * i / k));
            }
            void Arc(float cx, float cy, float a0)
            {
                int k = Math.Max(2, (int)(rad * MathF.PI / 2 / step));
                for (int i = 0; i < k; i++)
                {
                    float a = (a0 + 90f * i / k) * MathF.PI / 180f;
                    pts.Add(new PointF(cx + rad * MathF.Cos(a), cy + rad * MathF.Sin(a)));
                }
            }
            float cxm = (l + rt) / 2;
            Line(cxm, t, rt - rad, t);          // top, centre → right
            Arc(rt - rad, t + rad, -90);        // top-right corner
            Line(rt, t + rad, rt, b - rad);     // right side
            Arc(rt - rad, b - rad, 0);          // bottom-right
            Line(rt - rad, b, l + rad, b);      // bottom
            Arc(l + rad, b - rad, 90);          // bottom-left
            Line(l, b - rad, l, t + rad);       // left side
            Arc(l + rad, t + rad, 180);         // top-left
            Line(l + rad, t, cxm, t);           // top, left → centre
            return pts;
        }
    }
}
