using GTScan.Controls.DashTheme;
using GTScan.Models;
using GTScan.Services;

namespace GTScan.Controls;

/// <summary>
/// dashtheme1: one screen of a gauge theme pack (a .vdl layout) laid out as the pack places it, in
/// percent of the screen: gauges (ThemedGauge with the pack's own definition), strip graphs, RPM × load
/// maps and the value table. The Dashboard feeds it each live sample through <see cref="Push"/>; it asks
/// the Dashboard for nothing but the readings in <see cref="Keys"/>.
/// </summary>
public sealed class ThemeScreenView : AbsoluteLayout
{
    private readonly List<(ThemedGauge Gauge, ThemePid Pid, bool English)> _gauges = new();
    private readonly List<ThemeGraphView> _graphs = new();
    private readonly List<ThemeMapView> _maps = new();
    private readonly List<ThemeTableView> _tables = new();
    private readonly HashSet<string> _keys = new(StringComparer.OrdinalIgnoreCase);

    public ThemeScreenView() => BackgroundColor = Colors.Black;

    /// <summary>The live keys this screen shows (pack readings GT Scan has no source for are left out).</summary>
    public IReadOnlySet<string> Keys => _keys;

    /// <summary>Pack readings on this screen with no GT Scan source (normally none).</summary>
    public List<string> Unmapped { get; } = new();

    public ThemeScreen? Screen { get; private set; }

    public void Show(VdashTheme theme, ThemeScreen screen)
    {
        Screen = screen;
        Children.Clear();
        _gauges.Clear(); _graphs.Clear(); _maps.Clear(); _tables.Clear(); _keys.Clear(); Unmapped.Clear();
        int index = 0;
        foreach (var item in screen.Items)
        {
            View? view = null;
            if (item.Gauge is { } def) view = MakeGauge(theme, screen, def, index);
            else if (item.Graph is { } graph) view = Track(new ThemeGraphView(graph), graph.Lines.Select(l => l.Param));
            else if (item.Map is { } map) view = Track(new ThemeMapView(map), new[] { map.Column, map.Row, map.Cell });
            else if (item.Table is { } table) view = Track(new ThemeTableView(table), table.Params);
            index++;
            if (view is null) continue;
            SetLayoutBounds((BindableObject)view, new Rect(item.X / 100, item.Y / 100, Math.Max(item.W, 1) / 100, Math.Max(item.H, 1) / 100));
            SetLayoutFlags((BindableObject)view, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.All);
            Children.Add(view);
        }
    }

    private View? MakeGauge(VdashTheme theme, ThemeScreen screen, ThemeGaugeDef def, int index)
    {
        var pid = DashThemeService.ForSae(def.Param.Id);
        if (pid is null) { Unmapped.Add(def.Param.Id); return null; }
        _keys.Add(pid.LiveKey);
        bool english = def.Param.English;
        // The pack's O2 voltage gauges run 0..100 (hundredths of a volt); shown here in volts.
        bool volts = pid.Unit == "V" && def.Max > 5;
        var shown = volts ? def.Clone(def.Min / 100, def.Max / 100, def.Bands.Select(b => b with { From = b.From / 100, To = b.To / 100 }).ToList()) : def;
        var g = new ThemedGauge
        {
            ThemeDef = shown, Form = shown.Form, MinValue = shown.Min, MaxValue = shown.Max,
            Vertical = shown.BarVertical, Title = pid.Name, Unit = english ? pid.EnglishUnit : pid.Unit,
            ThemeKey = pid.LiveKey, Decimals = volts ? pid.Decimals : -1,
            GaugeId = $"vdash.{theme.Name}.{screen.Key}.{index}", EditOnLongPress = true,
        };
        _gauges.Add((g, pid, english));
        return g;
    }

    private View Track(View view, IEnumerable<ThemeParam> ps)
    {
        foreach (var p in ps)
        {
            if (string.IsNullOrWhiteSpace(p.Id)) continue;
            if (DashThemeService.ForSae(p.Id) is { } pid) _keys.Add(pid.LiveKey);
            else if (!Unmapped.Contains(p.Id)) Unmapped.Add(p.Id);
        }
        switch (view)
        {
            case ThemeGraphView g: _graphs.Add(g); break;
            case ThemeMapView m: _maps.Add(m); break;
            case ThemeTableView t: _tables.Add(t); break;
        }
        return view;
    }

