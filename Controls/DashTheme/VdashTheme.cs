using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace GTScan.Controls.DashTheme;

// dashtheme1: the theme model and the reader for a "Virtual Dashboard" pack (.vgt gauges, .vdl
// screen layouts, .vrt graphs, .vmt RPM×MAP maps, .vtt tables). Plain .NET on purpose (colours are
// packed 0xAARRGGBB ints), so the renderer turns each one into a Color once, not per frame.

/// <summary>How a theme gauge is drawn. The numbers are the pack's own gauge_type values.</summary>
public enum ThemeGaugeForm
{
    Dial = 0,     // round dial with a needle
    Meter = 1,    // analog meter: a short fan with the pivot below (O2 sensors)
    Bar = 2,      // vertical or horizontal bar
    Digital = 3,  // number in a box
    Graph = 10,   // a trace of recent values (not a pack gauge type; the app's own graph tile)
}

/// <summary>A reading as the pack names it ("SAE.RPM") and the unit system it shows it in (0 metric, 1 English).</summary>
public sealed record ThemeParam(string Id, int UnitSystem)
{
    public bool English => UnitSystem == 1;
}

/// <summary>A coloured stretch of a scale, in the gauge's own units; Inner/Outer are percent of the radius (or bar width).</summary>
public sealed record ThemeBand(double From, double To, int Argb, double Inner, double Outer);

/// <summary>One text box on a gauge: where it sits (percent of the gauge), its printf-style format and colours.</summary>
public sealed record ThemeText(bool Active, double X, double Y, double W, double H, int HorzJust, int VertJust,
    string Format, int FontArgb, int BackArgb, bool Transparent, double FontSize)
{
    public static readonly ThemeText Off = new(false, 0, 0, 0, 0, 4, 4, "%s", unchecked((int)0xFFFFFFFF), unchecked((int)0xFF000000), true, 30);
}

public sealed record ThemeNeedle(bool Active, double Width, double Length, int Argb, int OutlineArgb);

public sealed record ThemeTicks(int Count, double Length, double Width, int Argb);

/// <summary>Everything one pack gauge says about its look.</summary>
public sealed class ThemeGaugeDef
{
    public ThemeParam Param { get; init; } = new("", 0);
    public ThemeGaugeForm Form { get; init; }
    public double Min { get; init; }
    public double Max { get; init; } = 100;
    public IReadOnlyList<ThemeBand> Bands { get; init; } = Array.Empty<ThemeBand>();
    public ThemeNeedle Needle { get; init; } = new(true, 30, 80, unchecked((int)0xFF808000), unchecked((int)0xFFFFFF00));
    public ThemeNeedle MinNeedle { get; init; } = new(false, 20, 75, 0, 0);
    public ThemeNeedle MaxNeedle { get; init; } = new(false, 20, 75, 0, 0);
    public ThemeNeedle AvgNeedle { get; init; } = new(false, 20, 75, 0, 0);
    public ThemeTicks Large { get; init; } = new(8, 15, 2, unchecked((int)0xFFFFFFFF));
    public ThemeTicks Medium { get; init; } = new(1, 10, 1, unchecked((int)0xFFFFFFFF));
    public ThemeTicks Small { get; init; } = new(1, 5, 1, unchecked((int)0xFFFFFFFF));
    public ThemeText TickLabels { get; init; } = ThemeText.Off;
    public ThemeText Title { get; init; } = ThemeText.Off;
    public ThemeText MultiplierText { get; init; } = ThemeText.Off;
    public ThemeText Units { get; init; } = ThemeText.Off;
    public ThemeText Value { get; init; } = ThemeText.Off;
    public ThemeText ValueMax { get; init; } = ThemeText.Off;
    public ThemeText ValueMin { get; init; } = ThemeText.Off;
    public ThemeText ValueAvg { get; init; } = ThemeText.Off;
    public double TickNumberRadius { get; init; } = 75;
    public int BackgroundArgb { get; init; } = unchecked((int)0xFF000000);
    public int FaceArgb { get; init; } = unchecked((int)0xFF404040);
    public int OutlineArgb { get; init; } = unchecked((int)0xFFE0E0E0);
    public double OutlineWidth { get; init; } = 2;
    public double Multiplier { get; init; } = 1;
    /// <summary>Degrees from the bottom of the dial, clockwise, where the scale starts (45 = bottom-left).</summary>
    public double ArcStart { get; init; } = 45;
    public double ArcSweep { get; init; } = 270;
    public double Margin { get; init; } = 10;
    public bool ShowPivot { get; init; } = true;
    public (double X, double Y, double W, double H) BarArea { get; init; } = (35, 5, 30, 90);
    public bool BarVertical { get; init; }
    public bool Reversed { get; init; }
    public double MeterCenterAngle { get; init; } = 90;
    public double MeterSweep { get; init; } = 90;
    public bool OuterBorder { get; init; }

