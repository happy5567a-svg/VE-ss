using System.Globalization;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace GTScan.Controls;

/// <summary>
/// A wide 180-degree half-sweep gauge for tachometer / boost style display. Spans the full
/// card width with a glowing arc, redline zone, major/minor ticks with labels, an animated
/// needle, a peak-hold marker and a digital readout. GraphicsView + IDrawable only.
/// </summary>
public class SweepGaugeView : ContentView
{
    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(double), typeof(SweepGaugeView), 0.0,
            propertyChanged: (b, _, n) => ((SweepGaugeView)b).AnimateToValue((double)n));

    public static readonly BindableProperty MinValueProperty =
        BindableProperty.Create(nameof(MinValue), typeof(double), typeof(SweepGaugeView), 0.0, propertyChanged: Invalidate);

    public static readonly BindableProperty MaxValueProperty =
        BindableProperty.Create(nameof(MaxValue), typeof(double), typeof(SweepGaugeView), 8000.0, propertyChanged: Invalidate);

    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(SweepGaugeView), string.Empty, propertyChanged: Invalidate);

    public static readonly BindableProperty UnitProperty =
        BindableProperty.Create(nameof(Unit), typeof(string), typeof(SweepGaugeView), string.Empty, propertyChanged: Invalidate);

    public static readonly BindableProperty PrimaryColorProperty =
        BindableProperty.Create(nameof(PrimaryColor), typeof(Color), typeof(SweepGaugeView), Color.FromArgb("#00E5FF"), propertyChanged: Invalidate);

    public static readonly BindableProperty WarningThresholdProperty =
        BindableProperty.Create(nameof(WarningThreshold), typeof(double), typeof(SweepGaugeView), double.MaxValue, propertyChanged: Invalidate);

    public static readonly BindableProperty DangerThresholdProperty =
        BindableProperty.Create(nameof(DangerThreshold), typeof(double), typeof(SweepGaugeView), double.MaxValue, propertyChanged: Invalidate);

    public static readonly BindableProperty PeakValueProperty =
        BindableProperty.Create(nameof(PeakValue), typeof(double), typeof(SweepGaugeView), double.NaN, propertyChanged: Invalidate);

    public static readonly BindableProperty MajorTickCountProperty =
        BindableProperty.Create(nameof(MajorTickCount), typeof(int), typeof(SweepGaugeView), 8, propertyChanged: Invalidate);

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double MinValue { get => (double)GetValue(MinValueProperty); set => SetValue(MinValueProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public Color PrimaryColor { get => (Color)GetValue(PrimaryColorProperty); set => SetValue(PrimaryColorProperty, value); }
    public double WarningThreshold { get => (double)GetValue(WarningThresholdProperty); set => SetValue(WarningThresholdProperty, value); }
    public double DangerThreshold { get => (double)GetValue(DangerThresholdProperty); set => SetValue(DangerThresholdProperty, value); }
    /// <summary>Highest value seen since the last reset; NaN hides the marker.</summary>
    public double PeakValue { get => (double)GetValue(PeakValueProperty); set => SetValue(PeakValueProperty, value); }
    /// <summary>Number of labelled intervals across the sweep.</summary>
    public int MajorTickCount { get => (int)GetValue(MajorTickCountProperty); set => SetValue(MajorTickCountProperty, value); }

    private readonly GraphicsView _graphicsView;
    private readonly NeedleSmoother _needle;

    public SweepGaugeView()
    {
        _graphicsView = new GraphicsView
        {
            Drawable = new SweepDrawable(this),
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
        };
        _needle = new NeedleSmoother(this, () => _graphicsView.Invalidate());
        Content = _graphicsView;
        HeightRequest = 150;
    }

    private static void Invalidate(BindableObject b, object o, object n)
    {
        if (b is SweepGaugeView v) v._graphicsView.Invalidate();
    }

    // Same as the dial: the needle glides after each reading without restarting per frame.
    private void AnimateToValue(double target) => _needle.SetTarget(target, MaxValue - MinValue);

    private sealed class SweepDrawable : IDrawable
    {
        private static readonly Color Red = Color.FromArgb("#FF1744");
        private static readonly Color Amber = Color.FromArgb("#FFB300");

        // Tints made once, not per frame.
        private static readonly Color AmberZone = Amber.WithAlpha(0.16f);
        private static readonly Color RedZone = Red.WithAlpha(0.30f);
        private static readonly Color RedMajor = Red.WithAlpha(0.9f);
        private static readonly Color RedMinor = Red.WithAlpha(0.6f);
        private static readonly Color RedLabel = Red.WithAlpha(0.85f);

        private readonly SweepGaugeView _owner;
        public SweepDrawable(SweepGaugeView owner) => _owner = owner;

        public void Draw(ICanvas canvas, RectF rect)
        {
            float w = rect.Width;
            float h = rect.Height;
            if (w < 60 || h < 50) return;

            canvas.Antialias = true;

            float cx = w / 2f;
            float cy = h - 14f;
            float radius = Math.Min(w / 2f - 14f, h - 24f);
            if (radius < 30f) return;

            double min = _owner.MinValue;
            double max = _owner.MaxValue;
            double range = max - min;
            if (range <= 0) range = 1;

            double val = Math.Clamp(_owner._needle.Current, min, max);
            float norm = (float)((val - min) / range);

            // y-down: 180° is 9 o'clock, 270° is 12 o'clock, 360° is 3 o'clock.
            const float startAngle = 180f;
            const float sweep = 180f;
            float Angle(double v) => startAngle + sweep * (float)Math.Clamp((v - min) / range, 0, 1);
            float currentAngle = startAngle + sweep * norm;

            Color arcColor = val >= _owner.DangerThreshold ? Red
                           : val >= _owner.WarningThreshold ? Amber
                           : _owner.PrimaryColor;

            // 1. Track
            canvas.StrokeLineCap = LineCap.Butt;
            canvas.StrokeSize = 8f;
            canvas.StrokeColor = UiKit.Edge;
            GaugeArc.Stroke(canvas, cx, cy, radius, startAngle, startAngle + sweep);

            // 2. Warning and redline zones
            if (_owner.WarningThreshold < max)
            {
                float warnEnd = _owner.DangerThreshold < max ? Angle(_owner.DangerThreshold) : startAngle + sweep;
                canvas.StrokeColor = AmberZone;
                GaugeArc.Stroke(canvas, cx, cy, radius, Angle(_owner.WarningThreshold), warnEnd);
            }
            if (_owner.DangerThreshold < max)
            {
                canvas.StrokeColor = RedZone;
                GaugeArc.Stroke(canvas, cx, cy, radius, Angle(_owner.DangerThreshold), startAngle + sweep);
            }

            // 3. Active arc
            if (norm > 0.003f)
            {
                canvas.StrokeColor = arcColor;
                GaugeArc.Stroke(canvas, cx, cy, radius, startAngle, currentAngle);
            }

            // 4. Ticks and labels
            int majors = Math.Clamp(_owner.MajorTickCount, 2, 16);
            const int minorPerMajor = 4;
            int totalMinor = majors * minorPerMajor;
            float outerR = radius - 8f;
            // Theme colours looked up once per frame, not once per tick.
            Color muted = UiKit.Muted;
            Color text2 = UiKit.Text2;
            Color mutedMajor = muted.WithAlpha(0.9f);
            Color mutedMinor = muted.WithAlpha(0.45f);
            for (int i = 0; i <= totalMinor; i++)
            {
                bool major = i % minorPerMajor == 0;
                float frac = i / (float)totalMinor;
                float deg = startAngle + sweep * frac;
                double tickVal = min + range * frac;
                bool inRed = _owner.DangerThreshold < max && tickVal >= _owner.DangerThreshold;

                var p1 = GaugeArc.Point(cx, cy, outerR - (major ? 10f : 5f), deg);
                var p2 = GaugeArc.Point(cx, cy, outerR, deg);
                canvas.StrokeColor = inRed ? (major ? RedMajor : RedMinor) : (major ? mutedMajor : mutedMinor);
                canvas.StrokeSize = major ? 1.6f : 1f;
                canvas.StrokeLineCap = LineCap.Round;
                canvas.DrawLine(p1.X, p1.Y, p2.X, p2.Y);

                if (major)
                {
                    var lp = GaugeArc.Point(cx, cy, outerR - 22f, deg);
                    canvas.FontColor = inRed ? RedLabel : text2;
                    canvas.FontSize = 10f;
                    string label = Math.Abs(max) >= 1000
                        ? (tickVal / 1000.0).ToString("0.#", CultureInfo.InvariantCulture)
                        : tickVal.ToString("0", CultureInfo.InvariantCulture);
                    canvas.DrawString(label, lp.X, lp.Y + 4f, HorizontalAlignment.Center);
                }
            }
            if (Math.Abs(max) >= 1000)
            {
                canvas.FontColor = muted;
                canvas.FontSize = 9f;
                canvas.DrawString("x1000", cx, cy - radius * 0.62f, HorizontalAlignment.Center);
            }

            // 5. Peak hold marker
            double peak = _owner.PeakValue;
            if (!double.IsNaN(peak))
            {
                Color halo = peak >= _owner.DangerThreshold ? Red
                           : peak >= _owner.WarningThreshold ? Amber
                           : _owner.PrimaryColor;
                GaugeArc.PeakMarker(canvas, cx, cy, radius, Angle(peak), halo);
            }

            // 6. Digital readout inside the arc
            string display = Math.Abs(val) >= 1000
                ? val.ToString("N0", CultureInfo.InvariantCulture)
                : val.ToString(range <= 10 ? "F2" : "F1", CultureInfo.InvariantCulture);
            canvas.FontColor = UiKit.Text;
            canvas.FontSize = 26f;
            canvas.DrawString(display, cx, cy - radius * 0.28f, HorizontalAlignment.Center);

            canvas.FontColor = text2;
            canvas.FontSize = 10f;
            string sub = _owner.Unit ?? string.Empty;
            if (!double.IsNaN(peak))
            {
                string peakText = Math.Abs(peak) >= 1000
                    ? peak.ToString("N0", CultureInfo.InvariantCulture)
                    : peak.ToString("0.#", CultureInfo.InvariantCulture);
                sub = string.IsNullOrEmpty(sub) ? $"peak {peakText}" : $"{sub}  ·  peak {peakText}";
            }
            canvas.DrawString(sub, cx, cy - radius * 0.28f + 16f, HorizontalAlignment.Center);

            // 7. Needle and hub
            var tip = GaugeArc.Point(cx, cy, radius - 6f, currentAngle);
            var tail = GaugeArc.Point(cx, cy, 8f, currentAngle + 180f);
            canvas.StrokeColor = arcColor;
            canvas.StrokeSize = 2.5f;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.DrawLine(tail.X, tail.Y, tip.X, tip.Y);

            canvas.FillColor = UiKit.Card;
            canvas.FillCircle(cx, cy, 8f);
            canvas.StrokeColor = UiKit.Edge;
            canvas.StrokeSize = 1.5f;
            canvas.DrawCircle(cx, cy, 8f);
            canvas.FillColor = arcColor;
            canvas.FillCircle(cx, cy, 3f);

            // 8. Title, bottom-left corner
            if (!string.IsNullOrWhiteSpace(_owner.Title))
            {
                canvas.FontColor = UiKit.Muted;
                canvas.FontSize = 11f;
                canvas.DrawString(_owner.Title, 8f, h - 2f, HorizontalAlignment.Left);
            }
        }
    }
}