    /// <summary>A reading from a sample: the stream / extra value first, else the dashboard catalog's selector.</summary>
    public static double? Read(LiveSample s, string key)
    {
        if (s.Fast is { } fast && fast.TryGetValue(key, out var f)) return f;
        try { return LiveParameterCatalog.ByKey(key)?.Selector(s); }
        catch { return null; }
    }

    /// <summary>The value of a pack reading in the pack's unit system (English packs get °F, mph, inHg, lb/min).</summary>
    public static double? ReadAs(LiveSample s, ThemeParam p)
    {
        var pid = DashThemeService.ForSae(p.Id);
        if (pid is null || Read(s, pid.LiveKey) is not { } v) return null;
        return p.English ? pid.ToEnglish(v) : v;
    }

    public void Push(LiveSample sample)
    {
        foreach (var (g, pid, english) in _gauges)
        {
            if (Read(sample, pid.LiveKey) is not { } v) continue;
            g.Value = english ? pid.ToEnglish(v) : v;
        }
        foreach (var g in _graphs) g.Push(sample);
        foreach (var m in _maps) m.Push(sample);
        foreach (var t in _tables) t.Push(sample);
    }
}

/// <summary>A pack strip graph: up to eight readings, each on its own scale, over the last 30 s.</summary>
public sealed class ThemeGraphView : GraphicsView, IDrawable
{
    private const int WindowMs = 30_000;
    private readonly ThemeGraphDef _def;
    private readonly Queue<(long T, double?[] V)> _trace = new();
    private readonly double[] _lo, _hi;
    private readonly Color[] _colours;
    private readonly Color _bg, _area, _outline, _grid;
    private readonly string[] _names, _units;
    private bool _queued;

    public ThemeGraphView(ThemeGraphDef def)
    {
        _def = def;
        Drawable = this;
        static Color C(int a) => Color.FromUint(unchecked((uint)a));
        _colours = def.Lines.Select(l => C(l.Argb)).ToArray();
        _bg = C(def.BackgroundArgb); _area = C(def.AreaArgb); _outline = C(def.AreaOutlineArgb); _grid = C(def.GridArgb).WithAlpha(0.6f);
        _lo = def.Lines.Select(l => l.Min).ToArray();
        _hi = def.Lines.Select(l => l.Max).ToArray();
        _names = def.Lines.Select(l => DashThemeService.ForSae(l.Param.Id)?.Name ?? l.Param.Id).ToArray();
        _units = def.Lines.Select(l => DashThemeService.ForSae(l.Param.Id) is { } p ? (l.Param.English ? p.EnglishUnit : p.Unit) : "").ToArray();
    }

