using Syncfusion.Maui.Toolkit.SparkCharts;

namespace GTScan.Controls;

/// <summary>
/// ui2: one small trend line per row (Unknown PIDs logger, ECM data list, O2 sensors, Hub mini chart),
/// on the Syncfusion spark chart. There is no Syncfusion.Maui.Sparkline 35.1.x package on nuget, so this
/// is the Toolkit's SfSparkLineChart (Syncfusion.Maui.Toolkit, already referenced). Replaces the hand-drawn
/// SparklineView. Callers keep their own history and hand over a new array at most about twice a second.
/// </summary>
public static class SparkKit
{
    public static SfSparkLineChart Make(double height = 28, Color? stroke = null, double min = double.NaN, double max = double.NaN)
    {
        var s = new SfSparkLineChart
        {
            HeightRequest = height,
            Stroke = stroke ?? UiKit.Cyan,
            StrokeWidth = 1.5,
            ShowMarkers = false,
            Padding = new Thickness(2),
            InputTransparent = true,
        };
        if (!double.IsNaN(min)) s.MinimumYValue = min;
        if (!double.IsNaN(max)) s.MaximumYValue = max;
        return s;
    }

    /// <summary>A spark line in a grid cell, bound to the row's <paramref name="path"/> (an array of numbers).</summary>
    public static DataTemplate CellTemplate(string path) => new(() =>
    {
        var s = Make(26);
        s.Margin = new Thickness(4, 4);
        s.SetBinding(SfSparkChart.ItemsSourceProperty, path);
        return s;
    });
}

/// <summary>
/// A rolling history for one spark line: Add every reading, and Snapshot hands back a new array no more
/// often than every <c>minMs</c> (so the chart redraws about twice a second, not on every read).
/// </summary>
public sealed class SparkHistory
{
    private readonly int _capacity;
    private readonly int _minMs;
    private readonly Queue<double> _values = new();
    private long _lastTick;
    private bool _dirty;

    public SparkHistory(int capacity = 60, int minMs = 500)
    {
        _capacity = capacity;
        _minMs = minMs;
    }

    public void Add(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return;
        _values.Enqueue(v);
        while (_values.Count > _capacity) _values.Dequeue();
        _dirty = true;
    }

    public void Clear() { _values.Clear(); _dirty = true; }

    /// <summary>The values to draw, or null when nothing changed or it's too soon since the last one.</summary>
    public double[]? Snapshot(bool force = false)
    {
        long now = Environment.TickCount64;
        if (!_dirty || (!force && now - _lastTick < _minMs)) return null;
        _lastTick = now;
        _dirty = false;
        return _values.ToArray();
    }
}
