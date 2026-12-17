using System.Globalization;
using Syncfusion.Maui.Toolkit.Charts;

namespace GTScan.Controls;

/// <summary>
/// Draws a whole table in one GraphicsView: index headers, coloured cells, values and a
/// selection outline (one Label per cell was slow on the 17x17 throttle table).
/// Used by a bin's table page (Table and Compare tabs) and the hex editor's "View as table".
/// </summary>
public sealed class HeatTableDrawable : IDrawable
{
    private const float CellH = 22f, Gap = 1f, CharW = 7f, PadW = 12f;
    private static readonly Microsoft.Maui.Graphics.Font Mono = new("monospace");
    private int _rows, _cols;
    private string[] _text = Array.Empty<string>();
    private Color[] _fill = Array.Empty<Color>();
    private float _cellW, _headW;

    public (int R, int C)? Selected { get; set; }

    /// <summary>
    /// ui2: logged operating points drawn over the cells as dots, at fractional cell positions
    /// (R 0..rows-1 down, C 0..cols-1 across). Null or empty draws nothing. Display only.
    /// </summary>
    public IReadOnlyList<(double R, double C, Color Color)>? Points { get; set; }

    public double Width => _headW + Gap + _cols * (_cellW + Gap);
    public double Height => CellH + Gap + _rows * (CellH + Gap);

    public string Text(int r, int c) => _text[r * _cols + c];

    /// <summary>Sets the cells; <paramref name="colour"/> maps each value to its fill.</summary>
    public void Set(int rows, int cols, string[] text, double[] vals, Func<double, Color> colour)
    {
        _rows = rows; _cols = cols; _text = text;
        _fill = vals.Select(colour).ToArray();
        int chars = Math.Max(text.Length == 0 ? 1 : text.Max(t => t.Length), Math.Max(cols - 1, 1).ToString(CultureInfo.InvariantCulture).Length);
        _cellW = Math.Max(34f, chars * CharW + PadW);
        _headW = Math.Max(30f, Math.Max(rows - 1, 1).ToString(CultureInfo.InvariantCulture).Length * CharW + PadW);
    }

    public (int R, int C)? CellAt(Point p)
    {
        if (p.X < _headW || p.Y < CellH) return null;
        int c = (int)Math.Floor((p.X - _headW - Gap) / (_cellW + Gap));
        int r = (int)Math.Floor((p.Y - CellH - Gap) / (CellH + Gap));
        return r >= 0 && r < _rows && c >= 0 && c < _cols ? (r, c) : null;
    }

    public void Draw(ICanvas canvas, RectF dirty)
    {
        canvas.Font = Mono;
        canvas.FontSize = 11;
        // Headers: column indexes in cyan along the top, row indexes in blue down the side.
        canvas.FillColor = UiKit.Card;
        canvas.FillRectangle(0, 0, (float)Width, CellH);
        canvas.FillRectangle(0, 0, _headW, (float)Height);
        canvas.FontColor = UiKit.Cyan;
        canvas.DrawString("r\\c", 0, 0, _headW, CellH, HorizontalAlignment.Center, VerticalAlignment.Center);
        for (int c = 0; c < _cols; c++)
            canvas.DrawString(c.ToString(CultureInfo.InvariantCulture), X(c), 0, _cellW, CellH, HorizontalAlignment.Center, VerticalAlignment.Center);
        canvas.FontColor = UiKit.Accent;
        for (int r = 0; r < _rows; r++)
            canvas.DrawString(r.ToString(CultureInfo.InvariantCulture), 0, Y(r), _headW, CellH, HorizontalAlignment.Center, VerticalAlignment.Center);

        for (int r = 0; r < _rows; r++)
        {
            for (int c = 0; c < _cols; c++)
            {
                int i = r * _cols + c;
                if (i >= _fill.Length) break;
                canvas.FillColor = _fill[i];
                canvas.FillRectangle(X(c), Y(r), _cellW, CellH);
                canvas.FontColor = HeatSchemes.TextOn(_fill[i]);
                canvas.DrawString(_text[i], X(c), Y(r), _cellW, CellH, HorizontalAlignment.Center, VerticalAlignment.Center);
            }
        }

        if (Points is { Count: > 0 } pts)
        {
            // Centre of cell (r, c) is X(c) + cellW/2; fractions sit between the centres.
            canvas.StrokeColor = Colors.Black.WithAlpha(0.6f);
            canvas.StrokeSize = 0.8f;
            foreach (var (r, c, color) in pts)
            {
                float x = X(0) + _cellW / 2 + (float)c * (_cellW + Gap);
                float y = Y(0) + CellH / 2 + (float)r * (CellH + Gap);
                canvas.FillColor = color;
                canvas.FillCircle(x, y, 3f);
                canvas.DrawCircle(x, y, 3f);
            }
        }

        if (Selected is { } s && s.R < _rows && s.C < _cols)
        {
            canvas.StrokeColor = Colors.White;
            canvas.StrokeSize = 2;
            canvas.DrawRectangle(X(s.C) + 1, Y(s.R) + 1, _cellW - 2, CellH - 2);
        }
    }