    public void Push(LiveSample s)
    {
        var v = _def.Lines.Select(l => ThemeScreenView.ReadAs(s, l.Param)).ToArray();
        long now = Environment.TickCount64;
        _trace.Enqueue((now, v));
        while (_trace.Count > 0 && now - _trace.Peek().T > WindowMs) _trace.Dequeue();
        for (int i = 0; i < v.Length; i++)
        {
            if (v[i] is not { } x || !_def.Lines[i].AutoRange) continue;
            if (x < _lo[i]) _lo[i] = x;
            if (x > _hi[i]) _hi[i] = x;
        }
        // Redraws at most about 20 times a second, however fast the readings come.
        if (_queued) return;
        _queued = true;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), () => { _queued = false; Invalidate(); });
    }

    public void Draw(ICanvas c, RectF rect)
    {
        c.Antialias = true;
        c.FillColor = _bg;
        c.FillRectangle(rect);
        var a = _def.Area;
        var area = new RectF(rect.X + rect.Width * (float)a.X / 100, rect.Y + rect.Height * (float)a.Y / 100 + 2,
            rect.Width * (float)a.W / 100, rect.Height * (float)a.H / 100 - 4);
        c.FillColor = _area;
        c.FillRectangle(area);
        c.StrokeColor = _grid;
        c.StrokeSize = 1;
        for (int i = 1; i <= _def.HGrid; i++) { float y = area.Y + area.Height * i / (_def.HGrid + 1); c.DrawLine(area.X, y, area.Right, y); }
        for (int i = 1; i <= _def.VGrid; i++) { float x = area.X + area.Width * i / (_def.VGrid + 1); c.DrawLine(x, area.Y, x, area.Bottom); }
        c.StrokeColor = _outline;
        c.DrawRectangle(area);

        long now = Environment.TickCount64;
        var last = new double?[_def.Lines.Count];
        for (int i = 0; i < _def.Lines.Count; i++)
        {
            var path = new PathF();
            bool open = false;
            double range = Math.Max(_hi[i] - _lo[i], 1e-9);
            foreach (var (t, vs) in _trace)
            {
                if (vs[i] is not { } v) { open = false; continue; }
                last[i] = v;
                float x = area.Right - area.Width * (float)((now - t) / (double)WindowMs);
                float y = area.Bottom - area.Height * (float)Math.Clamp((v - _lo[i]) / range, 0, 1);
                if (!open) { path.MoveTo(x, y); open = true; } else path.LineTo(x, y);
            }
            c.StrokeColor = _colours[i];
            c.StrokeSize = Math.Max(1.2f, (float)_def.Lines[i].Width * 1.4f);
            c.StrokeLineJoin = LineJoin.Round;
            c.DrawPath(path);
        }

        // Left: each reading's name and value in its line colour; right: its scale.
        int n = Math.Max(1, _def.Lines.Count);
        float rowH = rect.Height / n, fs = Math.Clamp(rowH * 0.32f, 7, 15);
        c.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        for (int i = 0; i < _def.Lines.Count; i++)
        {
            float y = rect.Y + rowH * i;
            c.FontColor = _colours[i];
            c.FontSize = fs;
            c.DrawString(_names[i], rect.X + 4, y, area.X - rect.X - 6, rowH * 0.5f, HorizontalAlignment.Left, VerticalAlignment.Bottom);
            string val = last[i] is { } v ? v.ToString(Math.Abs(_hi[i] - _lo[i]) < 5 ? "0.00" : "0.#", System.Globalization.CultureInfo.InvariantCulture) + " " + _units[i] : "--";
            c.DrawString(val, rect.X + 4, y + rowH * 0.5f, area.X - rect.X - 6, rowH * 0.5f, HorizontalAlignment.Left, VerticalAlignment.Top);
            c.FontSize = fs * 0.85f;
            c.DrawString($"{_lo[i]:0.##} – {_hi[i]:0.##}", area.Right + 4, y, rect.Right - area.Right - 6, rowH, HorizontalAlignment.Left, VerticalAlignment.Center);
        }
    }
}

/// <summary>
/// A pack map: columns by one reading (RPM), rows by another (MAP), each cell the running average of a
/// third (trim, spark, load) while the engine sat in it, coloured min → median → max. The current cell is outlined.
/// </summary>
public sealed class ThemeMapView : GraphicsView, IDrawable
{
    private readonly ThemeMapDef _def;
    private readonly double[,] _sum;
    private readonly int[,] _count;
    private int _col = -1, _row = -1;
    private readonly Color _bg, _text, _empty, _min, _mid, _max;
    private readonly string _title;
    private bool _queued;

    public ThemeMapView(ThemeMapDef def)
    {
        _def = def;
        Drawable = this;
        _sum = new double[def.Columns, def.Rows];
        _count = new int[def.Columns, def.Rows];
        static Color C(int a) => Color.FromUint(unchecked((uint)a));
        _bg = C(def.BackgroundArgb); _text = C(def.GridTextArgb); _empty = C(def.EmptyArgb);
        _min = C(def.MinArgb); _mid = C(def.MidArgb); _max = C(def.MaxArgb);
        var cell = DashThemeService.ForSae(def.Cell.Id);
        _title = $"{cell?.Name ?? def.Cell.Id} by {DashThemeService.ForSae(def.Column.Id)?.Name ?? def.Column.Id} × {DashThemeService.ForSae(def.Row.Id)?.Name ?? def.Row.Id}";
        var tap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        tap.Tapped += (_, _) => Clear();
        GestureRecognizers.Add(tap);
    }

    /// <summary>Empties every cell (double-tap the map).</summary>
    public void Clear()
    {
        Array.Clear(_sum);
        Array.Clear(_count);
        Invalidate();
    }

