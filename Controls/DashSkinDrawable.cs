using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Xml.Linq;
using GTScan.Core.DashSkin;
using Microsoft.Maui.Graphics.Platform;
using IImage = Microsoft.Maui.Graphics.IImage;

namespace GTScan.Controls;

/// <summary>
/// Draws one screen of a DashCommand skin with Microsoft.Maui.Graphics, at whatever size the view is,
/// so the vector parts (bezels, scales, text, needles) stay sharp at the phone's full resolution.
/// Coordinates in the skin are percent of the screen (0-100 on each axis).
///
/// Needles are placed on the printed scale they sit on (matched by centre), using that scale's own
/// numbers, so a needle reads what the dial says even where the skin's needle settings are off.
/// Static parts are drawn once into a cached bitmap; each frame only the live parts are redrawn.
/// </summary>
public sealed class DashSkinDrawable : IDrawable
{
    private sealed record Scale(Vector2 C, float Rx, float Ry, float A0, float Sweep, float V0, float V1);

    public DashSkinFile? Skin { get; set; }
    public string ScreenId { get; set; } = "";
    public IDashValueSource Values { get; set; } = new DemoValueSource();
    public DashSmoother Smoother { get; } = new();
    /// <summary>The skin's button actions (states, shown/hidden objects); null = only screen switching.</summary>
    public DashScript? Script { get; set; }

    private bool IsVisible(DashObject o) =>
        o.Text("object_id") is { Length: > 0 } id && Script?.VisibleOf(id) is { } v ? v : o.Visible;
    public bool CacheStatic { get; set; } = true;

    /// <summary>Button hit areas from the last frame (device units) → screen to switch to.</summary>
    public List<(RectF Area, string Target)> Buttons { get; } = new();

    private float _w, _h;
    private Matrix3x2 _m = Matrix3x2.Identity;
    private readonly List<Scale> _scales = new();
    private readonly Dictionary<XElement, IImage?> _images = new();
    private bool _dynamicPass;
    private IImage? _static;
    private (float W, float H, string Id) _staticKey;
    private DashScreen? _screen;

    public void Invalidate() { _static = null; _scales.Clear(); }

    public void Draw(ICanvas canvas, RectF dirty)
    {
        _screen = Skin?.Screen(ScreenId);
        canvas.FillColor = Colors.Black;
        canvas.FillRectangle(dirty);
        if (_screen is null) return;
        _w = dirty.Width; _h = dirty.Height;

        Buttons.Clear();
        bool cached = false;
        if (CacheStatic)
        {
            var key = (_w, _h, _screen.Id);
            if (_static is null || _staticKey != key) BuildStatic(key);
            if (_static is not null)
            {
                canvas.DrawImage(_static, 0, 0, _w, _h);
                cached = true;
            }
        }
        if (!cached) _scales.Clear();
        _dynamicPass = cached;
        _m = Matrix3x2.Identity;
        canvas.SaveState();
        DrawObject(canvas, _screen.Root, onlyDynamic: cached);
        canvas.RestoreState();
    }

    private void BuildStatic((float W, float H, string Id) key)
    {
        _static = null;
        _scales.Clear();
        try
        {
            float density = (float)Math.Max(1.0, DeviceDisplay.Current.MainDisplayInfo.Density);
            int pw = Math.Max(1, (int)(key.W * density)), ph = Math.Max(1, (int)(key.H * density));
            using var ctx = new PlatformBitmapExportService().CreateContext(pw, ph, 1f);
            var c = ctx.Canvas;
            // Draw straight in pixels (no canvas scale: gradients ignore it offscreen), then bring the
            // scale positions back to screen units for the needles.
            c.FillColor = Colors.Black;
            c.FillRectangle(0, 0, pw, ph);
            _w = pw; _h = ph;
            _m = Matrix3x2.Identity;
            _dynamicPass = false;
            DrawObject(c, _screen!.Root, onlyStatic: true);
            for (int i = 0; i < _scales.Count; i++)
            {
                var s = _scales[i];
                _scales[i] = s with { C = s.C / density, Rx = s.Rx / density, Ry = s.Ry / density };
            }
            _w = key.W; _h = key.H;
            _static = ctx.Image;
            _staticKey = key;
        }
        catch
        {
            CacheStatic = false;       // platform can't render offscreen: draw everything each frame
            _static = null;
            _scales.Clear();
            _w = key.W; _h = key.H;
        }
    }