    private float X(int c) => _headW + Gap + c * (_cellW + Gap);
    private float Y(int r) => CellH + Gap + r * (CellH + Gap);
}

/// <summary>
/// A map as a 3D surface: drag to rotate, pinch to zoom, tap near a point to pick that cell.
/// Quads are painted back to front, coloured by value on the chosen heat scheme.
/// </summary>
public sealed class SurfaceView : GraphicsView, IDrawable
{
    private int _rows, _cols;
    private double[] _vals = Array.Empty<double>();
    private double _min, _max;
    private Func<double, Color> _colour = _ => Colors.Gray;
    private double _yaw = -0.7, _pitch = 0.55, _zoom = 1;
    private double _panYaw, _panPitch;
    private (float X, float Y)[] _proj = Array.Empty<(float, float)>();

    public (int R, int C)? Selected { get; set; }

    /// <summary>Raised with the cell nearest a tap.</summary>
    public event Action<int, int>? CellTapped;

    public SurfaceView()
    {
        Drawable = this;
        BackgroundColor = Colors.Transparent;
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, e) =>
        {
            if (e.StatusType == GestureStatus.Started) { _panYaw = _yaw; _panPitch = _pitch; }
            else if (e.StatusType == GestureStatus.Running)
            {
                _yaw = _panYaw + e.TotalX * 0.01;
                _pitch = Math.Clamp(_panPitch + e.TotalY * 0.01, 0.05, 1.5);
                Invalidate();
            }
        };
        var pinch = new PinchGestureRecognizer();
        pinch.PinchUpdated += (_, e) =>
        {
            if (e.Status == GestureStatus.Running) { _zoom = Math.Clamp(_zoom * e.Scale, 0.4, 4); Invalidate(); }
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, e) =>
        {
            if (e.GetPosition(this) is not { } p || _proj.Length == 0) return;
            int best = -1;
            double bestD = 28 * 28;
            for (int i = 0; i < _proj.Length; i++)
            {
                double dx = _proj[i].X - p.X, dy = _proj[i].Y - p.Y, d = dx * dx + dy * dy;
                if (d < bestD) { bestD = d; best = i; }
            }
            if (best < 0) return;
            Selected = (best / _cols, best % _cols);
            Invalidate();
            CellTapped?.Invoke(best / _cols, best % _cols);
        };
        GestureRecognizers.Add(pan);
        GestureRecognizers.Add(pinch);
        GestureRecognizers.Add(tap);
    }

    public void Set(int rows, int cols, double[] vals, Func<double, Color> colour)
    {
        _rows = rows; _cols = cols; _vals = vals; _colour = colour;
        _min = vals.Length == 0 ? 0 : vals.Min();
        _max = vals.Length == 0 ? 1 : vals.Max();
        Invalidate();
    }

    public void ResetView() { _yaw = -0.7; _pitch = 0.55; _zoom = 1; Invalidate(); }

    // Unit cube: x across columns, z down rows, y up by value; rotate by yaw then pitch.
    private (double X, double Y, double Depth) Point3(int r, int c)
    {
        double x = _cols <= 1 ? 0 : (double)c / (_cols - 1) - 0.5;
        double z = _rows <= 1 ? 0 : (double)r / (_rows - 1) - 0.5;
        double y = ((_vals[r * _cols + c] - _min) / Math.Max(1e-9, _max - _min) - 0.5) * 0.6;
        double cy = Math.Cos(_yaw), sy = Math.Sin(_yaw);
        double x1 = x * cy - z * sy, z1 = x * sy + z * cy;
        double cp = Math.Cos(_pitch), sp = Math.Sin(_pitch);
        double y2 = y * cp - z1 * sp, z2 = y * sp + z1 * cp;
        return (x1, y2, z2);
    }

    public void Draw(ICanvas canvas, RectF rect)
    {
        if (_rows < 2 || _cols < 2 || _vals.Length < _rows * _cols) return;
        float scale = (float)(Math.Min(rect.Width, rect.Height) * 0.95 * _zoom);
        float cx = rect.Center.X, cy = rect.Center.Y;
        var pts = new (double X, double Y, double D)[_rows * _cols];
        _proj = new (float, float)[pts.Length];
        for (int r = 0; r < _rows; r++)
            for (int c = 0; c < _cols; c++)
            {
                int i = r * _cols + c;
                pts[i] = Point3(r, c);
                _proj[i] = (cx + (float)pts[i].X * scale, cy - (float)pts[i].Y * scale);
            }

        // Painter's order: farthest quad first (larger depth is nearer the viewer here).
        var quads = new List<(int I, double D)>((_rows - 1) * (_cols - 1));
        for (int r = 0; r < _rows - 1; r++)
            for (int c = 0; c < _cols - 1; c++)
            {
                int i = r * _cols + c;
                quads.Add((i, pts[i].D + pts[i + 1].D + pts[i + _cols].D + pts[i + _cols + 1].D));
            }
        quads.Sort((a, b) => a.D.CompareTo(b.D));

        canvas.StrokeSize = 0.6f;
        canvas.StrokeColor = Color.FromRgba(0, 0, 0, 0.45f);
        foreach (var (i, _) in quads)
        {
            int[] k = { i, i + 1, i + _cols + 1, i + _cols };
            var path = new PathF();
            path.MoveTo(_proj[k[0]].X, _proj[k[0]].Y);
            for (int j = 1; j < 4; j++) path.LineTo(_proj[k[j]].X, _proj[k[j]].Y);
            path.Close();
            canvas.FillColor = _colour((_vals[k[0]] + _vals[k[1]] + _vals[k[2]] + _vals[k[3]]) / 4);
            canvas.FillPath(path);
            canvas.DrawPath(path);
        }

        if (Selected is { } s && s.R < _rows && s.C < _cols)
        {
            var p = _proj[s.R * _cols + s.C];
            canvas.FillColor = Colors.White;
            canvas.FillCircle(p.X, p.Y, 5);
            canvas.StrokeColor = Colors.Black;
            canvas.StrokeSize = 1.5f;
            canvas.DrawCircle(p.X, p.Y, 5);
        }

        canvas.FontColor = UiKit.Muted;
        canvas.FontSize = 10;
        canvas.DrawString("drag to rotate · pinch to zoom · tap a point", rect.X + 4, rect.Bottom - 16, rect.Width - 8, 14, HorizontalAlignment.Left, VerticalAlignment.Center);
    }
}