    /// <summary>A copy with another reading's range and no bands: the look of this gauge for a reading the theme doesn't have.</summary>
    public ThemeGaugeDef Generic(double min, double max) => Clone(min, max, Array.Empty<ThemeBand>());

    public ThemeGaugeDef Clone(double min, double max, IReadOnlyList<ThemeBand> bands, ThemeGaugeForm? form = null) => new()
    {
        Param = Param, Form = form ?? Form, Min = min, Max = max, Bands = bands,
        Needle = Needle, MinNeedle = MinNeedle, MaxNeedle = MaxNeedle, AvgNeedle = AvgNeedle,
        Large = Large, Medium = Medium, Small = Small,
        TickLabels = TickLabels, Title = Title, MultiplierText = MultiplierText, Units = Units, Value = Value,
        ValueMax = ValueMax, ValueMin = ValueMin, ValueAvg = ValueAvg,
        TickNumberRadius = TickNumberRadius, BackgroundArgb = BackgroundArgb, FaceArgb = FaceArgb,
        OutlineArgb = OutlineArgb, OutlineWidth = OutlineWidth, Multiplier = Multiplier,
        ArcStart = ArcStart, ArcSweep = ArcSweep, Margin = Margin, ShowPivot = ShowPivot,
        BarArea = BarArea, BarVertical = BarVertical, Reversed = Reversed,
        MeterCenterAngle = MeterCenterAngle, MeterSweep = MeterSweep, OuterBorder = OuterBorder,
    };
}

public sealed record ThemeGraphLine(ThemeParam Param, double Min, double Max, bool AutoRange, int Argb, double Width);

/// <summary>A strip chart of up to eight readings over time.</summary>
public sealed class ThemeGraphDef
{
    public IReadOnlyList<ThemeGraphLine> Lines { get; init; } = Array.Empty<ThemeGraphLine>();
    public int BackgroundArgb { get; init; } = unchecked((int)0xFF000000);
    public int AreaArgb { get; init; } = unchecked((int)0xFF000000);
    public int AreaOutlineArgb { get; init; } = unchecked((int)0xFFFFFFFF);
    public (double X, double Y, double W, double H) Area { get; init; } = (20, 0, 60, 100);
    public int HGrid { get; init; } = 3;
    public int VGrid { get; init; } = 9;
    public int GridArgb { get; init; } = unchecked((int)0xFF404040);
}