    public void Push(LiveSample s)
    {
        if (ThemeScreenView.ReadAs(s, _def.Column) is not { } x || ThemeScreenView.ReadAs(s, _def.Row) is not { } y) return;
        int col = Index(x, _def.ColumnMin, _def.ColumnMax, _def.Columns);
        int row = Index(y, _def.RowMin, _def.RowMax, _def.Rows);
        _col = col; _row = row;
        if (ThemeScreenView.ReadAs(s, _def.Cell) is { } v)
        {
            _sum[col, row] += v;
            _count[col, row]++;
        }
        if (_queued) return;
        _queued = true;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(80), () => { _queued = false; Invalidate(); });
    }

    private static int Index(double v, double min, double max, int n) =>
        Math.Clamp((int)Math.Floor((v - min) / Math.Max(max - min, 1e-9) * n), 0, n - 1);

    private Color CellColour(double v)
    {
        if (v <= _def.MidValue)
        {
            double t = Math.Clamp((v - _def.MinValue) / Math.Max(_def.MidValue - _def.MinValue, 1e-9), 0, 1);
            return Mix(_min, _mid, t);
        }
        double u = Math.Clamp((v - _def.MidValue) / Math.Max(_def.MaxValue - _def.MidValue, 1e-9), 0, 1);
        return Mix(_mid, _max, u);
    }

    private static Color Mix(Color a, Color b, double t) =>
        Color.FromRgba(a.Red + (b.Red - a.Red) * t, a.Green + (b.Green - a.Green) * t, a.Blue + (b.Blue - a.Blue) * t, 1.0);

    public void Draw(ICanvas c, RectF rect)
    {
        c.Antialias = true;
        c.FillColor = _bg;
        c.FillRectangle(rect);
        float titleH = Math.Clamp(rect.Height * 0.08f, 10, 22);
        float labelW = Math.Clamp(rect.Width * 0.07f, 16, 40), labelH = Math.Clamp(rect.Height * 0.06f, 9, 18);
        var grid = new RectF(rect.X + labelW, rect.Y + titleH + labelH, rect.Width - labelW - 2, rect.Height - titleH - labelH - 2);
        float cw = grid.Width / _def.Columns, ch = grid.Height / _def.Rows;

        c.FontColor = _text;
        c.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        c.FontSize = titleH * 0.7f;
        c.DrawString(_title + "   (double-tap to clear)", rect.X + 4, rect.Y, rect.Width - 8, titleH, HorizontalAlignment.Left, VerticalAlignment.Center);

        c.Font = Microsoft.Maui.Graphics.Font.Default;
        float fs = Math.Clamp(Math.Min(cw * 0.36f, ch * 0.62f), 5, 12);
        c.FontSize = Math.Clamp(Math.Min(cw * 0.42f, labelH * 0.8f), 5, 12);
        int step = cw < 18 ? 2 : 1;
        for (int i = 0; i < _def.Columns; i += step)
        {
            double v = _def.ColumnMin + (_def.ColumnMax - _def.ColumnMin) * i / _def.Columns;
            c.DrawString(VdashReader.Printf(_def.ColumnFormat, v / _def.ColumnMultiplier), grid.X + cw * i, grid.Y - labelH, cw * step, labelH, HorizontalAlignment.Center, VerticalAlignment.Center);
        }
        c.FontSize = Math.Clamp(Math.Min(ch * 0.7f, labelW * 0.4f), 5, 12);
        int rstep = ch < 10 ? 2 : 1;
        for (int j = 0; j < _def.Rows; j += rstep)
        {
            double v = _def.RowMin + (_def.RowMax - _def.RowMin) * j / _def.Rows;
            c.DrawString(VdashReader.Printf(_def.RowFormat, v / _def.RowMultiplier), rect.X, grid.Y + ch * j, labelW - 2, ch * rstep, HorizontalAlignment.Right, VerticalAlignment.Center);
        }

        c.FontSize = fs;
        bool cellText = cw >= 20 && ch >= 9;
        for (int i = 0; i < _def.Columns; i++)
            for (int j = 0; j < _def.Rows; j++)
            {
                float x = grid.X + cw * i, y = grid.Y + ch * j;
                bool has = _count[i, j] > 0;
                double avg = has ? _sum[i, j] / _count[i, j] : 0;
                c.FillColor = has ? CellColour(avg) : _empty;
                c.FillRectangle(x, y, cw, ch);
                if (has && cellText)
                {
                    c.FontColor = _text;
                    c.DrawString(VdashReader.Printf(_def.CellFormat, avg), x, y, cw, ch, HorizontalAlignment.Center, VerticalAlignment.Center);
                }
            }
        c.StrokeColor = _text.WithAlpha(0.25f);
        c.StrokeSize = 0.6f;
        for (int i = 0; i <= _def.Columns; i++) c.DrawLine(grid.X + cw * i, grid.Y, grid.X + cw * i, grid.Bottom);
        for (int j = 0; j <= _def.Rows; j++) c.DrawLine(grid.X, grid.Y + ch * j, grid.Right, grid.Y + ch * j);
        if (_col >= 0 && _row >= 0)
        {
            c.StrokeColor = Colors.Black;
            c.StrokeSize = 2.5f;
            c.DrawRectangle(grid.X + cw * _col, grid.Y + ch * _row, cw, ch);
            c.StrokeColor = Colors.Yellow;
            c.StrokeSize = 1.2f;
            c.DrawRectangle(grid.X + cw * _col, grid.Y + ch * _row, cw, ch);
        }
    }
}

