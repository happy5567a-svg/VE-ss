using System;
using System.Globalization;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace GTScan.Controls;

/// <summary>
/// A high-performance, hardware-accelerated automotive radial gauge control with animated needle and digital readout.
/// </summary>
public class RadialGaugeView : ContentView
{
    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(
            nameof(Value),
            typeof(double),
            typeof(RadialGaugeView),
            0.0,
            propertyChanged: (bindable, oldValue, newValue) => ((RadialGaugeView)bindable).AnimateToValue((double)newValue));

    public static readonly BindableProperty MinValueProperty =
        BindableProperty.Create(nameof(MinValue), typeof(double), typeof(RadialGaugeView), 0.0, propertyChanged: InvalidateControl);

    public static readonly BindableProperty MaxValueProperty =
        BindableProperty.Create(nameof(MaxValue), typeof(double), typeof(RadialGaugeView), 100.0, propertyChanged: InvalidateControl);

    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(RadialGaugeView), string.Empty, propertyChanged: InvalidateControl);

    public static readonly BindableProperty UnitProperty =
        BindableProperty.Create(nameof(Unit), typeof(string), typeof(RadialGaugeView), string.Empty, propertyChanged: InvalidateControl);

    public static readonly BindableProperty PrimaryColorProperty =
        BindableProperty.Create(nameof(PrimaryColor), typeof(Color), typeof(RadialGaugeView), Color.FromArgb("#00E5FF"), propertyChanged: InvalidateControl);

    public static readonly BindableProperty WarningThresholdProperty =
        BindableProperty.Create(nameof(WarningThreshold), typeof(double), typeof(RadialGaugeView), double.MaxValue, propertyChanged: InvalidateControl);

    public static readonly BindableProperty DangerThresholdProperty =
        BindableProperty.Create(nameof(DangerThreshold), typeof(double), typeof(RadialGaugeView), double.MaxValue, propertyChanged: InvalidateControl);

    public static readonly BindableProperty PeakValueProperty =
        BindableProperty.Create(nameof(PeakValue), typeof(double), typeof(RadialGaugeView), double.NaN, propertyChanged: InvalidateControl);

    /// <summary>Highest value seen since the last reset; NaN hides the marker.</summary>
    public double PeakValue
    {
        get => (double)GetValue(PeakValueProperty);
        set => SetValue(PeakValueProperty, value);
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double MinValue
    {
        get => (double)GetValue(MinValueProperty);
        set => SetValue(MinValueProperty, value);
    }

    public double MaxValue
    {
        get => (double)GetValue(MaxValueProperty);
        set => SetValue(MaxValueProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Unit
    {
        get => (string)GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    public Color PrimaryColor
    {
        get => (Color)GetValue(PrimaryColorProperty);
        set => SetValue(PrimaryColorProperty, value);
    }

    public double WarningThreshold
    {
        get => (double)GetValue(WarningThresholdProperty);
        set => SetValue(WarningThresholdProperty, value);
    }

    public double DangerThreshold
    {
        get => (double)GetValue(DangerThresholdProperty);
        set => SetValue(DangerThresholdProperty, value);
    }

    private readonly GraphicsView _graphicsView;
    private readonly GaugeDrawable _drawable;
    private readonly NeedleSmoother _needle;

    public RadialGaugeView()
    {
        _drawable = new GaugeDrawable(this);
        _graphicsView = new GraphicsView
        {
            Drawable = _drawable,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill
        };
        _needle = new NeedleSmoother(this, () => _graphicsView.Invalidate());

        Content = _graphicsView;
        HeightRequest = 180;
        WidthRequest = 180;
    }

    private static void InvalidateControl(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is RadialGaugeView view)
        {
            view._graphicsView.Invalidate();
        }
    }

    // The needle and the readout glide to each new reading; fast streams just move the
    // target, so nothing restarts per frame (see NeedleSmoother).
    private void AnimateToValue(double targetValue) => _needle.SetTarget(targetValue, MaxValue - MinValue);

    private class GaugeDrawable : IDrawable
    {
        private static readonly Color Red = Color.FromArgb("#FF1744");
        private static readonly Color Amber = Color.FromArgb("#FFB300");

        // Tints made once, not per frame (the ticks alone drew 33 new colours a frame).
        private static readonly Color AmberZone = Amber.WithAlpha(0.16f);
        private static readonly Color RedZone = Red.WithAlpha(0.30f);
        private static readonly Color RedMajor = Red.WithAlpha(0.9f);
        private static readonly Color RedMinor = Red.WithAlpha(0.6f);

        private readonly RadialGaugeView _owner;

        public GaugeDrawable(RadialGaugeView owner)
        {
            _owner = owner;
        }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            float width = dirtyRect.Width;
            float height = dirtyRect.Height;
            float size = Math.Min(width, height);
            if (size <= 20) return;

            float cx = width / 2f;
            float cy = height / 2f - 4f;
            float radius = (size / 2f) - 14f;

            double min = _owner.MinValue;
            double max = _owner.MaxValue;
            double range = max - min;
            if (range <= 0) range = 1;

            double currentVal = Math.Clamp(_owner._needle.Current, min, max);
            float normalized = (float)((currentVal - min) / range);

            // 270 degree sweep from 135 deg to 405 deg
            const float startAngle = 135f;
            const float sweepAngle = 270f;
            float Angle(double v) => startAngle + sweepAngle * (float)Math.Clamp((v - min) / range, 0, 1);
            float currentAngle = startAngle + (sweepAngle * normalized);

            bool hasWarn = _owner.WarningThreshold < max;
            bool hasDanger = _owner.DangerThreshold < max;

            Color text = UiKit.Text;
            Color muted = UiKit.Muted;
            Color edge = UiKit.Edge;

            canvas.Antialias = true;

            // 1. Track: a thin ring in the card's edge colour.
            const float arcWidth = 7f;
            canvas.StrokeColor = edge;
            canvas.StrokeSize = arcWidth;
            canvas.StrokeLineCap = LineCap.Round;
            GaugeArc.Stroke(canvas, cx, cy, radius, startAngle, startAngle + sweepAngle);

            // Warning and red zones, tinted only from the real limits upward.
            canvas.StrokeLineCap = LineCap.Butt;
            if (hasWarn)
            {
                canvas.StrokeColor = AmberZone;
                GaugeArc.Stroke(canvas, cx, cy, radius, Angle(_owner.WarningThreshold),
                    hasDanger ? Angle(_owner.DangerThreshold) : startAngle + sweepAngle);
            }
            if (hasDanger)
            {
                canvas.StrokeColor = RedZone;
                GaugeArc.Stroke(canvas, cx, cy, radius, Angle(_owner.DangerThreshold), startAngle + sweepAngle);
            }

            // 2. Active arc
            Color arcColor = _owner.PrimaryColor;
            if (currentVal >= _owner.DangerThreshold)
                arcColor = Red;
            else if (currentVal >= _owner.WarningThreshold)
                arcColor = Amber;

            canvas.StrokeColor = arcColor;
            canvas.StrokeSize = arcWidth;
            canvas.StrokeLineCap = LineCap.Round;
            if (normalized > 0.005f)
            {
                GaugeArc.Stroke(canvas, cx, cy, radius, startAngle, currentAngle);
            }

            // Peak hold marker
            double peak = _owner.PeakValue;
            if (!double.IsNaN(peak))
            {
                Color halo = peak >= _owner.DangerThreshold ? Red
                           : peak >= _owner.WarningThreshold ? Amber
                           : _owner.PrimaryColor;
                GaugeArc.PeakMarker(canvas, cx, cy, radius, Angle(peak), halo);
            }

            // 3. Ticks: 8 major intervals, 4 minor steps each. Red only past the danger limit.
            const int majors = 8;
            const int minorPerMajor = 4;
            const int total = majors * minorPerMajor;
            float tickOuter = radius - arcWidth / 2f - 4f;
            Color mutedMajor = muted.WithAlpha(0.9f);
            Color mutedMinor = muted.WithAlpha(0.45f);
            for (int i = 0; i <= total; i++)
            {
                bool major = i % minorPerMajor == 0;
                float frac = i / (float)total;
                double tickVal = min + range * frac;
                bool inRed = hasDanger && tickVal >= _owner.DangerThreshold;
                float deg = startAngle + sweepAngle * frac;

                var p1 = GaugeArc.Point(cx, cy, tickOuter - (major ? 7f : 3.5f), deg);
                var p2 = GaugeArc.Point(cx, cy, tickOuter, deg);
                canvas.StrokeColor = inRed ? (major ? RedMajor : RedMinor) : (major ? mutedMajor : mutedMinor);
                canvas.StrokeSize = major ? 1.6f : 1f;
                canvas.StrokeLineCap = LineCap.Round;
                canvas.DrawLine(p1.X, p1.Y, p2.X, p2.Y);
            }

            // 4. Needle: a slim line with a short tail behind the hub.
            var tip = GaugeArc.Point(cx, cy, radius - 16f, currentAngle);
            var tail = GaugeArc.Point(cx, cy, 9f, currentAngle + 180f);
            canvas.StrokeColor = arcColor;
            canvas.StrokeSize = 2.5f;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.DrawLine(tail.X, tail.Y, tip.X, tip.Y);

            // Hub cap
            canvas.FillColor = UiKit.Card;
            canvas.FillCircle(cx, cy, 8f);
            canvas.StrokeColor = edge;
            canvas.StrokeSize = 1.5f;
            canvas.DrawCircle(cx, cy, 8f);
            canvas.FillColor = arcColor;
            canvas.FillCircle(cx, cy, 3f);

            // 5. Digital readout (value + unit)
            canvas.FontColor = text;
            canvas.FontSize = 19f;
            string formattedVal = currentVal >= 1000 ? currentVal.ToString("N0", CultureInfo.InvariantCulture) : currentVal.ToString("F1", CultureInfo.InvariantCulture);
            if (max <= 100 && min >= 0 && Math.Abs(currentVal - Math.Round(currentVal)) < 0.05)
                formattedVal = currentVal.ToString("0", CultureInfo.InvariantCulture);

            canvas.DrawString(formattedVal, cx, cy + 28f, HorizontalAlignment.Center);

            canvas.FontColor = UiKit.Text2;
            canvas.FontSize = 10f;
            canvas.DrawString(_owner.Unit, cx, cy + 42f, HorizontalAlignment.Center);

            // Gauge title
            if (!string.IsNullOrWhiteSpace(_owner.Title))
            {
                canvas.FontColor = muted;
                canvas.FontSize = 11f;
                canvas.DrawString(_owner.Title, cx, height - 4f, HorizontalAlignment.Center);
            }
        }
    }
}
