using System.Collections;
using Syncfusion.Maui.Charts;

namespace GTScan.Controls;

/// <summary>
/// Shared pieces for the Syncfusion.Maui.Charts time charts (Live Data RPM chart, log / datalog
/// charts, Dashboard graph tiles): the faint dark styling, limit bands from <see cref="PidLimits"/>,
/// and one way to read and zoom. A finger drag either reads every line at that moment (trackball,
/// "Read") or draws a box to zoom into ("Zoom", which also pans); pinch zoom always works and
/// Reset (or a double tap) goes back to the whole chart. Two modes, because a drag can't do both.
/// </summary>
public static class ChartKit
{
    public static ChartLineStyle Faint() => new() { Stroke = UiKit.Edge, StrokeWidth = 0.6 };

    public static ChartAxisLabelStyle Labels(string? format = null) => format is null
        ? new ChartAxisLabelStyle { TextColor = UiKit.Text2, FontSize = 10 }
        : new ChartAxisLabelStyle { TextColor = UiKit.Text2, FontSize = 10, LabelFormat = format };

    /// <summary>Amber and red bands (dashed edge, faint fill) for a reading's limits; nothing if it has none.</summary>
    public static void AddLimitBands(NumericalAxis axis, string? key)
    {
        var limit = PidLimits.For(key);
        if (limit is null) return;
        // ui1b: PlotBands is null until something assigns it (that null was the ui1 Live Data / Gauges crash).
        axis.PlotBands ??= new NumericalPlotBandCollection();
        foreach (var b in limit.Bands)
        {
            if (b.Level == LimitLevel.Ok) continue;
            var c = PidLimits.ColorOf(b.Level);
            axis.PlotBands.Add(new NumericalPlotBand
            {
                Start = b.From,
                End = b.To,
                Fill = c.WithAlpha(0.10f),
                Stroke = c.WithAlpha(0.8f),
                StrokeWidth = 1,
                StrokeDashArray = new DoubleCollection { 4, 3 },
            });
        }
    }

    /// <summary>Pinch zoom, double-tap reset and a trackball, starting in Read mode.</summary>
    public static void Interact(SfCartesianChart chart, bool allLines = true)
    {
        chart.ZoomPanBehavior = new ChartZoomPanBehavior
        {
            EnablePinchZooming = true,
            EnableDoubleTap = true,
            ZoomMode = ZoomMode.X,
            SelectionRectStroke = UiKit.Cyan,
            SelectionRectFill = UiKit.Cyan.WithAlpha(0.15f),
        };
        chart.TrackballBehavior = new ChartTrackballBehavior
        {
            ShowLine = true,
            ShowMarkers = true,
            DisplayMode = allLines ? LabelDisplayMode.FloatAllPoints : LabelDisplayMode.NearestPoint,
        };
        SetZoomMode(chart, false);
    }

    /// <summary>Read (drag = trackball) or Zoom (drag = selection box, and panning).</summary>
    public static void SetZoomMode(SfCartesianChart chart, bool zoom)
    {
        if (chart.ZoomPanBehavior is { } z)
        {
            z.EnableSelectionZooming = zoom;
            z.EnablePanning = zoom;
        }
        if (chart.TrackballBehavior is { } tb)
            tb.ActivationMode = zoom ? ChartTrackballActivationMode.LongPress : ChartTrackballActivationMode.TouchMove;
    }