/// <summary>The pack's value table: name, value, units, min and max for each reading.</summary>
public sealed class ThemeTableView : GraphicsView, IDrawable
{
    private readonly ThemeTableDef _def;
    private readonly double?[] _now;
    private readonly double[] _min, _max;
    private bool _queued;

    public ThemeTableView(ThemeTableDef def)
    {
        _def = def;
        Drawable = this;
        _now = new double?[def.Params.Count];
        _min = Enumerable.Repeat(double.NaN, def.Params.Count).ToArray();
        _max = Enumerable.Repeat(double.NaN, def.Params.Count).ToArray();
    }

    public void Push(LiveSample s)
    {
        for (int i = 0; i < _def.Params.Count; i++)
        {
            if (ThemeScreenView.ReadAs(s, _def.Params[i]) is not { } v) continue;
            _now[i] = v;
            if (double.IsNaN(_min[i]) || v < _min[i]) _min[i] = v;
            if (double.IsNaN(_max[i]) || v > _max[i]) _max[i] = v;
        }
        if (_queued) return;
        _queued = true;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(120), () => { _queued = false; Invalidate(); });
    }

    public void Draw(ICanvas c, RectF rect)
    {
        c.FillColor = Colors.Black;
        c.FillRectangle(rect);
        int n = _def.Params.Count + 1;
        float rowH = rect.Height / n, fs = Math.Clamp(rowH * 0.6f, 6, 15);
        float[] cols = { 0f, 0.34f, 0.54f, 0.68f, 0.84f, 1f };
        string[] head = { "Name", "Value", "Units", "Min", "Max" };
        c.FontSize = fs;
        c.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        c.FillColor = Color.FromRgb(32, 32, 48);
        c.FillRectangle(rect.X, rect.Y, rect.Width, rowH);
        c.FontColor = Colors.White;
        for (int k = 0; k < head.Length; k++)
            c.DrawString(head[k], rect.X + rect.Width * cols[k] + 3, rect.Y, rect.Width * (cols[k + 1] - cols[k]) - 6, rowH, k == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment.Center);
        c.Font = Microsoft.Maui.Graphics.Font.Default;
        for (int i = 0; i < _def.Params.Count; i++)
        {
            var p = _def.Params[i];
            var pid = DashThemeService.ForSae(p.Id);
            float y = rect.Y + rowH * (i + 1);
            if (i % 2 == 1) { c.FillColor = Color.FromRgb(18, 18, 24); c.FillRectangle(rect.X, y, rect.Width, rowH); }
            string fmt = (pid?.Decimals ?? 0) switch { 2 => "0.00", 1 => "0.0", _ => "0" };
            string[] cells =
            {
                pid?.Name ?? p.Id,
                _now[i] is { } v ? v.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture) : "--",
                pid is null ? "" : p.English ? pid.EnglishUnit : pid.Unit,
                double.IsNaN(_min[i]) ? "" : _min[i].ToString(fmt, System.Globalization.CultureInfo.InvariantCulture),
                double.IsNaN(_max[i]) ? "" : _max[i].ToString(fmt, System.Globalization.CultureInfo.InvariantCulture),
            };
            for (int k = 0; k < cells.Length; k++)
            {
                c.FontColor = k == 1 ? Colors.Yellow : k >= 3 ? Color.FromRgb(176, 176, 176) : Colors.White;
                c.DrawString(cells[k], rect.X + rect.Width * cols[k] + 3, y, rect.Width * (cols[k + 1] - cols[k]) - 6, rowH, k == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment.Center);
            }
        }
    }
}
