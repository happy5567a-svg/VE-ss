using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace GTScan.Controls;

/// <summary>
/// An automotive-styled horizontal bar gauge with segmented fill, tick marks,
/// threshold coloring, and a digital readout. Replaces the plain ProgressBar
/// in the dashboard's Bar template. Uses GraphicsView + IDrawable — no
/// external dependency.
/// </summary>
public class LinearGaugeView : ContentView
{
    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(double), typeof(LinearGaugeView), 0.0,
            propertyChanged: (b, _, n) => ((LinearGaugeView)b)._fill.SetTarget((double)n, ((LinearGaugeView)b).MaxValue - ((LinearGaugeView)b).MinValue));

    public static readonly BindableProperty MinValueProperty =
        BindableProperty.Create(nameof(MinValue), typeof(double), typeof(LinearGaugeView), 0.0,
            propertyChanged: InvalidateControl);

    public static readonly BindableProperty MaxValueProperty =
        BindableProperty.Create(nameof(MaxValue), typeof(double), typeof(LinearGaugeView), 100.0,
            propertyChanged: InvalidateControl);

    public static readonly BindableProperty PrimaryColorProperty =
        BindableProperty.Create(nameof(PrimaryColor), typeof(Color), typeof(LinearGaugeView),
            Color.FromArgb("#00E5FF"), propertyChanged: InvalidateControl);

    public static readonly BindableProperty WarningThresholdProperty =
        BindableProperty.Create(nameof(WarningThreshold), typeof(double), typeof(LinearGaugeView),
            double.MaxValue, propertyChanged: InvalidateControl);

    public static readonly BindableProperty DangerThresholdProperty =
        BindableProperty.Create(nameof(DangerThreshold), typeof(double), typeof(LinearGaugeView),
            double.MaxValue, propertyChanged: InvalidateControl);

    public static readonly BindableProperty PeakValueProperty =
        BindableProperty.Create(nameof(PeakValue), typeof(double), typeof(LinearGaugeView),
            double.NaN, propertyChanged: InvalidateControl);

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
    private readonly NeedleSmoother _fill;

    public LinearGaugeView()
    {
        _graphicsView = new GraphicsView
        {
            Drawable = new LinearGaugeDrawable(this),
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
        };
        // The bar glides to each reading like the dial needles do.
        _fill = new NeedleSmoother(this, () => _graphicsView.Invalidate());
        Content = _graphicsView;
        HeightRequest = 28;
    }

    private static void InvalidateControl(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is LinearGaugeView view)
            view._graphicsView.Invalidate();
    }

    private sealed class LinearGaugeDrawable : IDrawable
    {
        // Made once, not per frame.
        private static readonly Color Red = Color.FromArgb("#FF1744");
        private static readonly Color Amber = Color.FromArgb("#FFB300");
        private static readonly Color RedZone = Red.WithAlpha(0.22f);
        private static readonly Color Sheen = Colors.White.WithAlpha(0.10f);
        private static readonly Color PeakTick = Colors.White.WithAlpha(0.85f);
        private static readonly Color DotCore = Colors.White.WithAlpha(0.9f);

        private readonly LinearGaugeView _owner;
        public LinearGaugeDrawable(LinearGaugeView owner) => _owner = owner;

        public void Draw(ICanvas canvas, RectF rect)
        {
            canvas.Antialias = true;

            float w = rect.Width;
            float h = rect.Height;
            if (w < 16 || h < 8) return;

            double min = _owner.MinValue;
            double max = _owner.MaxValue;
            double range = max - min;
            if (range <= 0) range = 1;
            double val = Math.Clamp(_owner._fill.Current, min, max);
            float normalized = (float)((val - min) / range);

            float barH = Math.Min(h * 0.45f, 14f);
            float barY = (h - barH) / 2f;
            float cornerR = barH / 2f;
            float pad = 2f;

            // Track (dark background)
            canvas.FillColor = UiKit.Edge;
            canvas.FillRoundedRectangle(pad, barY, w - pad * 2, barH, cornerR);

            // Red zone tint from the danger limit to the end, so the limit shows before you reach it.
            if (_owner.DangerThreshold < max)
            {
                float dz = (float)Math.Clamp((_owner.DangerThreshold - min) / range, 0, 1);
                canvas.FillColor = RedZone;
                canvas.FillRoundedRectangle(pad + (w - pad * 2) * dz, barY, (w - pad * 2) * (1 - dz), barH, cornerR);
            }

            // Determine fill color based on thresholds
            Color fillColor = _owner.PrimaryColor;
            if (val >= _owner.DangerThreshold)
                fillColor = Red;
            else if (val >= _owner.WarningThreshold)
                fillColor = Amber;

            // Active fill
            float trackW = w - pad * 2;
            float fillW = trackW * normalized;
            if (fillW > 1f)
            {
                float drawW = Math.Max(fillW, barH);
                canvas.FillColor = fillColor;
                canvas.FillRoundedRectangle(pad, barY, drawW, barH, cornerR);

                // Glow highlight along the top edge of the fill
                canvas.FillColor = Sheen;
                canvas.FillRoundedRectangle(pad + 2f, barY + 1.5f, Math.Max(drawW - 4f, 0f), barH * 0.3f, barH * 0.15f);
            }

            // Segment tick marks (every 10%)
            canvas.StrokeColor = UiKit.Bg;
            canvas.StrokeSize = 1.5f;
            for (int i = 1; i < 10; i++)
            {
                float x = pad + (w - pad * 2) * (i / 10f);
                canvas.DrawLine(x, barY + 1f, x, barY + barH - 1f);
            }

            // Peak hold tick
            double peak = _owner.PeakValue;
            if (!double.IsNaN(peak))
            {
                float peakX = pad + trackW * (float)Math.Clamp((peak - min) / range, 0, 1);
                canvas.StrokeColor = PeakTick;
                canvas.StrokeSize = 2f;
                canvas.DrawLine(peakX, barY - 3f, peakX, barY + barH + 3f);
            }

            // Leading edge indicator dot
            if (fillW > 4f)
            {
                float dotX = pad + fillW;
                float dotY = barY + barH / 2f;
                canvas.FillColor = DotCore;
                canvas.FillCircle(dotX, dotY, 3f);
                canvas.FillColor = fillColor.WithAlpha(0.4f);
                canvas.FillCircle(dotX, dotY, 6f);
            }
        }
    }
}