    // ---- tree walk ---------------------------------------------------------------------------------

    private void DrawObject(ICanvas c, DashObject o, bool onlyStatic = false, bool onlyDynamic = false)
    {
        if (!IsVisible(o)) return;
        if (onlyStatic && o.Dynamic && o.Type is 303 or 304 or 305 or 302) return;
        if (onlyDynamic && !o.Dynamic) return;

        switch (o.Type)
        {
            case 1: case 2: case 3: case 306:
                Group(c, o, onlyStatic, onlyDynamic); return;
            case 305: Button(c, o); return;
            case 304: Condition(c, o); return;
            case 303: Needle(c, o); return;
            case 103: Rect(c, o); return;
            case 101: Ellipse(c, o); return;
            case 104: Arc(c, o); return;
            case 100: Line(c, o); return;
            case 302: Text(c, o); return;
            case 300: Picture(c, o); return;
            case 301: ScaleMarks(c, o); return;
            default:
                foreach (var k in o.Children) DrawObject(c, k, onlyStatic, onlyDynamic);
                return;
        }
    }

    private void Group(ICanvas c, DashObject o, bool onlyStatic, bool onlyDynamic)
    {
        var saved = _m;
        c.SaveState();
        if (o.Props.Element("offset_x") is not null)
        {
            float ox = X(o.F("offset_x")), oy = Y(o.F("offset_y"));
            float sx = o.F("scale_x", 1), sy = o.F("scale_y", 1), rot = o.F("rotation_angle");
            c.Translate(ox, oy);
            _m = Matrix3x2.CreateTranslation(ox, oy) * _m;
            if (sx != 1 || sy != 1)
            {
                c.Scale(sx, sy);
                _m = Matrix3x2.CreateScale(sx, sy) * _m;
            }
            if (rot != 0)
            {
                float rx = X(o.F("rotation_point/x", 50)), ry = Y(o.F("rotation_point/y", 50));
                c.Rotate(rot, rx, ry);
                _m = Matrix3x2.CreateRotation(rot * MathF.PI / 180f, new Vector2(rx, ry)) * _m;
            }
        }
        foreach (var k in o.Children) DrawObject(c, k, onlyStatic, onlyDynamic);
        c.RestoreState();
        _m = saved;
    }

    private void Button(ICanvas c, DashObject o)
    {
        string id = o.Text("object_id") ?? "";
        string state = (id.Length > 0 ? Script?.StateOf(id) : null) ?? o.Text("default_state") ?? "NotDepressed";
        var pick = o.Children.FirstOrDefault(k => k.Text("state_id") == state) ?? o.Children.FirstOrDefault();
        if (pick is null) return;
        DrawObject(c, pick);
        // Tappable when its .ini gives it an action. Buttons holds the object id; the page runs the action.
        if (_screen is not null && id.Length > 0 && (Script?.HasAction(_screen.Id, id) ?? _screen.SwitchTargets.ContainsKey(id)))
        {
            var box = Bounds(pick);
            if (box is { } b) Buttons.Add((b, id));
        }
    }

    private void Condition(ICanvas c, DashObject o)
    {
        bool on = DashCondition.Evaluate(o, Values);
        var branch = on ? o.Children.ElementAtOrDefault(0) : o.Children.ElementAtOrDefault(1);
        if (branch is not null) DrawObject(c, branch);
    }

    // ---- needles -----------------------------------------------------------------------------------

    private double? Value(DashObject o, string pid)
    {
        var v = Values.Get(pid);
        bool noSmooth = o.Props.Descendants("disable_data_smoothing").FirstOrDefault()?.Value == "yes";
        return noSmooth ? v : Smoother.Step(pid, v);
    }