/// <summary>An RPM × load map: each cell keeps the average of one reading while the engine sits in it.</summary>
public sealed class ThemeMapDef
{
    public ThemeParam Column { get; init; } = new("SAE.RPM", 0);
    public ThemeParam Row { get; init; } = new("SAE.MAP", 0);
    public ThemeParam Cell { get; init; } = new("SAE.SHRTFT1", 0);
    public int Columns { get; init; } = 19;
    public double ColumnMin { get; init; } = 400;
    public double ColumnMax { get; init; } = 8000;
    public double ColumnMultiplier { get; init; } = 1000;
    public string ColumnFormat { get; init; } = "%1.1f";
    public int Rows { get; init; } = 20;
    public double RowMin { get; init; }
    public double RowMax { get; init; } = 100;
    public double RowMultiplier { get; init; } = 1;
    public string RowFormat { get; init; } = "%g";
    public int BackgroundArgb { get; init; } = unchecked((int)0xFFFFFFFF);
    public int GridTextArgb { get; init; } = unchecked((int)0xFF000000);
    public int EmptyArgb { get; init; } = unchecked((int)0xFFFFFFFF);
    public int MinArgb { get; init; } = unchecked((int)0xFF00FF00);
    public int MidArgb { get; init; } = unchecked((int)0xFFFFFFFF);
    public int MaxArgb { get; init; } = unchecked((int)0xFFFF0000);
    public double MinValue { get; init; } = -10;
    public double MidValue { get; init; }
    public double MaxValue { get; init; } = 10;
    public string CellFormat { get; init; } = "%1.1f";
}

/// <summary>A list of readings: name, value, units, min, max (the pack's default table).</summary>
public sealed class ThemeTableDef
{
    public IReadOnlyList<ThemeParam> Params { get; init; } = Array.Empty<ThemeParam>();
}

/// <summary>One element placed on a screen, X/Y/W/H in percent of the screen.</summary>
public sealed record ThemeScreenItem(double X, double Y, double W, double H,
    ThemeGaugeDef? Gauge = null, ThemeGraphDef? Graph = null, ThemeMapDef? Map = null, ThemeTableDef? Table = null);

/// <summary>A whole screen from a .vdl layout.</summary>
public sealed record ThemeScreen(string Key, string Name, IReadOnlyList<ThemeScreenItem> Items);

/// <summary>A loaded theme pack.</summary>
public sealed class VdashTheme
{
    public string Name { get; init; } = "";
    /// <summary>Where it came from: "builtin:vdash1" or a folder path.</summary>
    public string Source { get; init; } = "";
    public bool BuiltIn { get; init; }
    /// <summary>Gauge templates (.vgt), keyed by "SAE.RPM|0".</summary>
    public IReadOnlyDictionary<string, ThemeGaugeDef> Gauges { get; init; } = new Dictionary<string, ThemeGaugeDef>();
    public IReadOnlyList<ThemeScreen> Screens { get; init; } = Array.Empty<ThemeScreen>();
    public IReadOnlyList<ThemeGraphDef> Graphs { get; init; } = Array.Empty<ThemeGraphDef>();
    public IReadOnlyList<ThemeMapDef> Maps { get; init; } = Array.Empty<ThemeMapDef>();
    public IReadOnlyList<ThemeTableDef> Tables { get; init; } = Array.Empty<ThemeTableDef>();
    /// <summary>Files that couldn't be read, with why (shown in the picker, never thrown).</summary>
    public IReadOnlyList<string> Problems { get; init; } = Array.Empty<string>();

    public static string GaugeKey(string id, int unitSystem) => $"{id.ToUpperInvariant()}|{unitSystem}";

    /// <summary>The template for a reading in a unit system, else the other unit system's, else one found on a screen.</summary>
    public ThemeGaugeDef? FindGauge(string id, int unitSystem = 0)
    {
        if (Gauges.TryGetValue(GaugeKey(id, unitSystem), out var g)) return g;
        if (Gauges.TryGetValue(GaugeKey(id, 1 - unitSystem), out g)) return g;
        foreach (var s in Screens)
            foreach (var i in s.Items)
                if (i.Gauge is { } sg && string.Equals(sg.Param.Id, id, StringComparison.OrdinalIgnoreCase)) return sg;
        return null;
    }

    /// <summary>The first gauge of a form, used for readings the theme has no gauge of its own for.</summary>
    public ThemeGaugeDef? FirstOfForm(ThemeGaugeForm form) =>
        Gauges.Values.Concat(Screens.SelectMany(s => s.Items).Select(i => i.Gauge).OfType<ThemeGaugeDef>())
            .FirstOrDefault(g => g.Form == form);
}

