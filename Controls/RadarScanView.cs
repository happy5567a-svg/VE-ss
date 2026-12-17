namespace GTScan.Controls;

/// <summary>
/// Animated radar sweep, drawn with MAUI's own graphics (no packages). Shown on the
/// Hub while the module scan runs: rings, a rotating beam with a fading trail, and
/// "contacts" that light up as the beam passes them.
/// </summary>
public class RadarScanView : GraphicsView
{
    public static readonly BindableProperty IsActiveProperty =
        BindableProperty.Create(nameof(IsActive), typeof(bool), typeof(RadarScanView), false,
            propertyChanged: (b, _, _) => ((RadarScanView)b).UpdateTimer());

    public static readonly BindableProperty BeamColorProperty =
        BindableProperty.Create(nameof(BeamColor), typeof(Color), typeof(RadarScanView), Color.FromArgb("#00E5FF"));

    /// <summary>True while the sweep should run (bind to the scan's busy flag).</summary>
    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    public Color BeamColor { get => (Color)GetValue(BeamColorProperty); set => SetValue(BeamColorProperty, value); }

    private const string SweepAnim = "RadarSweep";
    private const float DegreesPerSecond = 120f;   // one turn every 3 s

    private readonly RadarDrawable _drawable;
    private bool _loaded;
    private bool _running;
    private long _startTicks;

    public RadarScanView()
    {
        _drawable = new RadarDrawable(this);
        Drawable = _drawable;
        BackgroundColor = Colors.Transparent;
        Loaded += (_, _) => { _loaded = true; UpdateTimer(); };
        Unloaded += (_, _) => { _loaded = false; UpdateTimer(); };
    }

    // Runs on MAUI's animation ticker, which follows the display refresh, instead of a
    // 33 ms timer that drifted against it and judders. The angle comes from elapsed time,
    // so a late frame doesn't slow the beam down.
    private void UpdateTimer()
    {
        bool run = IsActive && _loaded && IsVisible;
        if (run && !_running)
        {
            _running = true;
            _startTicks = Environment.TickCount64;
            new Animation(_ =>
            {
                float seconds = (Environment.TickCount64 - _startTicks) / 1000f;
                _drawable.Angle = (seconds * DegreesPerSecond) % 360f;
                Invalidate();
            }).Commit(this, SweepAnim, length: 1000, easing: Easing.Linear, repeat: () => _running);
        }
        else if (!run && _running)
        {
            _running = false;
            this.AbortAnimation(SweepAnim);
        }
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == IsVisibleProperty.PropertyName) UpdateTimer();
    }

    private sealed class RadarDrawable : IDrawable
    {
        private readonly RadarScanView _owner;
        public float Angle;

        // Fixed contact positions (angle in degrees, distance as a fraction of the radius).
        private static readonly (float Deg, float Dist)[] Contacts =
        {
            (35, 0.55f), (110, 0.8f), (160, 0.35f), (215, 0.7f), (280, 0.5f), (330, 0.85f),
        };

        private const int TrailSteps = 24;
        private const float TrailDeg = 72f;
        private static readonly Color Contact = Color.FromArgb("#00E676");

        // The trail's 24 fading tints, made once per beam colour instead of every frame.
        private Color? _trailBeam;
        private readonly Color[] _trail = new Color[TrailSteps];

        public RadarDrawable(RadarScanView owner) => _owner = owner;

        private Color[] TrailFor(Color beam)
        {
            if (!beam.Equals(_trailBeam))
            {
                for (int i = 0; i < TrailSteps; i++)
                    _trail[i] = beam.WithAlpha(0.28f * (i + 1) / TrailSteps);
                _trailBeam = beam;
            }
            return _trail;
        }

        public void Draw(ICanvas canvas, RectF rect)
        {
            Color beam = _owner.BeamColor;
            float r = Math.Min(rect.Width, rect.Height) / 2f - 2f;
            if (r <= 4) return;
            float cx = rect.Center.X, cy = rect.Center.Y;

            // Rings and cross-hairs.
            canvas.StrokeSize = 1;
            canvas.StrokeColor = beam.WithAlpha(0.25f);
            for (int i = 1; i <= 3; i++)
            {
                float rr = r * i / 3f;
                canvas.DrawEllipse(cx - rr, cy - rr, rr * 2, rr * 2);
            }
            canvas.StrokeColor = beam.WithAlpha(0.15f);
            canvas.DrawLine(cx - r, cy, cx + r, cy);
            canvas.DrawLine(cx, cy - r, cx, cy + r);

            // Fading trail behind the beam: thin wedges, brighter toward the leading edge.
            var trail = TrailFor(beam);
            for (int i = 0; i < TrailSteps; i++)
            {
                float a0 = Angle - TrailDeg + i * (TrailDeg / TrailSteps);
                canvas.FillColor = trail[i];
                canvas.FillArc(cx - r, cy - r, r * 2, r * 2, a0, a0 + TrailDeg / TrailSteps + 0.5f, false);
            }

            // Leading beam line.
            double rad = Angle * Math.PI / 180.0;
            canvas.StrokeSize = 2;
            canvas.StrokeColor = beam;
            canvas.DrawLine(cx, cy, cx + (float)(Math.Cos(rad) * r), cy - (float)(Math.Sin(rad) * r));

            // Contacts glow when the beam has just swept over them, then fade.
            foreach (var (deg, dist) in Contacts)
            {
                float behind = (Angle - deg + 360f) % 360f;      // degrees since the beam passed
                float glow = Math.Max(0f, 1f - behind / 220f);
                if (glow <= 0.02f) continue;
                double cr = deg * Math.PI / 180.0;
                float px = cx + (float)(Math.Cos(cr) * r * dist);
                float py = cy - (float)(Math.Sin(cr) * r * dist);
                canvas.FillColor = Contact.WithAlpha(glow * 0.35f);
                canvas.FillCircle(px, py, 7);
                canvas.FillColor = Contact.WithAlpha(glow);
                canvas.FillCircle(px, py, 3);
            }

            // Centre hub.
            canvas.FillColor = beam;
            canvas.FillCircle(cx, cy, 3);
        }
    }
}
