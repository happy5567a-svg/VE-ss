using Syncfusion.Maui.Charts;

namespace GTScan.Controls;

/// <summary>
/// Syncfusion Charts (Essential Studio) time chart for logs: fast lines against seconds, pinch
/// zoom on the time axis, a trackball that shows every line's value at one time (drag in Read
/// mode), selection zoom and pan (Zoom mode, see <see cref="ChartKit"/>), the marks as labelled
/// vertical lines, and the limit bands (PidLimits) when the lines shown share one reading's limits.
/// Built in code like the RPM chart on Live data.
/// </summary>
public static class LogChart
{
    private static readonly string[] Palette = { "#00E5FF", "#FFB300", "#00E676", "#FF4081", "#B388FF", "#FF6E40", "#64FFDA", "#EEFF41" };

    public static Color ColorFor(int index) => Color.FromArgb(Palette[index % Palette.Length]);

    public static SfCartesianChart Build(IReadOnlyList<ChartLine> lines, IReadOnlyList<ChartMark> marks, IReadOnlyList<int>? colors = null)
    {
        var faint = new ChartLineStyle { Stroke = UiKit.Edge, StrokeWidth = 0.6 };
        var chart = new SfCartesianChart { BackgroundColor = Colors.Transparent };
        chart.XAxes.Add(new NumericalAxis
        {
            MajorGridLineStyle = faint,
            AxisLineStyle = faint,
            LabelStyle = new ChartAxisLabelStyle { TextColor = UiKit.Muted, FontSize = 9, LabelFormat = "0.#'s'" },
        });
        var y = new NumericalAxis
        {
            MajorGridLineStyle = faint,
            AxisLineStyle = faint,
            LabelStyle = new ChartAxisLabelStyle { TextColor = UiKit.Muted, FontSize = 9 },
        };
        // ui1: limit lines only when every line shown is the same reading's (e.g. one coolant line,
        // or the four trims); mixed units would put another reading's bands on the wrong scale.
        var limits = lines.Select(l => PidLimits.For(l.Name)).ToList();
        if (limits.Count > 0 && limits.All(l => l is not null) && limits.Select(l => l!.Unit).Distinct().Count() == 1
            && limits.Select(l => (l!.Min, l.Max)).Distinct().Count() == 1)
            ChartKit.AddLimitBands(y, limits[0]!.Key);
        chart.YAxes.Add(y);
        for (int i = 0; i < lines.Count; i++)
        {
            chart.Series.Add(new FastLineSeries
            {
                Label = lines[i].Name,
                ItemsSource = lines[i].Points,
                XBindingPath = nameof(ChartPoint.Seconds),
                YBindingPath = nameof(ChartPoint.Value),
                Fill = ColorFor(colors is not null && i < colors.Count ? colors[i] : i),
                StrokeWidth = 2,
                EnableAnimation = false,
            });
        }
        foreach (var m in marks)
        {
            chart.Annotations.Add(new VerticalLineAnnotation
            {
                X1 = m.Seconds,
                Text = m.Text,
                Stroke = UiKit.Warn,
                StrokeWidth = 1,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                LabelStyle = new ChartAnnotationLabelStyle { TextColor = UiKit.Warn, FontSize = 10 },
            });
        }
        // ui1: Read (drag = trackball over every line) / Zoom (drag a box, pan) with Reset; was pinch + pan + hold-to-read.
        ChartKit.Interact(chart);
        return chart;
    }
}