    private void Needle(ICanvas c, DashObject o)
    {
        string pid = o.Pid;
        double val = Value(o, pid) ?? 0;
        string type = o.Text("needle_type") ?? "0";

        if (type == "1")
        {
            float r0 = o.F("linear_range_start"), r1 = o.F("linear_range_end");
            float frac = r1 == r0 ? 0 : Math.Clamp((float)((val - r0) / (r1 - r0)), 0, 1);
            float dx = X((o.F("linear_end_point/x") - o.F("linear_start_point/x")) * frac);
            float dy = Y((o.F("linear_end_point/y") - o.F("linear_start_point/y")) * frac);
            var saved = _m;
            c.SaveState();
            c.Translate(dx, dy);
            _m = Matrix3x2.CreateTranslation(dx, dy) * _m;
            foreach (var k in o.Children) DrawObject(c, k);
            c.RestoreState();
            _m = saved;
            return;
        }

        var centre = Dev(X(o.F("circular_center_point/x")), Y(o.F("circular_center_point/y")));
        // Several printed scales can share a centre (outer and inner arcs). Pick the one whose labels match the
        // needle's range exactly, then one that's ×10/×100/×1000 of it, then the outermost.
        var near = _scales.Where(s => Vector2.Distance(s.C, centre) < 0.03f * _w).ToList();
        float q0 = o.F("circular_range_start"), q1 = o.F("circular_range_end");
        bool Exact(Scale s) => Math.Abs(s.V0 - q0) < 1e-3 && Math.Abs(s.V1 - q1) < 1e-3;
        bool Decade(Scale s)
        {
            float a = Math.Abs(s.V1 - s.V0), b = Math.Abs(q1 - q0);
            if (a <= 0 || b <= 0 || Math.Sign(s.V1 - s.V0) != Math.Sign(q1 - q0)) return false;
            double k = Math.Log10(b / a);
            return Math.Abs(k - Math.Round(k)) < 0.01;
        }
        var sc = near.Where(Exact).OrderByDescending(s => s.Rx).FirstOrDefault()
                 ?? near.Where(Decade).OrderByDescending(s => s.Rx).FirstOrDefault()
                 ?? near.OrderByDescending(s => s.Rx).FirstOrDefault();
        if (sc is null)
        {
            // No printed scale to follow: rotate as the skin says.
            float r0 = o.F("circular_range_start"), r1 = o.F("circular_range_end");
            float frac = r1 == r0 ? 0 : Math.Clamp((float)((val - r0) / (r1 - r0)), 0, 1);
            var lc = Local(centre);
            c.SaveState();
            c.Rotate(o.F("circular_sweep") * frac, lc.X, lc.Y);
            var saved = _m;
            _m = Matrix3x2.CreateRotation(o.F("circular_sweep") * frac * MathF.PI / 180f, lc) * _m;
            foreach (var k in o.Children) DrawObject(c, k);
            c.RestoreState();
            _m = saved;
            return;
        }

        // Follow the printed scale. If the needle's range is the scale's ×10/×100/×1000 (RPM vs "×1000"), use that factor.
        float nr0 = o.F("circular_range_start"), nr1 = o.F("circular_range_end");
        float span = Math.Abs(sc.V1 - sc.V0), nspan = Math.Abs(nr1 - nr0);
        float mul = 1;
        if (span > 0 && nspan > 0)
        {
            double k = Math.Log10(nspan / span);
            if (Math.Abs(k - Math.Round(k)) < 0.01 && Math.Round(k) != 0) mul = (float)Math.Pow(10, Math.Round(k));
        }
        float f2 = sc.V1 == sc.V0 ? 0 : Math.Clamp((float)((val - sc.V0 * mul) / ((sc.V1 - sc.V0) * mul)), 0, 1);
        float ang = (sc.A0 + sc.Sweep * f2) * MathF.PI / 180f;

        foreach (var k in o.Children)
        {
            if (k.Type != 100 || !k.Visible) { DrawObject(c, k); continue; }
            float Rel(string p)
            {
                var d = Dev(X(k.F(p + "/x")), Y(k.F(p + "/y")));
                return MathF.Sqrt(MathF.Pow((d.X - sc.C.X) / sc.Rx, 2) + MathF.Pow((d.Y - sc.C.Y) / sc.Ry, 2));
            }
            float ra = Rel("start_point"), rb = Rel("end_point");
            float r1 = Math.Min(ra, rb), r2 = Math.Max(ra, rb);
            var p1 = Local(new Vector2(sc.C.X + sc.Rx * r1 * MathF.Cos(ang), sc.C.Y + sc.Ry * r1 * MathF.Sin(ang)));
            var p2 = Local(new Vector2(sc.C.X + sc.Rx * r2 * MathF.Cos(ang), sc.C.Y + sc.Ry * r2 * MathF.Sin(ang)));
            StrokeLine(c, k, p1, p2);
        }
    }

