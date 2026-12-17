using System.Globalization;
using GTScan.Models;

namespace GTScan.Controls;

/// <summary>
/// A gauge drawn with a "face": Sport red (dark dial, red ring and needle), Retro white (white
/// dial, black numerals, chrome bezel), Carbon black (weave dial, white ticks, amber needle) or
/// Red LCD (black panel, red digits and a segment bar). Generic looks; no maker's marks.
/// One GraphicsView per gauge; used by dashboard tiles with a face and by ClusterView.
/// </summary>
public sealed class FaceGauge : GraphicsView, IDrawable
{
    public static readonly BindableProperty ValueProperty = Prop(nameof(Value), 0.0);
    public static readonly BindableProperty MinValueProperty = Prop(nameof(MinValue), 0.0);
    public static readonly BindableProperty MaxValueProperty = Prop(nameof(MaxValue), 100.0);
    public static readonly BindableProperty DangerThresholdProperty = Prop(nameof(DangerThreshold), double.MaxValue);
    public static readonly BindableProperty PeakValueProperty = Prop(nameof(PeakValue), double.NaN);
    public static readonly BindableProperty TitleProperty = Prop(nameof(Title), "");
    public static readonly BindableProperty UnitProperty = Prop(nameof(Unit), "");
    public static readonly BindableProperty DisplayValueProperty = Prop(nameof(DisplayValue), "--");
    public static readonly BindableProperty FaceProperty = Prop(nameof(Face), GaugeFace.SportRed);
    // ui1: the dial style drawn on the face (the 6 kept styles), shared limits and the twin needle.
    public static readonly BindableProperty GaugeStyleProperty = Prop(nameof(GaugeStyle), GaugeKind.Dial);
    public static readonly BindableProperty LimitKeyProperty = Prop<string?>(nameof(LimitKey), null);
    public static readonly BindableProperty SecondValueProperty = Prop(nameof(SecondValue), double.NaN);

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double MinValue { get => (double)GetValue(MinValueProperty); set => SetValue(MinValueProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public double DangerThreshold { get => (double)GetValue(DangerThresholdProperty); set => SetValue(DangerThresholdProperty, value); }
    public double PeakValue { get => (double)GetValue(PeakValueProperty); set => SetValue(PeakValueProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public string DisplayValue { get => (string)GetValue(DisplayValueProperty); set => SetValue(DisplayValueProperty, value); }
    public GaugeFace Face { get => (GaugeFace)GetValue(FaceProperty); set => SetValue(FaceProperty, value); }
    /// <summary>Full dial, Segmented ring, Gradient ring, Temperature bands or Twin needle (retired styles map to these).</summary>
    public GaugeKind GaugeStyle { get => (GaugeKind)GetValue(GaugeStyleProperty); set => SetValue(GaugeStyleProperty, value); }
    /// <summary>A live key in <see cref="PidLimits"/>: the face's zones and segment colours come from its bands.</summary>
    public string? LimitKey { get => (string?)GetValue(LimitKeyProperty); set => SetValue(LimitKeyProperty, value); }
    /// <summary>Twin needle: target or session max; NaN hides it.</summary>
    public double SecondValue { get => (double)GetValue(SecondValueProperty); set => SetValue(SecondValueProperty, value); }

    private static BindableProperty Prop<T>(string name, T def) =>
        BindableProperty.Create(name, typeof(T), typeof(FaceGauge), def, propertyChanged: (b, _, _) => ((FaceGauge)b).Invalidate());

    private sealed record Look(Color Face, Color Face2, Color Bezel, Color Tick, Color Numeral, Color Needle, Color Zone, Color Text, Color Muted);

    // dashtheme1: every colour parsed once here, not on every frame (Draw used to parse 9+ hex strings each time).
    private static readonly Look RetroWhiteLook = new(Color.FromArgb("#F4F1E8"), Color.FromArgb("#E2DDCF"), Color.FromArgb("#B9BDC4"),
        Color.FromArgb("#161616"), Color.FromArgb("#111111"), Color.FromArgb("#E2401C"), Color.FromArgb("#D02020"),
        Color.FromArgb("#111111"), Color.FromArgb("#5A5A5A"));
    private static readonly Look CarbonBlackLook = new(Color.FromArgb("#141517"), Color.FromArgb("#1F2124"), Color.FromArgb("#3A3D42"),
        Color.FromArgb("#F2F2F2"), Color.FromArgb("#F2F2F2"), Color.FromArgb("#FFB300"), Color.FromArgb("#FF3D00"),
        Color.FromArgb("#FFFFFF"), Color.FromArgb("#8A8F98"));
    private static readonly Look SportRedLook = new(Color.FromArgb("#120A0A"), Color.FromArgb("#1E1010"), Color.FromArgb("#C62828"),
        Color.FromArgb("#F5F5F5"), Color.FromArgb("#F5F5F5"), Color.FromArgb("#FF1E1E"), Color.FromArgb("#FF1E1E"),
        Color.FromArgb("#FFFFFF"), Color.FromArgb("#B07070"));
    private static readonly Color CapRetro = Color.FromArgb("#222222");
    private static readonly Color CapDark = Color.FromArgb("#2A2A2A");
    private static readonly Color NeedleShadow = Colors.Black.WithAlpha(0.35f);
    private static readonly Color LcdRed = Color.FromArgb("#FF2A1A");
    private static readonly Color LcdRedDim = LcdRed.WithAlpha(0.75f);
    private static readonly Color LcdGhost = Color.FromArgb("#3A0A08");
    private static readonly Color LcdPanel = Color.FromArgb("#070303");
    private static readonly Color LcdEdge = Color.FromArgb("#3A1410");
    private static readonly Color LcdHot = Color.FromArgb("#FFD0C0");
    private static readonly Microsoft.Maui.Graphics.Font LcdFont = new("monospace", 700);

    private static Look LookOf(GaugeFace f) => f switch
    {
        GaugeFace.RetroWhite => RetroWhiteLook,
        GaugeFace.CarbonBlack => CarbonBlackLook,
        _ => SportRedLook,
    };

    // dashtheme1: the needle glides to each reading on the shared frame clock (Controls/NeedleSmoother)
    // instead of jumping once per poll.
    private readonly NeedleSmoother _needle;
    private double Shown => _needle.Current;

    public FaceGauge()
    {
        Drawable = this;
        BackgroundColor = Colors.Transparent;
        MinimumHeightRequest = 80;
        _needle = new NeedleSmoother(this, Invalidate);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(Value)) _needle.SetTarget(Value, MaxValue - MinValue);
    }

    private double Fraction(double v)
    {
        double range = MaxValue - MinValue;
        return range > 0 ? Math.Clamp((v - MinValue) / range, 0, 1) : 0;
    }

    public void Draw(ICanvas canvas, RectF rect)
    {
        if (rect.Width < 10 || rect.Height < 10) return;
        if (Face == GaugeFace.RedLcd) DrawLcd(canvas, rect);
        else DrawDial(canvas, rect, LookOf(Face));
    }

    // 270° dial: 0 at bottom left (225°), full scale at bottom right (−45°).
    private static PointF At(float cx, float cy, float r, double t)
    {
        double a = (225 - 270 * t) * Math.PI / 180;
        return new PointF(cx + r * (float)Math.Cos(a), cy - r * (float)Math.Sin(a));
    }

    private void DrawDial(ICanvas canvas, RectF rect, Look k)
    {
        float r = Math.Min(rect.Width, rect.Height) / 2 - 3;
        float cx = rect.Center.X, cy = rect.Center.Y;

        // Bezel and face.
        canvas.FillColor = k.Bezel;
        canvas.FillCircle(cx, cy, r);
        canvas.FillColor = k.Face;
        canvas.FillCircle(cx, cy, r * 0.93f);
        if (Face == GaugeFace.CarbonBlack)
        {
            // Weave: small alternating squares inside the face.
            canvas.SaveState();
            var clip = new PathF();
            clip.AppendCircle(cx, cy, r * 0.93f);
            canvas.ClipPath(clip);
            float s = Math.Max(4, r / 14);
            canvas.FillColor = k.Face2;
            for (float y = cy - r; y < cy + r; y += s)
                for (float x = cx - r; x < cx + r; x += s)
                    if ((((int)((x - cx + r) / s)) + ((int)((y - cy + r) / s))) % 2 == 0)
                        canvas.FillRectangle(x, y, s, s);
            canvas.RestoreState();
        }
        else if (Face == GaugeFace.SportRed)
        {
            canvas.StrokeColor = k.Bezel;
            canvas.StrokeSize = Math.Max(1.5f, r * 0.025f);
            canvas.DrawCircle(cx, cy, r * 0.88f);
        }

        var kind = GaugeStyles.Normalize(GaugeStyle);
        var limit = PidLimits.For(LimitKey);
        if (kind is GaugeKind.SegRing or GaugeKind.GradRing)
        {
            DrawRing(canvas, cx, cy, r, k, kind, limit);
            return;
        }

        // Limit bands (ui1): Temperature bands draws every band, the other styles the amber and red
        // ones. Without a limit, the old red zone from the danger threshold.
        if (limit is not null)
        {
            bool all = kind == GaugeKind.TempBands;
            canvas.StrokeLineCap = LineCap.Butt;
            foreach (var b in PidLimits.Clip(limit, MinValue, MaxValue))
            {
                if (!all && b.Level == LimitLevel.Ok) continue;
                Arc(canvas, cx, cy, r * 0.84f, Fraction(b.From), Fraction(b.To),
                    PidLimits.ColorOf(b.Level).WithAlpha(all ? 0.9f : 0.75f), r * (all ? 0.1f : 0.07f));
            }
        }
        else if (DangerThreshold < MaxValue)
        {
            double t0 = Fraction(DangerThreshold);
            var zone = new PathF();
            for (int i = 0; i <= 24; i++)
            {
                var p = At(cx, cy, r * 0.84f, t0 + (1 - t0) * i / 24.0);
                if (i == 0) zone.MoveTo(p); else zone.LineTo(p);
            }
            canvas.StrokeColor = k.Zone;
            canvas.StrokeSize = r * 0.07f;
            canvas.StrokeLineCap = LineCap.Butt;
            canvas.DrawPath(zone);
        }

        // Ticks and numerals: 8 major steps, 4 minor between. Big scales read ×1000.
        bool thousands = MaxValue >= 2000;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.FontColor = k.Numeral;
        canvas.FontSize = Math.Clamp(r * 0.13f, 8, 22);
        canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        for (int i = 0; i <= 40; i++)
        {
            double t = i / 40.0;
            bool major = i % 5 == 0;
            canvas.StrokeColor = k.Tick;
            canvas.StrokeSize = major ? Math.Max(1.5f, r * 0.03f) : Math.Max(1f, r * 0.012f);
            canvas.DrawLine(At(cx, cy, r * 0.88f, t), At(cx, cy, r * (major ? 0.75f : 0.82f), t));
            if (!major) continue;
            double v = MinValue + (MaxValue - MinValue) * t;
            string label = thousands ? (v / 1000).ToString("0.#", CultureInfo.InvariantCulture) : v.ToString(Math.Abs(MaxValue - MinValue) < 10 ? "0.#" : "0", CultureInfo.InvariantCulture);
            var p = At(cx, cy, r * 0.62f, t);
            canvas.DrawString(label, p.X - r * 0.2f, p.Y - r * 0.09f, r * 0.4f, r * 0.18f, HorizontalAlignment.Center, VerticalAlignment.Center);
        }

        // Title above the centre, value and unit below.
        canvas.FontColor = k.Muted;
        canvas.Font = Microsoft.Maui.Graphics.Font.Default;
        canvas.FontSize = Math.Clamp(r * 0.1f, 8, 16);
        string title = (Title ?? "") + (thousands ? " ×1000" : "");
        canvas.DrawString(title, cx - r * 0.6f, cy - r * 0.42f, r * 1.2f, r * 0.16f, HorizontalAlignment.Center, VerticalAlignment.Center);
        canvas.FontColor = k.Text;
        canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        canvas.FontSize = Math.Clamp(r * 0.22f, 10, 40);
        canvas.DrawString(DisplayValue ?? "--", cx - r * 0.6f, cy + r * 0.28f, r * 1.2f, r * 0.28f, HorizontalAlignment.Center, VerticalAlignment.Center);
        canvas.FontColor = k.Muted;
        canvas.Font = Microsoft.Maui.Graphics.Font.Default;
        canvas.FontSize = Math.Clamp(r * 0.1f, 8, 16);
        canvas.DrawString(Unit ?? "", cx - r * 0.5f, cy + r * 0.56f, r, r * 0.16f, HorizontalAlignment.Center, VerticalAlignment.Center);

        // Peak marker on the rim.
        if (!double.IsNaN(PeakValue))
        {
            canvas.StrokeColor = k.Needle.WithAlpha(0.7f);
            canvas.StrokeSize = Math.Max(2, r * 0.035f);
            double tp = Fraction(PeakValue);
            canvas.DrawLine(At(cx, cy, r * 0.93f, tp), At(cx, cy, r * 0.86f, tp));
        }

        // Twin needle: a thinner second needle (target or session max) under the main one.
        if (kind == GaugeKind.TwinNeedle && !double.IsNaN(SecondValue))
        {
            double ts = Fraction(SecondValue);
            canvas.StrokeColor = k.Muted;
            canvas.StrokeSize = Math.Max(1.5f, r * 0.025f);
            canvas.StrokeLineCap = LineCap.Round;
            canvas.DrawLine(At(cx, cy, -r * 0.08f, ts), At(cx, cy, r * 0.72f, ts));
        }

        DrawNeedleAt(canvas, cx, cy, r, k.Needle, Face == GaugeFace.RetroWhite ? CapRetro : CapDark, Fraction(Shown));
    }

    /// <summary>The red needle and its cap only, so a photographed dial face stays visible.</summary>
    public void DrawNeedle(ICanvas canvas, RectF rect)
    {
        if (rect.Width < 8 || rect.Height < 8) return;
        float r = Math.Min(rect.Width, rect.Height) / 2f;
        DrawNeedleAt(canvas, rect.Center.X, rect.Center.Y, r, Color.FromArgb("#FF1A1A"), CapDark, Fraction(Value));
    }

    private static void DrawNeedleAt(ICanvas canvas, float cx, float cy, float r, Color needle, Color cap, double t)
    {
        // Needle and cap.
        double tv = t;
        canvas.StrokeColor = NeedleShadow;
        canvas.StrokeSize = Math.Max(3, r * 0.05f);
        var tip = At(cx, cy, r * 0.8f, tv);
        var tail = At(cx, cy, -r * 0.14f, tv);
        canvas.DrawLine(tail.X + 2, tail.Y + 2, tip.X + 2, tip.Y + 2);
        canvas.StrokeColor = needle;
        canvas.StrokeSize = Math.Max(2.5f, r * 0.04f);
        canvas.DrawLine(tail, tip);
        canvas.FillColor = cap;
        canvas.FillCircle(cx, cy, r * 0.09f);
        canvas.FillColor = needle;
        canvas.FillCircle(cx, cy, r * 0.04f);
    }

    private static void Arc(ICanvas canvas, float cx, float cy, float radius, double t0, double t1, Color color, float width)
    {
        if (t1 <= t0) return;
        var path = new PathF();
        int steps = Math.Max(2, (int)Math.Ceiling((t1 - t0) * 48));
        for (int i = 0; i <= steps; i++)
        {
            var p = At(cx, cy, radius, t0 + (t1 - t0) * i / steps);
            if (i == 0) path.MoveTo(p); else path.LineTo(p);
        }
        canvas.StrokeColor = color;
        canvas.StrokeSize = width;
        canvas.DrawPath(path);
    }

    // Segmented ring (segments lit to the value, in their band colours) and gradient ring
    // (one arc from min to the value, coloured along the scheme), both with a big centre number.
    private void DrawRing(ICanvas canvas, float cx, float cy, float r, Look k, GaugeKind kind, PidLimit? limit)
    {
        double tv = Fraction(Shown);
        float radius = r * 0.78f, width = r * (kind == GaugeKind.SegRing ? 0.13f : 0.15f);
        var dim = k.Muted.WithAlpha(0.25f);
        if (kind == GaugeKind.SegRing)
        {
            const int segs = 24;
            canvas.StrokeLineCap = LineCap.Butt;
            for (int i = 0; i < segs; i++)
            {
                double a = i / (double)segs, b = (i + 1) / (double)segs, mid = (a + b) / 2;
                double v = MinValue + (MaxValue - MinValue) * mid;
                var lit = limit?.ColorAt(v) ?? k.Needle;
                Arc(canvas, cx, cy, radius, a + 0.006, b - 0.006, mid <= tv ? lit : dim, width);
            }
        }
        else
        {
            canvas.StrokeLineCap = LineCap.Round;
            Arc(canvas, cx, cy, radius, 0, 1, dim, width);
            var scheme = limit?.Scheme is { } s && s != GaugeScheme.Mono ? s : GaugeScheme.Heat;
            canvas.StrokeLineCap = LineCap.Butt;
            const int steps = 40;
            for (int i = 0; i < steps && i / (double)steps < tv; i++)
            {
                double a = i / (double)steps, b = Math.Min(tv, (i + 1) / (double)steps);
                Arc(canvas, cx, cy, radius, a, b + 0.004, GaugeSchemes.At(scheme, (a + b) / 2, k.Needle), width);
            }
        }

        // Peak tick on the ring.
        if (!double.IsNaN(PeakValue))
        {
            canvas.StrokeColor = k.Text.WithAlpha(0.8f);
            canvas.StrokeSize = Math.Max(2, r * 0.03f);
            double tp = Fraction(PeakValue);
            canvas.DrawLine(At(cx, cy, radius + width * 0.7f, tp), At(cx, cy, radius - width * 0.7f, tp));
        }

        bool thousands = MaxValue >= 2000;
        string max = thousands ? (MaxValue / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k" : MaxValue.ToString(Math.Abs(MaxValue - MinValue) < 10 ? "0.#" : "0", CultureInfo.InvariantCulture);
        canvas.FontColor = k.Muted;
        canvas.Font = Microsoft.Maui.Graphics.Font.Default;
        canvas.FontSize = Math.Clamp(r * 0.1f, 8, 16);
        canvas.DrawString(Title ?? "", cx - r * 0.6f, cy - r * 0.4f, r * 1.2f, r * 0.16f, HorizontalAlignment.Center, VerticalAlignment.Center);
        canvas.FontColor = k.Text;
        canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        canvas.FontSize = Math.Clamp(r * 0.3f, 10, 54);
        canvas.DrawString(DisplayValue ?? "--", cx - r * 0.7f, cy - r * 0.2f, r * 1.4f, r * 0.4f, HorizontalAlignment.Center, VerticalAlignment.Center);
        canvas.FontColor = k.Muted;
        canvas.Font = Microsoft.Maui.Graphics.Font.Default;
        canvas.FontSize = Math.Clamp(r * 0.1f, 8, 16);
        string sub = kind == GaugeKind.GradRing ? $"/ {max} {Unit}".TrimEnd() : Unit ?? "";
        canvas.DrawString(sub, cx - r * 0.6f, cy + r * 0.22f, r * 1.2f, r * 0.16f, HorizontalAlignment.Center, VerticalAlignment.Center);
    }

    private void DrawLcd(ICanvas canvas, RectF rect)
    {
        var red = LcdRed;
        var ghost = LcdGhost;
        var r = rect.Inflate(-2, -2);
        canvas.FillColor = LcdPanel;
        canvas.FillRoundedRectangle(r, 10);
        canvas.StrokeColor = LcdEdge;
        canvas.StrokeSize = 1.5f;
        canvas.DrawRoundedRectangle(r, 10);

        float pad = Math.Max(6, r.Height * 0.06f);
        canvas.Font = LcdFont;
        canvas.FontColor = LcdRedDim;
        canvas.FontSize = Math.Clamp(r.Height * 0.12f, 9, 18);
        canvas.DrawString((Title ?? "").ToUpperInvariant(), r.X + pad, r.Y + pad * 0.6f, r.Width - 2 * pad, r.Height * 0.16f, HorizontalAlignment.Left, VerticalAlignment.Center);
        canvas.DrawString(Unit ?? "", r.X + pad, r.Y + pad * 0.6f, r.Width - 2 * pad, r.Height * 0.16f, HorizontalAlignment.Right, VerticalAlignment.Center);

        // Digits over a dim "8888" ghost, like a real segment display.
        string text = DisplayValue ?? "--";
        float digitsH = r.Height * 0.46f;
        float fs = Math.Clamp(Math.Min(digitsH * 0.9f, (r.Width - 2 * pad) / Math.Max(4, text.Length) * 1.6f), 10, 96);
        canvas.FontSize = fs;
        float dy = r.Y + r.Height * 0.2f;
        canvas.FontColor = ghost;
        canvas.DrawString(new string('8', Math.Max(4, text.Length)), r.X + pad, dy, r.Width - 2 * pad, digitsH, HorizontalAlignment.Right, VerticalAlignment.Center);
        canvas.FontColor = Value >= DangerThreshold ? Colors.White : red;
        canvas.DrawString(text, r.X + pad, dy, r.Width - 2 * pad, digitsH, HorizontalAlignment.Right, VerticalAlignment.Center);

        // Segment bar.
        const int segs = 24;
        float barY = r.Bottom - pad - r.Height * 0.14f, barH = r.Height * 0.14f;
        float segW = (r.Width - 2 * pad) / segs;
        int lit = (int)Math.Round(Fraction(Shown) * segs);
        int dangerSeg = DangerThreshold < MaxValue ? (int)Math.Floor(Fraction(DangerThreshold) * segs) : segs;
        for (int i = 0; i < segs; i++)
        {
            canvas.FillColor = i < lit ? (i >= dangerSeg ? LcdHot : red) : ghost;
            canvas.FillRectangle(r.X + pad + i * segW + 1, barY, segW - 2, barH);
        }
    }
}