/// <summary>Reads pack files: plain XML, or XML zlib-compressed inside a PPEF/PPEC/PPEZ wrapper.</summary>
public static class VdashReader
{
    /// <summary>The XML text of a pack file, unwrapping a PPEF container if there is one.</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 4 && bytes[0] == (byte)'P' && bytes[1] == (byte)'P' && bytes[2] == (byte)'E' && bytes[3] == (byte)'F')
            return Encoding.UTF8.GetString(Unwrap(bytes));
        // Plain XML (UTF-8, maybe with a BOM).
        return Encoding.UTF8.GetString(bytes).TrimStart('﻿');
    }

    // PPEF: a 64-byte header, then PPEC chunks (64-byte header: big-endian uncompressed size at +8,
    // compressed size at +12, then a zlib stream), ending with PPEZ.
    private static byte[] Unwrap(byte[] b)
    {
        var output = new MemoryStream();
        int pos = 64;
        while (pos + 64 <= b.Length && b[pos] == (byte)'P' && b[pos + 1] == (byte)'P' && b[pos + 2] == (byte)'E' && b[pos + 3] == (byte)'C')
        {
            int raw = BigEndian(b, pos + 8);
            int packed = BigEndian(b, pos + 12);
            int start = pos + 64;
            if (packed <= 0 || start + packed > b.Length) packed = b.Length - start;
            using (var src = new MemoryStream(b, start, packed))
            using (var z = new ZLibStream(src, CompressionMode.Decompress))
            {
                var chunk = new MemoryStream(Math.Max(raw, 0));
                z.CopyTo(chunk);
                chunk.Position = 0;
                chunk.CopyTo(output);
            }
            pos = start + packed;
        }
        if (output.Length == 0) throw new InvalidDataException("PPEF file with no readable PPEC chunk.");
        return output.ToArray();
    }

    private static int BigEndian(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];

    /// <summary>
    /// Builds a theme from its files (relative path → bytes). Every file is tried on its own; one that
    /// won't parse is listed in <see cref="VdashTheme.Problems"/> and the rest still load.
    /// </summary>
    public static VdashTheme Load(string name, string source, bool builtIn, IEnumerable<(string Path, byte[] Bytes)> files)
    {
        var gauges = new Dictionary<string, ThemeGaugeDef>(StringComparer.OrdinalIgnoreCase);
        var screens = new List<ThemeScreen>();
        var graphs = new List<ThemeGraphDef>();
        var maps = new List<ThemeMapDef>();
        var tables = new List<ThemeTableDef>();
        var problems = new List<string>();

        foreach (var (path, bytes) in files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is not (".vgt" or ".vdl" or ".vrt" or ".vmt" or ".vtt")) continue;
            try
            {
                var root = XDocument.Parse(Decode(bytes)).Root ?? throw new InvalidDataException("empty file");
                switch (ext)
                {
                    case ".vgt":
                        if (root.Element("gauge_info") is { } gi)
                        {
                            var g = ParseGauge(gi);
                            gauges[VdashTheme.GaugeKey(g.Param.Id, g.Param.UnitSystem)] = g;
                        }
                        break;
                    case ".vrt":
                        if (root.Element("graph_info") is { } ri) graphs.Add(ParseGraph(ri));
                        break;
                    case ".vmt":
                        if (root.Element("map_info") is { } mi) maps.Add(ParseMap(mi));
                        break;
                    case ".vtt":
                        if (root.Element("table_info") is { } ti) tables.Add(ParseTable(ti));
                        break;
                    case ".vdl":
                        string key = Path.GetFileNameWithoutExtension(path);
                        screens.Add(new ThemeScreen(key, ScreenName(key), ParseLayout(root)));
                        break;
                }
            }
            catch (Exception ex)
            {
                problems.Add($"{path}: {ex.Message}");
            }
        }

        return new VdashTheme
        {
            Name = name, Source = source, BuiltIn = builtIn, Gauges = gauges,
            Screens = screens.OrderBy(s => ScreenOrder(s.Key)).ThenBy(s => s.Name).ToList(),
            Graphs = graphs, Maps = maps, Tables = tables, Problems = problems,
        };
    }

    // "metric_gauges" → "Metric gauges", "dashboard_c" → "Dashboard c".
    private static string ScreenName(string key)
    {
        string s = key.Replace('_', ' ').Replace('-', ' ').Trim();
        return s.Length == 0 ? "Screen" : char.ToUpperInvariant(s[0]) + s[1..];
    }

    private static int ScreenOrder(string key) => key.ToLowerInvariant() switch
    {
        var k when k.StartsWith("metric_gauges") => 0,
        var k when k.StartsWith("english_gauges") => 1,
        var k when k.StartsWith("dashboard") => 2,
        var k when k.StartsWith("metric_graphs") => 3,
        var k when k.StartsWith("english_graphs") => 4,
        _ => 5,
    };

    private static List<ThemeScreenItem> ParseLayout(XElement root)
    {
        var items = new List<ThemeScreenItem>();
        foreach (var layout in root.Elements("virtual_dashboard_layout"))
        {
            foreach (var e in layout.Elements())
            {
                var r = e.Element("rect_double");
                double x = Num(r, "x"), y = Num(r, "y"), w = Num(r, "width", 100), h = Num(r, "height", 100);
                switch (e.Name.LocalName)
                {
                    case "gauge" when e.Element("gauge_info") is { } gi:
                        items.Add(new ThemeScreenItem(x, y, w, h, Gauge: ParseGauge(gi)));
                        break;
                    case "graph" when e.Element("graph_info") is { } ri:
                        items.Add(new ThemeScreenItem(x, y, w, h, Graph: ParseGraph(ri)));
                        break;
                    case "map" when e.Element("map_info") is { } mi:
                        items.Add(new ThemeScreenItem(x, y, w, h, Map: ParseMap(mi)));
                        break;
                    case "table" when e.Element("table_info") is { } ti:
                        items.Add(new ThemeScreenItem(x, y, w, h, Table: ParseTable(ti)));
                        break;
                }
            }
        }
        return items;
    }

    public static ThemeGaugeDef ParseGauge(XElement g)
    {
        double min = Num(g, "range_minimum"), max = Num(g, "range_maximum", 100);
        if (max <= min) max = min + 1;
        var form = (int)Num(g, "gauge_type") switch
        {
            1 => ThemeGaugeForm.Meter,
            2 => ThemeGaugeForm.Bar,
            3 => ThemeGaugeForm.Digital,
            _ => ThemeGaugeForm.Dial,
        };

        var bands = new List<ThemeBand>();
        for (int i = 0; i < 8; i++)
        {
            if (g.Element($"color_band_{i}")?.Element("color_band") is not { } b || !Yes(b, "active")) continue;
            double from = Num(b, "range_minimum"), to = Num(b, "range_maximum");
            // Some packs leave a band's start as a stray percent (80 on a -10..10 scale): keep only
            // bands that lie on the gauge's own scale.
            from = Math.Max(from, min);
            to = Math.Min(to, max);
            if (to <= from) continue;
            bands.Add(new ThemeBand(from, to, Rgb(b.Element("color")), Num(b, "inner_width", 90), Num(b, "outer_width", 100)));
        }

        var bar = g.Element("bar_area")?.Element("rect");
        var param = Param(g.Element("parameter_info"));
        return new ThemeGaugeDef
        {
            Param = param,
            Form = form,
            Min = min,
            Max = max,
            Bands = bands,
            Needle = Needle(g.Element("gauge_needle_current"), true),
            MinNeedle = Needle(g.Element("gauge_needle_min"), false),
            MaxNeedle = Needle(g.Element("gauge_needle_max"), false),
            AvgNeedle = Needle(g.Element("gauge_needle_average"), false),
            Large = Ticks(g.Element("large_ticks"), 8, 15, 2),
            Medium = Ticks(g.Element("medium_ticks"), 1, 10, 1),
            Small = Ticks(g.Element("small_ticks"), 1, 5, 1),
            TickLabels = Text(g.Element("gauge_text_area_tick_labels")),
            Title = Text(g.Element("gauge_text_area_title")),
            MultiplierText = Text(g.Element("gauge_text_area_multiplier")),
            Units = Text(g.Element("gauge_text_area_units")),
            Value = Text(g.Element("gauge_text_area_value")),
            ValueMax = Text(g.Element("gauge_text_area_value_max")),
            ValueMin = Text(g.Element("gauge_text_area_value_min")),
            ValueAvg = Text(g.Element("gauge_text_area_value_average")),
            TickNumberRadius = Num(g, "tick_number_width", 75),
            BackgroundArgb = Rgb(g.Element("gauge_background_color"), unchecked((int)0xFF000000)),
            FaceArgb = Rgb(g.Element("gauge_face_color"), unchecked((int)0xFF404040)),
            OutlineArgb = Rgb(g.Element("gauge_outline_color"), unchecked((int)0xFFE0E0E0)),
            OutlineWidth = Num(g, "gauge_outline_width", 2),
            Multiplier = Math.Max(Num(g, "gauge_multiplier", 1), 1e-9),
            ArcStart = Num(g, "arc_start", 45),
            ArcSweep = Math.Clamp(Num(g, "arc_sweep", 270), 30, 359),
            Margin = Num(g, "margin", 10),
            ShowPivot = !No(g, "show_pivot"),
            BarArea = bar is null ? (35, 5, 30, 90) : (Num(bar, "x"), Num(bar, "y"), Num(bar, "width", 30), Num(bar, "height", 90)),
            BarVertical = (int)Num(g, "bar_orientation") == 1,
            Reversed = (int)Num(g, "direction") == 1,
            MeterCenterAngle = Num(g, "center_point_angle", 90),
            MeterSweep = Math.Clamp(Num(g, "analog_meter_sweep", 90), 20, 180),
            OuterBorder = Yes(g, "draw_outer_border"),
        };
    }

    public static ThemeGraphDef ParseGraph(XElement g)
    {
        var lines = new List<ThemeGraphLine>();
        for (int i = 0; i < 8; i++)
        {
            var p = Param(g.Element($"parameter_info_{i}"));
            if (string.IsNullOrWhiteSpace(p.Id)) continue;
            // line2d_parameter_info_N points back at parameter N; look it up by index, falling back to N.
            var li = g.Elements().Where(e => e.Name.LocalName.StartsWith("line2d_parameter_info_"))
                .Select(e => e.Element("parameter_info"))
                .FirstOrDefault(e => e is not null && (int)Num(e, "parameter_index", -1) == i)
                ?? g.Element($"line2d_parameter_info_{i}")?.Element("parameter_info");
            if (li is not null && No(li, "active")) continue;
            var axis = li?.Element("y_axis_info")?.Element("axis_info");
            double min = Num(axis, "range_minimum"), max = Num(axis, "range_maximum", 100);
            if (max <= min) max = min + 1;
            lines.Add(new ThemeGraphLine(p, min, max, Yes(axis, "auto_adjust_range"),
                Rgb(li?.Element("line_color"), DefaultLine(i)), Math.Max(1, Num(li, "line_width", 1))));
        }
        var area = g.Element("graph_area_percent_rect")?.Element("rect");
        var hg = g.Element("horizontal_grid_lines")?.Element("grid_line_info");
        var vg = g.Element("vertical_grid_lines")?.Element("grid_line_info");
        return new ThemeGraphDef
        {
            Lines = lines,
            BackgroundArgb = Rgb(g.Element("graph_background_color"), unchecked((int)0xFF000000)),
            AreaArgb = Rgb(g.Element("graph_area_color"), unchecked((int)0xFF000000)),
            AreaOutlineArgb = Rgb(g.Element("graph_area_outline_color"), unchecked((int)0xFFFFFFFF)),
            Area = area is null ? (20, 0, 60, 100) : (Num(area, "x"), Num(area, "y"), Num(area, "width", 60), Num(area, "height", 100)),
            HGrid = (int)Num(hg, "count", 3),
            VGrid = (int)Num(vg, "count", 9),
            GridArgb = Rgb(hg?.Element("color"), unchecked((int)0xFF404040)),
        };
    }

    private static int DefaultLine(int i) => i switch
    {
        0 => unchecked((int)0xFFFF0000), 1 => unchecked((int)0xFFFFFF00), 2 => unchecked((int)0xFF00FF00), 3 => unchecked((int)0xFF0000FF),
        _ => unchecked((int)0xFFFFFFFF),
    };

    public static ThemeMapDef ParseMap(XElement m) => new()
    {
        Column = Param(m.Element("column_pid")),
        Row = Param(m.Element("row_pid")),
        Cell = Param(m.Element("cell_value_pid")),
        Columns = Math.Clamp((int)Num(m, "column_count", 19), 1, 64),
        ColumnMin = Num(m, "column_minimum_range", 400),
        ColumnMax = Num(m, "column_maximum_range", 8000),
        ColumnMultiplier = Math.Max(Num(m, "column_multiplier", 1), 1e-9),
        ColumnFormat = Str(m, "column_label_format_string", "%g"),
        Rows = Math.Clamp((int)Num(m, "row_count", 20), 1, 64),
        RowMin = Num(m, "row_minimum_range"),
        RowMax = Num(m, "row_maximum_range", 100),
        RowMultiplier = Math.Max(Num(m, "row_multiplier", 1), 1e-9),
        RowFormat = Str(m, "row_label_format_string", "%g"),
        BackgroundArgb = Rgb(m.Element("background_color"), unchecked((int)0xFFFFFFFF)),
        GridTextArgb = Rgb(m.Element("grid_text_color"), unchecked((int)0xFF000000)),
        EmptyArgb = Rgb(m.Element("empty_cell_color"), unchecked((int)0xFFFFFFFF)),
        MinArgb = Rgb(m.Element("minimum_value_color"), unchecked((int)0xFF00FF00)),
        MidArgb = Rgb(m.Element("median_value_color"), unchecked((int)0xFFFFFFFF)),
        MaxArgb = Rgb(m.Element("maximum_color"), unchecked((int)0xFFFF0000)),
        MinValue = Num(m, "minimum_value", -10),
        MidValue = Num(m, "median_value"),
        MaxValue = Num(m, "maximum_value", 10),
        CellFormat = Str(m, "cell_value_format_string", "%1.1f"),
    };

    public static ThemeTableDef ParseTable(XElement t) => new()
    {
        Params = t.Descendants("pid_array_item").Select(Param).Where(p => p.Id.Length > 0).ToList(),
    };

    private static ThemeParam Param(XElement? e)
    {
        var d = e?.Descendants("dashboard_parameter").FirstOrDefault() ?? e;
        return new ThemeParam((d?.Element("unique_id")?.Value ?? "").Trim(), (int)Num(d, "unit_system"));
    }

    private static ThemeNeedle Needle(XElement? e, bool defaultOn)
    {
        var n = e?.Element("needle_info");
        if (n is null) return new ThemeNeedle(defaultOn, 30, 80, unchecked((int)0xFF808000), unchecked((int)0xFFFFFF00));
        return new ThemeNeedle(Yes(n, "active"), Num(n, "width", 30), Num(n, "length", 80),
            Rgb(n.Element("color"), unchecked((int)0xFF808000)), Rgb(n.Element("outline_color"), unchecked((int)0xFFFFFF00)));
    }

    private static ThemeTicks Ticks(XElement? e, int count, double length, double width)
    {
        var t = e?.Element("tick_info");
        if (t is null) return new ThemeTicks(count, length, width, unchecked((int)0xFFFFFFFF));
        return new ThemeTicks(Math.Clamp((int)Num(t, "tick_count", count), 0, 100), Num(t, "tick_length", length),
            Num(t, "tick_width", width), Rgb(t.Element("tick_color"), unchecked((int)0xFFFFFFFF)));
    }

    private static ThemeText Text(XElement? e)
    {
        var t = e?.Element("dashboard_text_area");
        if (t is null) return ThemeText.Off;
        var r = t.Element("area")?.Element("rect");
        var font = t.Element("font_info")?.Element("dashboard_font");
        return new ThemeText(Yes(t, "active"), Num(r, "x"), Num(r, "y"), Num(r, "width", 50), Num(r, "height", 10),
            (int)Num(t, "horz_justification", 4), (int)Num(t, "vert_justification", 4),
            t.Element("format")?.Value ?? "%s",
            Rgb(font?.Element("font_color"), unchecked((int)0xFFFFFFFF)),
            Rgb(t.Element("background_color"), unchecked((int)0xFF000000)),
            !No(t, "transparent_background"),
            Num(font, "font_size", 30));
    }

    private static int Rgb(XElement? e, int fallback = unchecked((int)0xFFFFFFFF))
    {
        var c = e?.Element("color_rgb") ?? e;
        if (c?.Element("red") is null) return fallback;
        int r = Math.Clamp((int)Num(c, "red"), 0, 255), g = Math.Clamp((int)Num(c, "green"), 0, 255), b = Math.Clamp((int)Num(c, "blue"), 0, 255);
        return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
    }

    private static double Num(XElement? e, string name, double fallback = 0) =>
        e?.Element(name)?.Value is { } s && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static string Str(XElement? e, string name, string fallback) =>
        e?.Element(name)?.Value is { Length: > 0 } s ? s : fallback;

    private static bool Yes(XElement? e, string name) => string.Equals(e?.Element(name)?.Value?.Trim(), "yes", StringComparison.OrdinalIgnoreCase);
    private static bool No(XElement? e, string name) => string.Equals(e?.Element(name)?.Value?.Trim(), "no", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// printf-style formatting as the pack uses it ("%.0f", "%1.1f", "%g", "x%d", "Max: %.0f", "%s").
    /// Only the first conversion is filled; anything it doesn't understand is shown as written.
    /// </summary>
    public static string Printf(string format, double value, string text = "")
    {
        if (string.IsNullOrEmpty(format)) return value.ToString("0.##", CultureInfo.InvariantCulture);
        int i = format.IndexOf('%');
        while (i >= 0 && i + 1 < format.Length && format[i + 1] == '%') i = format.IndexOf('%', i + 2);
        if (i < 0) return format.Replace("%%", "%");
        int j = i + 1;
        while (j < format.Length && "-+ #0".IndexOf(format[j]) >= 0) j++;
        while (j < format.Length && char.IsDigit(format[j])) j++;
        int prec = -1;
        if (j < format.Length && format[j] == '.')
        {
            int k = ++j;
            while (j < format.Length && char.IsDigit(format[j])) j++;
            prec = j > k ? int.Parse(format[k..j], CultureInfo.InvariantCulture) : 0;
        }
        if (j >= format.Length) return format;
        char conv = format[j];
        string body = conv switch
        {
            'f' or 'F' => value.ToString("F" + (prec < 0 ? 6 : prec), CultureInfo.InvariantCulture),
            'd' or 'i' or 'u' => Math.Round(value).ToString("0", CultureInfo.InvariantCulture),
            'g' or 'G' => value.ToString(prec > 0 ? "G" + prec : "0.######", CultureInfo.InvariantCulture),
            'e' or 'E' => value.ToString(prec < 0 ? "E" : "E" + prec, CultureInfo.InvariantCulture),
            's' => text,
            _ => format.Substring(i, j - i + 1),
        };
        return (format[..i] + body + format[(j + 1)..]).Replace("%%", "%");
    }
}