    // ---- primitives --------------------------------------------------------------------------------

    private void Rect(ICanvas c, DashObject o)
    {
        float cx = X(o.F("center_point/x")), cy = Y(o.F("center_point/y"));
        float w = X(o.F("width_and_height/x")), h = Y(o.F("width_and_height/y"));
        var r = new RectF(cx - w / 2, cy - h / 2, w, h);
        float rad = Math.Min(X(o.F("round_rect_radius")), Math.Min(w, h) / 2);
        var path = new PathF();
        if (rad > 0) path.AppendRoundedRectangle(r, rad); else path.AppendRectangle(r);

        var pattern = o.Props.Element("image_pattern");
        if (o.Props.Element("rect_brush")?.Element("style")?.Value == "5" && pattern is not null && Image(pattern) is { } img)
        {
            c.SaveState();
            c.ClipPath(path);
            c.Alpha = o.F("image_opacity", 255) / 255f;
            c.DrawImage(img, r.X, r.Y, r.Width, r.Height);
            c.RestoreState();
        }
        else Fill(c, o.Props.Element("rect_brush"), path, r);
        Stroke(c, o.Props.Element("rect_pen"), path);
    }

    private void Ellipse(ICanvas c, DashObject o)
    {
        float cx = X(o.F("center_point/x")), cy = Y(o.F("center_point/y"));
        float rx = X(o.F("horz_radius")), ry = Y(o.F("vert_radius"));
        var r = new RectF(cx - rx, cy - ry, rx * 2, ry * 2);
        var path = new PathF();
        path.AppendEllipse(r);
        Fill(c, o.Props.Element("ellipse_brush"), path, r);
        Stroke(c, o.Props.Element("ellipse_pen"), path);
    }

    private void Arc(ICanvas c, DashObject o)
    {
        float cx = X(o.F("center_point/x")), cy = Y(o.F("center_point/y"));
        float rx = X(o.F("horz_radius")), ry = Y(o.F("vert_radius"));
        float a0 = o.F("angle"), sw = o.F("sweep");
        var path = new PathF();
        int n = Math.Max(8, (int)(Math.Abs(sw) / 3));
        for (int i = 0; i <= n; i++)
        {
            float a = (a0 + sw * i / n) * MathF.PI / 180f;
            float x = cx + rx * MathF.Cos(a), y = cy + ry * MathF.Sin(a);
            if (i == 0) path.MoveTo(x, y); else path.LineTo(x, y);
        }
        c.StrokeColor = BrushColor(o.Props.Element("arc_brush"));
        c.StrokeSize = Math.Max(1f, X(o.F("width")));
        c.StrokeLineCap = LineCap.Butt;
        c.DrawPath(path);
    }

    private void Line(ICanvas c, DashObject o) =>
        StrokeLine(c, o, new Vector2(X(o.F("start_point/x")), Y(o.F("start_point/y"))),
                         new Vector2(X(o.F("end_point/x")), Y(o.F("end_point/y"))));

    private void StrokeLine(ICanvas c, DashObject o, Vector2 a, Vector2 b)
    {
        float w = Math.Max(1f, X(Float(o.Props.Element("width")?.Element("item")?.Value, 0.2f)));
        c.StrokeLineCap = LineCap.Round;
        var pen = o.Props.Element("line_pen");
        if (pen?.Element("style")?.Value == "1")
        {
            c.StrokeColor = ColorOf(pen.Element("color"), pen.Element("opacity"));
            c.StrokeSize = w + 2 * Math.Max(0.5f, X(Float(pen.Element("width")?.Value, 0.1f)));
            c.DrawLine(a.X, a.Y, b.X, b.Y);
        }
        var br = o.Props.Element("line_brush");
        if (br is not null && br.Element("style")?.Value is "2" or "3")
        {
            c.StrokeColor = BrushColor(br);
            c.StrokeSize = w;
            c.DrawLine(a.X, a.Y, b.X, b.Y);
        }
    }