    /// <summary>"Read / Zoom" and "Reset" for a chart; the chart is looked up on each tap (it may be rebuilt).</summary>
    public static View Toolbar(Func<IEnumerable<SfCartesianChart>> charts)
    {
        bool zoom = false;
        var mode = new Label { FontSize = 12, TextColor = UiKit.Cyan, Padding = new Thickness(8, 8), VerticalOptions = LayoutOptions.Center };
        var reset = new Label { Text = "↺ Reset", FontSize = 12, TextColor = UiKit.Cyan, Padding = new Thickness(8, 8), VerticalOptions = LayoutOptions.Center };
        void Show() => mode.Text = zoom ? "⬚ Zoom (drag a box)" : "☝ Read (drag)";
        Show();
        var modeTap = new TapGestureRecognizer();
        modeTap.Tapped += (_, _) =>
        {
            zoom = !zoom;
            Show();
            foreach (var c in charts()) SetZoomMode(c, zoom);
        };
        mode.GestureRecognizers.Add(modeTap);
        var resetTap = new TapGestureRecognizer();
        resetTap.Tapped += (_, _) =>
        {
            foreach (var c in charts())
                try { c.ZoomPanBehavior?.Reset(); } catch { /* nothing zoomed */ }
        };
        reset.GestureRecognizers.Add(resetTap);
        SemanticProperties.SetDescription(mode, "Switch between reading values and zooming");
        SemanticProperties.SetDescription(reset, "Reset zoom");
        return new HorizontalStackLayout { Spacing = 2, HorizontalOptions = LayoutOptions.End, Children = { mode, reset } };
    }
}

/// <summary>
/// One live line (Dashboard Graph tile): a FastLine over a collection of <see cref="ChartPoint"/>s
/// that the view model appends to, with the reading's limit bands. Fed by the poll or the DPID
/// high-speed stream; no animation, no trackball (the tile is tapped for its menu).
/// </summary>
public sealed class LiveLineChart : ContentView
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(LiveLineChart), null,
            propertyChanged: (b, _, n) => Safe(() => ((LiveLineChart)b)._series.ItemsSource = n));
    public static readonly BindableProperty MinValueProperty =
        BindableProperty.Create(nameof(MinValue), typeof(double), typeof(LiveLineChart), double.NaN,
            propertyChanged: (b, _, n) => Safe(() => ((LiveLineChart)b)._y.Minimum = (double)n));
    public static readonly BindableProperty MaxValueProperty =
        BindableProperty.Create(nameof(MaxValue), typeof(double), typeof(LiveLineChart), double.NaN,
            propertyChanged: (b, _, n) => Safe(() => ((LiveLineChart)b)._y.Maximum = (double)n));
    public static readonly BindableProperty LineColorProperty =
        BindableProperty.Create(nameof(LineColor), typeof(Color), typeof(LiveLineChart), Color.FromArgb("#00E5FF"),
            propertyChanged: (b, _, n) => Safe(() => ((LiveLineChart)b)._series.Fill = (Color)n));
    public static readonly BindableProperty LimitKeyProperty =
        BindableProperty.Create(nameof(LimitKey), typeof(string), typeof(LiveLineChart), null,
            propertyChanged: (b, _, n) => Safe(() =>
            {
                var c = (LiveLineChart)b;
                c._y.PlotBands?.Clear();
                ChartKit.AddLimitBands(c._y, n as string);
            }));

    // Display only: a chart must never throw back into a view model setter through its binding.
    private static void Safe(Action a)
    {
        try { a(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"LiveLineChart: {ex.Message}"); }
    }

    public IEnumerable? ItemsSource { get => (IEnumerable?)GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }
    public double MinValue { get => (double)GetValue(MinValueProperty); set => SetValue(MinValueProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public Color LineColor { get => (Color)GetValue(LineColorProperty); set => SetValue(LineColorProperty, value); }
    public string? LimitKey { get => (string?)GetValue(LimitKeyProperty); set => SetValue(LimitKeyProperty, value); }

    private readonly FastLineSeries _series;
    private readonly NumericalAxis _y;

    public LiveLineChart()
    {
        var chart = new SfCartesianChart { BackgroundColor = Colors.Transparent, InputTransparent = true };
        chart.XAxes.Add(new NumericalAxis { IsVisible = false, ShowMajorGridLines = false });
        _y = new NumericalAxis { MajorGridLineStyle = ChartKit.Faint(), AxisLineStyle = ChartKit.Faint(), LabelStyle = ChartKit.Labels() };
        chart.YAxes.Add(_y);
        _series = new FastLineSeries
        {
            XBindingPath = nameof(ChartPoint.Seconds),
            YBindingPath = nameof(ChartPoint.Value),
            Fill = LineColor,
            StrokeWidth = 2,
            EnableAnimation = false,
        };
        chart.Series.Add(_series);
        Content = chart;
        HeightRequest = 72;
    }
}