/// <summary>A map as lines: one per row (X = column) or one per column (X = row).</summary>
public static class MapChart
{
    public sealed record Pt(double X, double Y);

    public static SfCartesianChart Build(int rows, int cols, double[] vals, bool byRow, string scheme)
    {
        var faint = new ChartLineStyle { Stroke = UiKit.Edge, StrokeWidth = 0.6 };
        var labels = new ChartAxisLabelStyle { TextColor = UiKit.Muted, FontSize = 9 };
        var chart = new SfCartesianChart { BackgroundColor = Colors.Transparent, HeightRequest = 360 };
        chart.XAxes.Add(new NumericalAxis
        {
            Title = new ChartAxisTitle { Text = byRow ? "column" : "row", TextColor = UiKit.Muted, FontSize = 10 },
            MajorGridLineStyle = faint, LabelStyle = labels, AxisLineStyle = faint, Interval = 1,
        });
        chart.YAxes.Add(new NumericalAxis { MajorGridLineStyle = faint, LabelStyle = labels, AxisLineStyle = faint });
        int lines = byRow ? rows : cols, points = byRow ? cols : rows;
        for (int l = 0; l < lines; l++)
        {
            var data = new List<Pt>(points);
            for (int p = 0; p < points; p++)
            {
                int i = byRow ? l * cols + p : p * cols + l;
                if (i < vals.Length) data.Add(new Pt(p, vals[i]));
            }
            chart.Series.Add(new LineSeries
            {
                ItemsSource = data,
                XBindingPath = nameof(Pt.X),
                YBindingPath = nameof(Pt.Y),
                Label = (byRow ? "Row " : "Col ") + l.ToString(CultureInfo.InvariantCulture),
                Fill = HeatSchemes.At(scheme, lines <= 1 ? 0.5 : (double)l / (lines - 1)),
                StrokeWidth = 1.6,
                EnableAnimation = false,
            });
        }
        chart.TrackballBehavior = new ChartTrackballBehavior { ShowLine = true, ShowMarkers = true };
        return chart;
    }
}