    private void Text(ICanvas c, DashObject o)
    {
        string s = o.Text("text_string") ?? "";
        if (s.Contains('%'))
        {
            string pid = o.Props.Element("obdii_value")?.Element("pid")?.Value ?? "";
            bool live = o.Text("use_obdii_value") == "yes";
            string? text = live ? DashText.Get(Values, pid) : null;
            double? v = live ? (DashUnits.Text(pid) is null ? Value(o, pid) : null) : 0;
            s = DashFormat.Apply(s, v, text);
        }
        if (s.Length == 0) return;
        float x = X(o.F("text_position/x")), y = Y(o.F("text_position/y"));
        var fnt = o.Props.Element("text_font");
        float size = Math.Max(4f, Y(Float(fnt?.Element("font_height")?.Value, 5f)));
        bool bold = fnt?.Element("bold")?.Value == "yes", italic = fnt?.Element("italic")?.Value == "yes";
        var font = new Microsoft.Maui.Graphics.Font("sans-serif-condensed", bold ? FontWeights.Bold : FontWeights.Regular,
            italic ? FontStyleType.Italic : FontStyleType.Normal);
        c.Font = font;
        c.FontSize = size;
        c.FontColor = BrushColor(o.Props.Element("text_brush"), Colors.White);
        var ext = c.GetStringSize(s, font, size);
        string hj = o.Text("horz_justification") ?? "5", vj = o.Text("vert_justification") ?? "5";
        float left = hj == "5" ? x - ext.Width / 2 : hj is "2" or "6" ? x - ext.Width : x;
        float top = vj == "5" ? y - ext.Height / 2 : y - ext.Height;
        float rot = o.F("rotation_angle");
        c.SaveState();
        if (rot != 0) c.Rotate(rot, x, y);
        c.DrawString(s, left - 2, top, ext.Width + 4, ext.Height, HorizontalAlignment.Center, VerticalAlignment.Center);
        c.RestoreState();
    }

    private void Picture(ICanvas c, DashObject o)
    {
        var pi = o.Props.Element("picture_image");
        if (pi is null || Image(pi) is not { } img) return;
        float cx = X(o.F("center_point/x")), cy = Y(o.F("center_point/y"));
        float w = X(o.F("width_and_height/x")), h = Y(o.F("width_and_height/y"));
        c.SaveState();
        c.Alpha = o.F("opacity", 255) / 255f;
        c.DrawImage(img, cx - w / 2, cy - h / 2, w, h);
        c.RestoreState();
    }

    private void ScaleMarks(ICanvas c, DashObject o)
    {
        int n = (int)o.F("tick_count", 10);
        float cx = X(o.F("circular_center_point/x")), cy = Y(o.F("circular_center_point/y"));
        float rx = X(o.F("circular_horz_radius")), ry = Y(o.F("circular_vert_radius"));
        float a0 = o.F("circular_angle"), sw = o.F("circular_sweep"), len = o.F("circular_length") / 100f;
        float lp = o.F("circular_label_position") / 100f, v0 = o.F("label_start_range"), v1 = o.F("label_end_range");
        var tick = o.Children.FirstOrDefault(k => k.Type == 100);
        var lab = o.Children.FirstOrDefault(k => k.Type == 302);

        if (tick is not null && tick.Visible)
        {
            c.StrokeColor = BrushColor(tick.Props.Element("line_brush"), Colors.White);
            c.StrokeSize = Math.Max(1f, X(Float(tick.Props.Element("width")?.Element("item")?.Value, 0.2f)));
            c.StrokeLineCap = LineCap.Butt;
            for (int i = 0; i < n; i++)
            {
                float a = (a0 + sw * i / Math.Max(n - 1, 1)) * MathF.PI / 180f;
                c.DrawLine(cx + rx * MathF.Cos(a), cy + ry * MathF.Sin(a),
                           cx + rx * (1 - len) * MathF.Cos(a), cy + ry * (1 - len) * MathF.Sin(a));
            }
        }

        bool labels = o.Text("show_tick_labels") == "yes" && lab is not null && lab.Visible;
        if (!labels) return;
        if (!_dynamicPass)
        {
            var d = Dev(cx, cy);
            float drx = Vector2.TransformNormal(new Vector2(rx, 0), _m).Length();
            float dry = Vector2.TransformNormal(new Vector2(0, ry), _m).Length();
            _scales.Add(new Scale(d, drx, dry, a0, sw, v0, v1));
        }
        var fnt = lab!.Props.Element("text_font");
        float size = Math.Max(4f, Y(Float(fnt?.Element("font_height")?.Value, 4f)));
        var font = new Microsoft.Maui.Graphics.Font("sans-serif-condensed", fnt?.Element("bold")?.Value == "yes" ? FontWeights.Bold : FontWeights.Regular,
            fnt?.Element("italic")?.Value == "yes" ? FontStyleType.Italic : FontStyleType.Normal);
        c.Font = font;
        c.FontSize = size;
        c.FontColor = BrushColor(lab.Props.Element("text_brush"), Colors.White);
        string fmt = lab.Text("text_string") ?? "%.0f";
        for (int i = 0; i < n; i++)
        {
            float a = (a0 + sw * i / Math.Max(n - 1, 1)) * MathF.PI / 180f;
            double v = v0 + (v1 - v0) * i / Math.Max(n - 1, 1);
            string s = DashFormat.Apply(fmt, v);
            float x = cx + rx * (1 - lp) * MathF.Cos(a), y = cy + ry * (1 - lp) * MathF.Sin(a);
            var ext = c.GetStringSize(s, font, size);
            c.DrawString(s, x - ext.Width / 2 - 2, y - ext.Height / 2, ext.Width + 4, ext.Height, HorizontalAlignment.Center, VerticalAlignment.Center);
        }
    }

