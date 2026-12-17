using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using System.Collections.ObjectModel;
using GTScan.Models;
using Syncfusion.Maui.Gauges;

namespace GTScan.Controls;

/// <summary>
/// Syncfusion radial dial with the same bindable properties (and defaults) as
/// <see cref="RadialGaugeView"/>, so XAML can swap one for the other. Built in code:
/// one 270 degree axis, amber/red zones from the limits, a range bar and a needle that
/// glide to each reading, a peak marker and a centre readout.
/// </summary>
public class SfDialGauge : ContentView
{
    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(double), typeof(SfDialGauge), 0.0,
            propertyChanged: (b, _, _) => ((SfDialGauge)b).UpdateValue());

    public static readonly BindableProperty MinValueProperty =
        BindableProperty.Create(nameof(MinValue), typeof(double), typeof(SfDialGauge), 0.0, propertyChanged: Rebuild);

    public static readonly BindableProperty MaxValueProperty =
        BindableProperty.Create(nameof(MaxValue), typeof(double), typeof(SfDialGauge), 100.0, propertyChanged: Rebuild);

    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(SfDialGauge), string.Empty,
            propertyChanged: (b, _, n) => ((SfDialGauge)b)._titleLabel.Text = (string)n);

    public static readonly BindableProperty UnitProperty =
        BindableProperty.Create(nameof(Unit), typeof(string), typeof(SfDialGauge), string.Empty,
            propertyChanged: (b, _, n) => ((SfDialGauge)b)._unitLabel.Text = (string)n);

    public static readonly BindableProperty PrimaryColorProperty =
        BindableProperty.Create(nameof(PrimaryColor), typeof(Color), typeof(SfDialGauge), Color.FromArgb("#00E5FF"),
            propertyChanged: Rebuild);

    public static readonly BindableProperty WarningThresholdProperty =
        BindableProperty.Create(nameof(WarningThreshold), typeof(double), typeof(SfDialGauge), double.MaxValue, propertyChanged: Rebuild);

    public static readonly BindableProperty DangerThresholdProperty =
        BindableProperty.Create(nameof(DangerThreshold), typeof(double), typeof(SfDialGauge), double.MaxValue, propertyChanged: Rebuild);

    public static readonly BindableProperty PeakValueProperty =
        BindableProperty.Create(nameof(PeakValue), typeof(double), typeof(SfDialGauge), double.NaN,
            propertyChanged: (b, _, _) => ((SfDialGauge)b).UpdatePeak());

    // Arc length in degrees, centred on the bottom gap: 270 (default) for the round dial,
    // 180 for the wide half-gauge that replaces SweepGaugeView.
    public static readonly BindableProperty SweepAngleProperty =
        BindableProperty.Create(nameof(SweepAngle), typeof(double), typeof(SfDialGauge), 270.0, propertyChanged: Rebuild);

    // Major intervals on the scale; 0 picks a round step automatically (as SweepGaugeView's
    // MajorTickCount, which defaulted to 8).
    public static readonly BindableProperty MajorTickCountProperty =
        BindableProperty.Create(nameof(MajorTickCount), typeof(int), typeof(SfDialGauge), 0, propertyChanged: Rebuild);

    public double SweepAngle
    {
        get => (double)GetValue(SweepAngleProperty);
        set => SetValue(SweepAngleProperty, value);
    }

    public int MajorTickCount
    {
        get => (int)GetValue(MajorTickCountProperty);
        set => SetValue(MajorTickCountProperty, value);
    }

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

    // ---- Step 7: colour and style options (defaults keep the step 2 look) ----

    public static readonly BindableProperty ColorModeProperty =
        BindableProperty.Create(nameof(ColorMode), typeof(GaugeColorMode), typeof(SfDialGauge), GaugeColorMode.Zones, propertyChanged: Rebuild);
    public static readonly BindableProperty SchemeProperty =
        BindableProperty.Create(nameof(Scheme), typeof(GaugeScheme), typeof(SfDialGauge), GaugeScheme.Mono, propertyChanged: Rebuild);
    public static readonly BindableProperty ShowNeedleProperty =
        BindableProperty.Create(nameof(ShowNeedle), typeof(bool), typeof(SfDialGauge), true, propertyChanged: Rebuild);
    public static readonly BindableProperty ShowBarProperty =
        BindableProperty.Create(nameof(ShowBar), typeof(bool), typeof(SfDialGauge), true, propertyChanged: Rebuild);
    public static readonly BindableProperty ShowScaleProperty =
        BindableProperty.Create(nameof(ShowScale), typeof(bool), typeof(SfDialGauge), true, propertyChanged: Rebuild);
    public static readonly BindableProperty SegmentsProperty =
        BindableProperty.Create(nameof(Segments), typeof(int), typeof(SfDialGauge), 0, propertyChanged: Rebuild);
    public static readonly BindableProperty BigReadoutProperty =
        BindableProperty.Create(nameof(BigReadout), typeof(bool), typeof(SfDialGauge), false, propertyChanged: Rebuild);
    public static readonly BindableProperty ArcWidthProperty =
        BindableProperty.Create(nameof(ArcWidth), typeof(double), typeof(SfDialGauge), 0.09, propertyChanged: Rebuild);

    /// <summary>Zones (default), Solid accent, or Gradient by <see cref="Scheme"/>.</summary>
    public GaugeColorMode ColorMode { get => (GaugeColorMode)GetValue(ColorModeProperty); set => SetValue(ColorModeProperty, value); }
    /// <summary>Colour scheme used in Gradient mode (Throttle, Heat, Boost, Voltage, Mono).</summary>
    public GaugeScheme Scheme { get => (GaugeScheme)GetValue(SchemeProperty); set => SetValue(SchemeProperty, value); }
    public bool ShowNeedle { get => (bool)GetValue(ShowNeedleProperty); set => SetValue(ShowNeedleProperty, value); }
    /// <summary>The coloured fill arc from Min to the value.</summary>
    public bool ShowBar { get => (bool)GetValue(ShowBarProperty); set => SetValue(ShowBarProperty, value); }
    /// <summary>Ticks and scale numbers.</summary>
    public bool ShowScale { get => (bool)GetValue(ShowScaleProperty); set => SetValue(ShowScaleProperty, value); }
    /// <summary>Above 0: the arc is drawn as this many LED segments that light up to the value.</summary>
    public int Segments { get => (int)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    /// <summary>Big number in the centre of the dial instead of the small readout at the bottom.</summary>
    public bool BigReadout { get => (bool)GetValue(BigReadoutProperty); set => SetValue(BigReadoutProperty, value); }
    /// <summary>Arc thickness as a factor of the radius (0.09 default, about 0.05 for a thin ring).</summary>
    public double ArcWidth { get => (double)GetValue(ArcWidthProperty); set => SetValue(ArcWidthProperty, value); }

    // ---- ui1: shared limits, temperature bands, twin needle, value / max readout ----

    public static readonly BindableProperty LimitKeyProperty =
        BindableProperty.Create(nameof(LimitKey), typeof(string), typeof(SfDialGauge), null, propertyChanged: Rebuild);
    public static readonly BindableProperty ShowBandsProperty =
        BindableProperty.Create(nameof(ShowBands), typeof(bool), typeof(SfDialGauge), false, propertyChanged: Rebuild);
    public static readonly BindableProperty SecondValueProperty =
        BindableProperty.Create(nameof(SecondValue), typeof(double), typeof(SfDialGauge), double.NaN,
            propertyChanged: (b, _, _) => ((SfDialGauge)b).UpdateSecond());
    public static readonly BindableProperty ReadoutOfMaxProperty =
        BindableProperty.Create(nameof(ReadoutOfMax), typeof(bool), typeof(SfDialGauge), false, propertyChanged: Rebuild);

    /// <summary>A live key in <see cref="PidLimits"/>: zones, bands and segment colours come from its green / amber / red bands.</summary>
    public string? LimitKey { get => (string?)GetValue(LimitKeyProperty); set => SetValue(LimitKeyProperty, value); }
    /// <summary>Temperature bands: every band (green too) drawn round the scale, the needle reads against them.</summary>
    public bool ShowBands { get => (bool)GetValue(ShowBandsProperty); set => SetValue(ShowBandsProperty, value); }
    /// <summary>Twin needle: the second (target or session max) needle's value; NaN hides it.</summary>
    public double SecondValue { get => (double)GetValue(SecondValueProperty); set => SetValue(SecondValueProperty, value); }
    /// <summary>Centre text "value / max" (gradient ring).</summary>
    public bool ReadoutOfMax { get => (bool)GetValue(ReadoutOfMaxProperty); set => SetValue(ReadoutOfMaxProperty, value); }

    private PidLimit? Limit => PidLimits.For(LimitKey);

    private static readonly Color Red = Color.FromArgb("#FF1744");
    private static readonly Color Amber = Color.FromArgb("#FFB300");
    private static readonly Color AmberZone = Amber.WithAlpha(0.45f);
    private static readonly Color RedZone = Red.WithAlpha(0.6f);

    // ui1: no glide per reading (live polling animated every update, which stuttered);
    // the one-shot start-up sweep turns animation on for its own legs.
    private const double GlideMs = 0;
    private const double SweepLegMs = 450;
    private const double BarWidth = 0.09;   // axis line, zones and range bar share this (factor of radius)

    private readonly RadialAxis _axis;
    private readonly RadialRange _amberRange;
    private readonly RadialRange _redRange;
    private readonly RangePointer _bar;
    private readonly NeedlePointer _needle;
    private readonly NeedlePointer _second;
    private readonly ShapePointer _peak;
    private readonly Label _valueLabel;
    private readonly Label _unitLabel;
    private readonly Label _titleLabel;
    private readonly GaugeAnnotation _readout;
    private readonly List<RadialRange> _segments = new();
    private bool _sweeping;

    public SfDialGauge()
    {
        Color edge = UiKit.Edge;

        _amberRange = new RadialRange { Fill = AmberZone, StartWidth = BarWidth, EndWidth = BarWidth, WidthUnit = SizeUnit.Factor };
        _redRange = new RadialRange { Fill = RedZone, StartWidth = BarWidth, EndWidth = BarWidth, WidthUnit = SizeUnit.Factor };

        _bar = new RangePointer
        {
            PointerWidth = BarWidth,
            WidthUnit = SizeUnit.Factor,
            CornerStyle = CornerStyle.BothCurve,
            EnableAnimation = false,
            AnimationDuration = GlideMs,
        };

        _needle = new NeedlePointer
        {
            NeedleLength = 0.68,
            NeedleLengthUnit = SizeUnit.Factor,
            NeedleStartWidth = 1,
            NeedleEndWidth = 3,
            TailLength = 0.12,
            TailLengthUnit = SizeUnit.Factor,
            TailWidth = 3,
            KnobRadius = 0.08,
            KnobSizeUnit = SizeUnit.Factor,
            KnobFill = UiKit.Card,
            KnobStroke = edge,
            KnobStrokeThickness = 1.5,
            EnableAnimation = false,
            AnimationDuration = GlideMs,
        };

        // Twin needle: thinner and dimmer, drawn under the main needle.
        _second = new NeedlePointer
        {
            NeedleLength = 0.6,
            NeedleLengthUnit = SizeUnit.Factor,
            NeedleStartWidth = 1,
            NeedleEndWidth = 2,
            NeedleFill = UiKit.Text.WithAlpha(0.75f),
            KnobRadius = 0,
            EnableAnimation = false,
        };

        _peak = new ShapePointer
        {
            ShapeType = ShapeType.InvertedTriangle,
            ShapeHeight = 7,
            ShapeWidth = 7,
            Fill = UiKit.Text,
        };

        _axis = new RadialAxis
        {
            // 0 deg is three o'clock, clockwise: 135 = bottom-left, 45 = bottom-right.
            StartAngle = 135,
            EndAngle = 45,
            RadiusFactor = 0.95,
            CanScaleToFit = false,
            LabelOffset = 4,
            MinorTicksPerInterval = 1,
            AxisLineStyle = new RadialLineStyle { Fill = edge, Thickness = BarWidth, ThicknessUnit = SizeUnit.Factor },
            AxisLabelStyle = new GaugeLabelStyle { FontSize = 8, TextColor = UiKit.Muted },
            MajorTickStyle = new RadialTickStyle { Stroke = UiKit.Muted, Length = 0.06, LengthUnit = SizeUnit.Factor, StrokeThickness = 1.2 },
            MinorTickStyle = new RadialTickStyle { Stroke = UiKit.Muted.WithAlpha(0.5f), Length = 0.03, LengthUnit = SizeUnit.Factor, StrokeThickness = 1 },
        };
        _axis.Pointers.Add(_bar);
        _axis.Pointers.Add(_needle);

        _valueLabel = new Label { TextColor = UiKit.Text, FontAttributes = FontAttributes.Bold, FontSize = 18, HorizontalTextAlignment = TextAlignment.Center };
        _unitLabel = new Label { TextColor = UiKit.Text2, FontSize = 10, HorizontalTextAlignment = TextAlignment.Center };
        _titleLabel = new Label { TextColor = UiKit.Muted, FontSize = 11, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.NoWrap };

        // Readout sits in the open gap at the bottom of the dial, like the old gauge.
        _readout = new GaugeAnnotation
        {
            DirectionUnit = AnnotationDirection.Angle,
            DirectionValue = 90,
            PositionFactor = 0.45,
            Content = new VerticalStackLayout { Spacing = 0, Children = { _valueLabel, _unitLabel, _titleLabel } },
        };
        _axis.Annotations.Add(_readout);

        var gauge = new SfRadialGauge { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
        gauge.Axes.Add(_axis);
        Content = gauge;

        HeightRequest = 180;
        WidthRequest = 180;

        RebuildAxis();
    }

    /// <summary>Runs the pointers up to Max and back to the current reading once (~900 ms).</summary>
    public async Task SweepAsync()
    {
        if (_sweeping) return;
        _sweeping = true;
        try
        {
            SetGlide(SweepLegMs);
            _bar.Value = MaxValue;
            _needle.Value = MaxValue;
            await Task.Delay((int)SweepLegMs);
            double back = Clamped(Value);
            _bar.Value = back;
            _needle.Value = back;
            await Task.Delay((int)SweepLegMs);
        }
        finally
        {
            SetGlide(GlideMs);
            _sweeping = false;
            UpdateValue();
        }
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        double size = Math.Min(width, height);
        if (size <= 0) return;
        // Text follows the dial's size (cluster dials, Dashboard sizes and the gauge size
        // setting), so nothing overflows when a dial grows or shrinks.
        // "value/max" is about twice as long, so it gets a smaller big number.
        _valueLabel.FontSize = Math.Clamp(size * (BigReadout ? (ReadoutOfMax ? 0.12 : 0.2) : 0.125), 10, 56);
        _unitLabel.FontSize = Math.Clamp(size * 0.065, 7, 18);
        _titleLabel.FontSize = Math.Clamp(size * 0.07, 7, 18);
        _axis.AxisLabelStyle.FontSize = Math.Clamp(size * 0.05, 7, 13);
        _axis.ShowLabels = ShowScale && size >= 130;
    }

    private static void Rebuild(BindableObject bindable, object oldValue, object newValue)
    {
        // Display only: a gauge must never throw back into a view model setter through its binding.
        try { ((SfDialGauge)bindable).RebuildAxis(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"SfDialGauge.RebuildAxis: {ex.Message}"); }
    }

    private void RebuildAxis()
    {
        double min = MinValue;
        double max = MaxValue > min ? MaxValue : min + 1;
        _axis.Minimum = min;
        _axis.Maximum = max;
        _axis.Interval = MajorTickCount > 0 ? (max - min) / MajorTickCount : NiceInterval(max - min);

        // Arc centred on the bottom: 270 -> 135..45 (bottom-left to bottom-right), 180 -> 180..0.
        double sweep = Math.Clamp(SweepAngle, 90, 340);
        double start = 90 + (360 - sweep) / 2;
        _axis.StartAngle = start;
        _axis.EndAngle = (start + sweep) % 360;
        bool half = sweep < 270;
        // A half gauge scales up to fill its wide box and keeps the readout inside the arc,
        // just above the centre; the round dial has it in the open gap at the bottom.
        _axis.CanScaleToFit = half;
        _readout.DirectionValue = half ? 270 : 90;
        _readout.PositionFactor = BigReadout ? 0 : half ? 0.3 : 0.45;

        // Style: arc width, which pointers are drawn, ticks and scale numbers.
        double arc = Math.Clamp(ArcWidth, 0.02, 0.25);
        _axis.AxisLineStyle.Thickness = arc;
        _bar.PointerWidth = arc;
        _amberRange.StartWidth = _amberRange.EndWidth = arc;
        _redRange.StartWidth = _redRange.EndWidth = arc;
        _axis.ShowTicks = ShowScale;
        if (!ShowScale) _axis.ShowLabels = false;
        bool led = Segments > 0;
        var limit = Limit;
        SetPointer(_bar, ShowBar && !led);
        SetPointer(_needle, ShowNeedle);

        // Gradient mode paints the fill arc with the scheme's stops along the scale.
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

        _axis.Ranges.Clear();
        _segments.Clear();
        if (led)
        {
            // LED arc: equal segments with small gaps, lit up to the value in UpdateValue.
            int n = Math.Clamp(Segments, 4, 60);
            double step = (max - min) / n;
            for (int i = 0; i < n; i++)
            {
                var seg = new RadialRange
                {
                    StartValue = min + i * step + step * 0.12,
                    EndValue = min + (i + 1) * step - step * 0.12,
                    StartWidth = arc * 1.6, EndWidth = arc * 1.6, WidthUnit = SizeUnit.Factor,
                    Fill = UiKit.Edge,
                };
                _segments.Add(seg);
                _axis.Ranges.Add(seg);
            }
        }
        else if (limit is not null && (ShowBands || ColorMode == GaugeColorMode.Zones))
        {
            // Shared bands: Temperature bands draws them all, thick; Zones draws the amber and
            // red ones on the arc (the old zones, now with the low-side faults too).
            foreach (var b in PidLimits.Clip(limit, min, max))
            {
                if (!ShowBands && b.Level == LimitLevel.Ok) continue;
                double w = ShowBands ? arc * 1.4 : arc;
                _axis.Ranges.Add(new RadialRange
                {
                    StartValue = b.From, EndValue = b.To, StartWidth = w, EndWidth = w, WidthUnit = SizeUnit.Factor,
                    Fill = PidLimits.ColorOf(b.Level).WithAlpha(ShowBands ? 0.9f : b.Level == LimitLevel.Fault ? 0.6f : 0.45f),
                });
            }
            hasDanger = false;   // the bands replace the old red zone
        }
        else if (ColorMode == GaugeColorMode.Zones && hasWarn)
        {
            _amberRange.StartValue = Math.Max(WarningThreshold, min);
            _amberRange.EndValue = hasDanger ? Math.Max(DangerThreshold, min) : max;
            _axis.Ranges.Add(_amberRange);
        }
        if (!led && ColorMode == GaugeColorMode.Zones && hasDanger)
        {
            _redRange.StartValue = Math.Max(DangerThreshold, min);
            _redRange.EndValue = max;
            _axis.Ranges.Add(_redRange);
        }

        UpdateValue();
        UpdatePeak();
        UpdateSecond();
    }

    private void UpdateSecond()
    {
        try
        {
            double s = SecondValue;
            bool show = !double.IsNaN(s);
            bool shown = _axis.Pointers.Contains(_second);
            if (show)
            {
                _second.Value = Clamped(s);
                if (!shown) _axis.Pointers.Insert(0, _second);
            }
            else if (shown) _axis.Pointers.Remove(_second);
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"SfDialGauge.UpdateSecond: {ex.Message}"); }
    }

    private void UpdateValue()
    {
        try { UpdateValueCore(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"SfDialGauge.UpdateValue: {ex.Message}"); }
    }

    private void UpdateValueCore()
    {
        double v = Clamped(Value);

        Color c = ColorAt(v);
        _bar.Fill = c;
        _needle.NeedleFill = c;
        _needle.TailFill = c;

        if (_segments.Count > 0)
        {
            foreach (var seg in _segments)
            {
                double mid = (seg.StartValue + seg.EndValue) / 2;
                seg.Fill = mid <= v ? ColorAt(mid) : UiKit.Edge;
            }
        }

        string fmt = MaxValue >= 100 ? "0" : "0.0";
        _valueLabel.Text = ReadoutOfMax
            ? $"{v.ToString(fmt, CultureInfo.InvariantCulture)}/{MaxValue.ToString(fmt, CultureInfo.InvariantCulture)}"
            : v.ToString(fmt, CultureInfo.InvariantCulture);

        if (_sweeping) return;   // the sweep puts the pointers back on the live value when it ends
        _bar.Value = v;
        _needle.Value = v;
    }

    // Zones: amber/red past the limits (the step 2 look). Solid: the accent. Gradient: the scheme at this value.
    private Color ColorAt(double v)
    {
        double min = MinValue, max = MaxValue > min ? MaxValue : min + 1;
        var limit = Limit;
        return ColorMode switch
        {
            GaugeColorMode.Gradient => GaugeSchemes.At(Scheme, (v - min) / (max - min), PrimaryColor),
            GaugeColorMode.Solid => PrimaryColor,
            // Segmented ring: each segment wears its band's colour; pointers stay accent while OK.
            _ when limit is not null => _segments.Count > 0 || limit.LevelAt(v) != LimitLevel.Ok ? limit.ColorAt(v) : PrimaryColor,
            _ => v >= DangerThreshold ? Red : v >= WarningThreshold ? Amber : PrimaryColor,
        };
    }

    private void SetPointer(RadialPointer pointer, bool show)
    {
        bool shown = _axis.Pointers.Contains(pointer);
        if (show && !shown) _axis.Pointers.Insert(0, pointer);
        else if (!show && shown) _axis.Pointers.Remove(pointer);
    }

    private void UpdatePeak()
    {
        try { UpdatePeakCore(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"SfDialGauge.UpdatePeak: {ex.Message}"); }
    }

    private void UpdatePeakCore()
    {
        double peak = PeakValue;
        bool show = !double.IsNaN(peak);
        bool shown = _axis.Pointers.Contains(_peak);
        if (show)
        {
            _peak.Value = Clamped(peak);
            if (!shown) _axis.Pointers.Add(_peak);
        }
        else if (shown)
        {
            _axis.Pointers.Remove(_peak);
        }
    }

    private void SetGlide(double ms)
    {
        _bar.EnableAnimation = _needle.EnableAnimation = ms > 0;
        _bar.AnimationDuration = ms;
        _needle.AnimationDuration = ms;
    }

    private double Clamped(double v)
    {
        if (double.IsNaN(v)) return MinValue;
        double max = MaxValue > MinValue ? MaxValue : MinValue + 1;
        return Math.Clamp(v, MinValue, max);
    }

    // About four to seven labels: steps of 1, 2, 2.5 or 5 times a power of ten.
    private static double NiceInterval(double range)
    {
        double raw = range / 5;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double n = raw / mag;
        double step = n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10;
        return step * mag;
    }
}
