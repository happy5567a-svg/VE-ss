using System;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using System.Collections.ObjectModel;
using GTScan.Models;
using Syncfusion.Maui.Gauges;

namespace GTScan.Controls;

/// <summary>
/// Syncfusion horizontal bar with the same bindable properties (and defaults) as
/// <see cref="LinearGaugeView"/>, so XAML can swap one for the other: dark track,
/// amber/red zones from the limits, a bar that glides to each reading and a peak marker.
/// </summary>
public class SfBarGauge : ContentView
{
    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(double), typeof(SfBarGauge), 0.0,
            propertyChanged: (b, _, _) => ((SfBarGauge)b).UpdateValue());

    public static readonly BindableProperty MinValueProperty =
        BindableProperty.Create(nameof(MinValue), typeof(double), typeof(SfBarGauge), 0.0, propertyChanged: Rebuild);

    public static readonly BindableProperty MaxValueProperty =
        BindableProperty.Create(nameof(MaxValue), typeof(double), typeof(SfBarGauge), 100.0, propertyChanged: Rebuild);

    public static readonly BindableProperty PrimaryColorProperty =
        BindableProperty.Create(nameof(PrimaryColor), typeof(Color), typeof(SfBarGauge), Color.FromArgb("#00E5FF"),
            propertyChanged: Rebuild);

    public static readonly BindableProperty WarningThresholdProperty =
        BindableProperty.Create(nameof(WarningThreshold), typeof(double), typeof(SfBarGauge), double.MaxValue, propertyChanged: Rebuild);

    public static readonly BindableProperty DangerThresholdProperty =
        BindableProperty.Create(nameof(DangerThreshold), typeof(double), typeof(SfBarGauge), double.MaxValue, propertyChanged: Rebuild);

    public static readonly BindableProperty PeakValueProperty =
        BindableProperty.Create(nameof(PeakValue), typeof(double), typeof(SfBarGauge), double.NaN,
            propertyChanged: (b, _, _) => ((SfBarGauge)b).UpdatePeak());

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

    // ---- Step 7: colour and orientation options (defaults keep the step 4 look) ----

    public static readonly BindableProperty ColorModeProperty =
        BindableProperty.Create(nameof(ColorMode), typeof(GaugeColorMode), typeof(SfBarGauge), GaugeColorMode.Zones, propertyChanged: Rebuild);
    public static readonly BindableProperty SchemeProperty =
        BindableProperty.Create(nameof(Scheme), typeof(GaugeScheme), typeof(SfBarGauge), GaugeScheme.Mono, propertyChanged: Rebuild);
    public static readonly BindableProperty VerticalProperty =
        BindableProperty.Create(nameof(Vertical), typeof(bool), typeof(SfBarGauge), false, propertyChanged: Rebuild);
    public static readonly BindableProperty ThicknessProperty =
        BindableProperty.Create(nameof(Thickness), typeof(double), typeof(SfBarGauge), 10.0, propertyChanged: Rebuild);

    /// <summary>Zones (default), Solid accent, or Gradient by <see cref="Scheme"/>.</summary>
    public GaugeColorMode ColorMode { get => (GaugeColorMode)GetValue(ColorModeProperty); set => SetValue(ColorModeProperty, value); }
    public GaugeScheme Scheme { get => (GaugeScheme)GetValue(SchemeProperty); set => SetValue(SchemeProperty, value); }
    /// <summary>Bottom-to-top bar (thermometer style) instead of left-to-right.</summary>
    public bool Vertical { get => (bool)GetValue(VerticalProperty); set => SetValue(VerticalProperty, value); }
    /// <summary>Bar and track thickness in pixels (10 by default).</summary>
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    // ---- ui1: shared limits (PidLimits) ----

    public static readonly BindableProperty LimitKeyProperty =
        BindableProperty.Create(nameof(LimitKey), typeof(string), typeof(SfBarGauge), null, propertyChanged: Rebuild);
    public static readonly BindableProperty ShowBandsProperty =
        BindableProperty.Create(nameof(ShowBands), typeof(bool), typeof(SfBarGauge), true, propertyChanged: Rebuild);

    /// <summary>
    /// A live key (or datalog column) in <see cref="PidLimits"/>. When it has limits, the green / amber /
    /// red bands are drawn as a strip along the bar, Zones colours come from them, and the axis runs
    /// backwards for readings where less is more (vacuum, knock retard).
    /// </summary>
    public string? LimitKey { get => (string?)GetValue(LimitKeyProperty); set => SetValue(LimitKeyProperty, value); }
    /// <summary>The coloured band strip under the bar (on by default when there is a limit).</summary>
    public bool ShowBands { get => (bool)GetValue(ShowBandsProperty); set => SetValue(ShowBandsProperty, value); }

    private PidLimit? Limit => PidLimits.For(LimitKey);

    private static readonly Color Red = Color.FromArgb("#FF1744");
    private static readonly Color Amber = Color.FromArgb("#FFB300");
    private static readonly Color AmberZone = Amber.WithAlpha(0.45f);
    private static readonly Color RedZone = Red.WithAlpha(0.6f);

    // ui1: no glide on live readings (animating every poll is what made the bars stutter);
    // only the one-shot arrival sweep animates.
    private const double GlideMs = 0;
    private const double SweepLegMs = 450;
    private const double BarSize = 10;

    private readonly SfLinearGauge _gauge;
    private readonly LinearRange _amberRange;
    private readonly LinearRange _redRange;
    private readonly BarPointer _bar;
    private readonly LinearShapePointer _peak;
    private bool _sweeping;

    public SfBarGauge()
    {
        _amberRange = new LinearRange { Fill = AmberZone, StartWidth = BarSize, EndWidth = BarSize, Position = GaugeElementPosition.Cross };
        _redRange = new LinearRange { Fill = RedZone, StartWidth = BarSize, EndWidth = BarSize, Position = GaugeElementPosition.Cross };

        _bar = new BarPointer
        {
            PointerSize = BarSize,
            CornerStyle = CornerStyle.BothCurve,
            EnableAnimation = false,
            AnimationDuration = GlideMs,
        };

        _peak = new LinearShapePointer
        {
            ShapeType = ShapeType.InvertedTriangle,
            ShapeHeight = 7,
            ShapeWidth = 8,
            Fill = UiKit.Text,
        };

        _gauge = new SfLinearGauge
        {
            Orientation = GaugeOrientation.Horizontal,
            ShowLabels = false,
            ShowTicks = false,
            LineStyle = new LinearLineStyle { Fill = UiKit.Edge, Thickness = BarSize, CornerStyle = CornerStyle.BothCurve },
            VerticalOptions = LayoutOptions.Center,
        };
        _gauge.BarPointers.Add(_bar);
        Content = _gauge;

        RebuildScale();
    }

    /// <summary>Runs the bar up to Max and back to the current reading once (~900 ms).</summary>
    public async Task SweepAsync()
    {
        if (_sweeping) return;
        _sweeping = true;
        try
        {
            _bar.EnableAnimation = true;
            _bar.AnimationDuration = SweepLegMs;
            _bar.Value = MaxValue;
            await Task.Delay((int)SweepLegMs);
            _bar.Value = Clamped(Value);
            await Task.Delay((int)SweepLegMs);
        }
        finally
        {
            _bar.EnableAnimation = false;
            _bar.AnimationDuration = GlideMs;
            _sweeping = false;
            UpdateValue();
        }
    }

    private static void Rebuild(BindableObject bindable, object oldValue, object newValue)
    {
        // Display only: a gauge must never throw back into a view model setter through its binding.
        try { ((SfBarGauge)bindable).RebuildScale(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"SfBarGauge.RebuildScale: {ex.Message}"); }
    }

    private void RebuildScale()
    {
        double min = MinValue;
        double max = MaxValue > min ? MaxValue : min + 1;
        _gauge.Minimum = min;
        _gauge.Maximum = max;

        double size = Math.Clamp(Thickness, 4, 40);
        _gauge.Orientation = Vertical ? GaugeOrientation.Vertical : GaugeOrientation.Horizontal;
        _gauge.HorizontalOptions = Vertical ? LayoutOptions.Center : LayoutOptions.Fill;
        _gauge.VerticalOptions = Vertical ? LayoutOptions.Fill : LayoutOptions.Center;
        _gauge.LineStyle.Thickness = size;
        _bar.PointerSize = size;
        _amberRange.StartWidth = _amberRange.EndWidth = size;
        _redRange.StartWidth = _redRange.EndWidth = size;

        // Gradient mode paints the bar with the scheme's stops along the scale.
        if (ColorMode == GaugeColorMode.Gradient)
        {
            var stops = new ObservableCollection<GaugeGradientStop>();
            foreach (var (f, c) in GaugeSchemes.Stops(Scheme, PrimaryColor))
                stops.Add(new GaugeGradientStop { Value = min + f * (max - min), Color = c });
            _bar.GradientStops = stops;
        }
        else
        {
            _bar.GradientStops = null!;   // no gradient: the bar uses Fill
        }

        bool hasWarn = WarningThreshold < max;
        bool hasDanger = DangerThreshold < max;

        _gauge.Ranges.Clear();
        var limit = Limit;
        _gauge.IsInversed = limit?.Inverted == true;
        if (limit is not null)
        {
            // Bands from the shared table: a slim strip along the bar, under the pill.
            if (ShowBands)
            {
                double strip = Math.Max(3, size * 0.3);
                foreach (var b in PidLimits.Clip(limit, min, max))
                    _gauge.Ranges.Add(new LinearRange
                    {
                        StartValue = b.From, EndValue = b.To, StartWidth = strip, EndWidth = strip,
                        Fill = PidLimits.ColorOf(b.Level).WithAlpha(b.Level == LimitLevel.Ok ? 0.55f : 0.85f),
                        Position = GaugeElementPosition.Outside,
                    });
            }
            UpdateValue();
            UpdatePeak();
            return;
        }
        if (ColorMode == GaugeColorMode.Zones && hasWarn)
        {
            _amberRange.StartValue = Math.Max(WarningThreshold, min);
            _amberRange.EndValue = hasDanger ? Math.Max(DangerThreshold, min) : max;
            _gauge.Ranges.Add(_amberRange);
        }
        if (ColorMode == GaugeColorMode.Zones && hasDanger)
        {
            _redRange.StartValue = Math.Max(DangerThreshold, min);
            _redRange.EndValue = max;
            _gauge.Ranges.Add(_redRange);
        }

        UpdateValue();
        UpdatePeak();
    }

    private void UpdateValue()
    {
        try { UpdateValueCore(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"SfBarGauge.UpdateValue: {ex.Message}"); }
    }

    private void UpdateValueCore()
    {
        double v = Clamped(Value);
        // Zones: amber/red past the limits (the old bar). Solid: accent. Gradient: the scheme at this value.
        double min = MinValue, max = MaxValue > min ? MaxValue : min + 1;
        var limit = Limit;
        _bar.Fill = ColorMode switch
        {
            GaugeColorMode.Gradient => GaugeSchemes.At(Scheme, (v - min) / (max - min), PrimaryColor),
            GaugeColorMode.Solid => PrimaryColor,
            _ when limit is not null => limit.LevelAt(v) == LimitLevel.Ok ? PrimaryColor : limit.ColorAt(v),
            _ => v >= DangerThreshold ? Red : v >= WarningThreshold ? Amber : PrimaryColor,
        };
        if (!_sweeping) _bar.Value = v;
    }

    private void UpdatePeak()
    {
        try { UpdatePeakCore(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"SfBarGauge.UpdatePeak: {ex.Message}"); }
    }

    private void UpdatePeakCore()
    {
        double peak = PeakValue;
        bool show = !double.IsNaN(peak);
        bool shown = _gauge.MarkerPointers.Contains(_peak);
        if (show)
        {
            _peak.Value = Clamped(peak);
            if (!shown) _gauge.MarkerPointers.Add(_peak);
        }
        else if (shown)
        {
            _gauge.MarkerPointers.Remove(_peak);
        }
    }

    private double Clamped(double v)
    {
        if (double.IsNaN(v)) return MinValue;
        double max = MaxValue > MinValue ? MaxValue : MinValue + 1;
        return Math.Clamp(v, MinValue, max);
    }
}