    // ---- paint helpers -----------------------------------------------------------------------------

    private void Fill(ICanvas c, XElement? brush, PathF path, RectF bounds)
    {
        if (brush is null) return;
        string style = brush.Element("style")?.Value ?? "";
        var stops = brush.Element("gradient_color_stops")?.Elements("color_stop").ToList();
        if (style == "3" && stops is { Count: > 1 } && bounds.Width > 0 && bounds.Height > 0)
        {
            float op = Float(brush.Element("opacity")?.Value, 255) / 255f;
            var gs = stops.Select(s => new PaintGradientStop(Float(s.Element("offset")?.Value, 0) / 100f,
                ColorOf(s.Element("color"), s.Element("opacity")).MultiplyAlpha(op))).ToArray();
            var p1 = new Vector2(X(Float(brush.Element("gradient_point_1")?.Element("x")?.Value, 0)), Y(Float(brush.Element("gradient_point_1")?.Element("y")?.Value, 0)));
            var p2 = new Vector2(X(Float(brush.Element("gradient_point_2")?.Element("x")?.Value, 0)), Y(Float(brush.Element("gradient_point_2")?.Element("y")?.Value, 0)));
            Paint paint;
            if (brush.Element("gradient_style")?.Value == "2")
                paint = new LinearGradientPaint(gs, Rel(p1, bounds), Rel(p2, bounds));
            else
                paint = new RadialGradientPaint(gs, Rel(p1, bounds), Math.Max(0.05, X(Float(brush.Element("gradient_radius_2")?.Value, 40)) / Math.Max(bounds.Width, 1)));
            c.SetFillPaint(paint, bounds);
            c.FillPath(path);
            return;
        }
        if (style is "2" or "3")
        {
            c.FillColor = BrushColor(brush);
            c.FillPath(path);
        }
    }

    private void Stroke(ICanvas c, XElement? pen, PathF path)
    {
        if (pen?.Element("style")?.Value != "1") return;
        c.StrokeColor = ColorOf(pen.Element("color"), pen.Element("opacity"));
        c.StrokeSize = Math.Max(0.6f, X(Float(pen.Element("width")?.Value, 0.1f)));
        c.StrokeLineCap = LineCap.Butt;
        c.DrawPath(path);
    }

    private static Point Rel(Vector2 p, RectF b) => new((p.X - b.X) / b.Width, (p.Y - b.Y) / b.Height);

    private static Color BrushColor(XElement? brush, Color? fallback = null)
    {
        if (brush is null) return fallback ?? Colors.White;
        var stop = brush.Element("gradient_color_stops")?.Elements("color_stop").FirstOrDefault();
        if (brush.Element("style")?.Value == "3" && stop is not null && brush.Element("color") is null)
            return ColorOf(stop.Element("color"), stop.Element("opacity"));
        float op = Float(brush.Element("opacity")?.Value, 255) / 255f;
        return ColorOf(brush.Element("color"), null).MultiplyAlpha(op);
    }

    private static Color ColorOf(XElement? c, XElement? opacity)
    {
        if (c is null) return Colors.White;
        float a = Float(c.Element("alpha")?.Value, 255) / 255f * Float(opacity?.Value, 255) / 255f;
        return new Color(Float(c.Element("red")?.Value, 255) / 255f, Float(c.Element("green")?.Value, 255) / 255f,
                         Float(c.Element("blue")?.Value, 255) / 255f, a);
    }

    private static float Float(string? s, float d) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : d;

    // ---- images ------------------------------------------------------------------------------------

    private IImage? Image(XElement holder)
    {
        if (_images.TryGetValue(holder, out var cached)) return cached;
        IImage? img = null;
        try
        {
            int w = int.Parse(holder.Attribute("width")?.Value ?? "0", CultureInfo.InvariantCulture);
            int h = int.Parse(holder.Attribute("height")?.Value ?? "0", CultureInfo.InvariantCulture);
            var data = holder.Element("image_rgba_data")?.Value;
            if (w > 0 && h > 0 && !string.IsNullOrWhiteSpace(data))
            {
                var z = Convert.FromBase64String(new string(data.Where(ch => !char.IsWhiteSpace(ch)).ToArray()));
                using var zs = new ZLibStream(new MemoryStream(z), CompressionMode.Decompress);
                using var raw = new MemoryStream();
                zs.CopyTo(raw);
                var rgba = raw.ToArray();
                // The skin stores pixels as B,G,R,A: swap to R,G,B,A for PNG.
                for (int i = 0; i + 3 < rgba.Length; i += 4) (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
                if (rgba.Length == w * h * 4)
                    img = PlatformImage.FromStream(new MemoryStream(Png.Encode(w, h, rgba)), ImageFormat.Png);
            }
        }
        catch { img = null; }
        _images[holder] = img;
        return img;
    }

    // ---- geometry ----------------------------------------------------------------------------------

    private float X(float pct) => pct * _w / 100f;
    private float Y(float pct) => pct * _h / 100f;
    private Vector2 Dev(float x, float y) => Vector2.Transform(new Vector2(x, y), _m);
    private Vector2 Local(Vector2 d) => Matrix3x2.Invert(_m, out var inv) ? Vector2.Transform(d, inv) : d;

    /// <summary>Device-space box around a button's drawn rectangles (for taps).</summary>
    private RectF? Bounds(DashObject o)
    {
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        void Walk(DashObject k)
        {
            if (k.Type == 103)
            {
                float cx = X(k.F("center_point/x")), cy = Y(k.F("center_point/y"));
                float w = X(k.F("width_and_height/x")), h = Y(k.F("width_and_height/y"));
                foreach (var p in new[] { Dev(cx - w / 2, cy - h / 2), Dev(cx + w / 2, cy + h / 2) })
                {
                    minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y);
                    maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
                }
            }
            foreach (var c in k.Children) Walk(c);
        }
        Walk(o);
        return minX < maxX ? new RectF(minX, minY, maxX - minX, maxY - minY) : null;
    }
}

/// <summary>Minimal PNG writer for the skin's raw RGBA images.</summary>
internal static class Png
{
    public static byte[] Encode(int w, int h, byte[] rgba)
    {
        var ms = new MemoryStream();
        ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13];
        BE(ihdr, 0, w); BE(ihdr, 4, h);
        ihdr[8] = 8; ihdr[9] = 6;                                   // 8-bit RGBA
        Chunk(ms, "IHDR", ihdr);
        var raw = new byte[(w * 4 + 1) * h];
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(rgba, y * w * 4, raw, y * (w * 4 + 1) + 1, w * 4);
        var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Fastest, leaveOpen: true)) zs.Write(raw);
        Chunk(ms, "IDAT", z.ToArray());
        Chunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    private static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
        var t = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(t); s.Write(data);
        uint crc = Crc(t, 0xFFFFFFFF); crc = Crc(data, crc) ^ 0xFFFFFFFF;
        var c = new byte[4]; BE(c, 0, (int)crc); s.Write(c);
    }

    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc(byte[] b, uint c)
    {
        foreach (var x in b) c = Table[(c ^ x) & 0xFF] ^ (c >> 8);
        return c;
    }
}
