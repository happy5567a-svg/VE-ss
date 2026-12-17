using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Maui.Behaviors;
using GTScan.Core.Diagnostics;
using GTScan.Models;
using GTScan.ViewModels;
using Microsoft.Maui.Graphics.Platform;
using Microsoft.Maui.Storage;
using IImage = Microsoft.Maui.Graphics.IImage;

namespace GTScan.Controls;

/// <summary>
/// A whole instrument cluster for the dashboard's Cluster mode, drawn as one panel: a moulded
/// housing with its dials set into it, the way a real cluster looks (not separate gauge cards).
/// Slot n shows gauge n of the current screen, so values come from the dashboard's own poll.
///   Sport twin   — hooded housing, two big red dials overlapping in the middle, a small dial
///                  each side, an info strip under the hood.
///   Retro 3-dial — chrome-trimmed binnacle, white faces, the middle dial largest.
///   Six-gauge carbon — wide black dash panel, two big carbon dials in the middle and two
///                  small ones each side, indicator lamps above.
///   LCD strip    — dark dash recess with a red segment display of three readouts.
/// Long-press a dial to change its sensor (or fill an empty slot). Generic looks only:
/// no maker's names or marks anywhere.
/// </summary>
public sealed class ClusterView : GraphicsView, IDrawable
{
    public static readonly (string Name, ClusterLayout Layout)[] Layouts =
    {
        ("Sport twin (red)", ClusterLayout.SportTwin),
        ("Retro 3-dial (white)", ClusterLayout.Retro3),
        ("Six-gauge carbon", ClusterLayout.Carbon6),
        ("LCD strip (red)", ClusterLayout.LcdStrip),
        ("VESS cluster", ClusterLayout.Vess),
    };

    // Dials are drawn by FaceGauge's own Draw into a slot rectangle; these are never on screen.
    private readonly List<FaceGauge> _slots = new();
    private readonly List<(GaugeTileViewModel Tile, PropertyChangedEventHandler Handler)> _bound = new();
    private RectF[] _slotRects = Array.Empty<RectF>();
    private DashboardScreenViewModel? _screen;
    private ClusterLayout _look = ClusterLayout.SportTwin;
    private Point? _lastTouch;
    private bool _invalidateQueued;

    /// <summary>Raised with the slot index when a dial is long-pressed.</summary>
    public event Action<int>? SlotLongPressed;

    public ClusterView()
    {
        Drawable = this;
        BackgroundColor = Colors.Black;
        // Where the finger went down, so a long-press knows which dial it was on.
        var pointer = new PointerGestureRecognizer();
        pointer.PointerPressed += (_, e) => _lastTouch = e.GetPosition(this);
        GestureRecognizers.Add(pointer);
        Behaviors.Add(new TouchBehavior
        {
            LongPressCommand = new Command(() =>
            {
                if (_lastTouch is not { } p) return;
                for (int i = 0; i < _slotRects.Length; i++)
                    if (_slotRects[i].Contains((float)p.X, (float)p.Y)) { SlotLongPressed?.Invoke(i); return; }
            }),
        });
    }

    /// <summary>The cluster's look (named Look, not Layout, which VisualElement already uses).</summary>
    public ClusterLayout Look
    {
        get => _look;
        set { _look = value; Rebuild(); }
    }

    public static int SlotCount(ClusterLayout l) => l switch
    {
        ClusterLayout.Retro3 or ClusterLayout.LcdStrip => 3,
        ClusterLayout.Carbon6 => 6,
        ClusterLayout.Vess => VessSlots.Length,
        _ => 4,
    };

    private GaugeFace FaceFor => _look switch
    {
        ClusterLayout.Retro3 => GaugeFace.RetroWhite,
        ClusterLayout.Carbon6 => GaugeFace.CarbonBlack,
        ClusterLayout.LcdStrip => GaugeFace.RedLcd,
        _ => GaugeFace.SportRed,
    };

    public void Show(DashboardScreenViewModel? screen)
    {
        if (_screen is not null) _screen.Tiles.CollectionChanged -= OnTilesChanged;
        _screen = screen;
        if (_screen is not null) _screen.Tiles.CollectionChanged += OnTilesChanged;
        Rebuild();
    }

    /// <summary>Stops listening to the tiles (the page left Cluster mode).</summary>
    public void Detach()
    {
        Unbind();
        if (_screen is not null) _screen.Tiles.CollectionChanged -= OnTilesChanged;
        _screen = null;
    }

    private void OnTilesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void Unbind()
    {
        foreach (var (tile, handler) in _bound) tile.PropertyChanged -= handler;
        _bound.Clear();
    }

    private void Rebuild()
    {
        Unbind();
        if (_look == ClusterLayout.Vess)
        {
            EnsureVessNeedles();
            Invalidate();
            return;
        }
        _slots.Clear();
        var tiles = _screen?.Tiles.ToList() ?? new List<GaugeTileViewModel>();
        for (int i = 0; i < SlotCount(_look); i++)
        {
            var g = new FaceGauge { Face = FaceFor };
            if (i < tiles.Count) Bind(tiles[i], g);
            else { g.Title = "Empty"; g.DisplayValue = "+"; g.Unit = "hold to pick"; g.MinValue = 0; g.MaxValue = 100; }
            _slots.Add(g);
        }
        Invalidate();
    }

    // Copies the tile's numbers into its dial; repaints at most once per frame.
    private void Bind(GaugeTileViewModel tile, FaceGauge g)
    {
        void Copy()
        {
            g.MinValue = tile.Min;
            g.MaxValue = tile.Max;
            g.DangerThreshold = tile.DangerThreshold;
            g.Title = tile.Name;
            g.Unit = tile.Unit;
            g.Value = tile.Value;
            g.DisplayValue = tile.DisplayValue;
            g.PeakValue = tile.Peak;
            // ui1: the tile's style (segmented / gradient ring, bands, twin needle) and limits.
            g.GaugeStyle = tile.Kind;
            g.LimitKey = tile.LimitKey;
            g.SecondValue = tile.SecondValue;
        }
        Copy();
        PropertyChangedEventHandler handler = (_, e) =>
        {
            if (e.PropertyName is not (nameof(GaugeTileViewModel.Value) or nameof(GaugeTileViewModel.DisplayValue) or nameof(GaugeTileViewModel.Peak)
                or nameof(GaugeTileViewModel.SecondValue))) return;
            Copy();
            if (_invalidateQueued) return;
            _invalidateQueued = true;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(16), () => { _invalidateQueued = false; Invalidate(); });
        };
        tile.PropertyChanged += handler;
        _bound.Add((tile, handler));
    }

    // ---------------- drawing ----------------

    public void Draw(ICanvas canvas, RectF rect)
    {
        if (rect.Width < 20 || rect.Height < 20) return;
        // Clusters are wide: fit a 2.6:1 panel into the view (a band across a portrait screen).
        float w = Math.Min(rect.Width, rect.Height * 2.6f);
        float h = w / 2.6f;
        var p = new RectF(rect.Center.X - w / 2, rect.Center.Y - h / 2, w, h);

        if (_look == ClusterLayout.Vess)
        {
            _slotRects = DrawVess(canvas, rect);
            return;
        }
        _slotRects = _look switch
        {
            ClusterLayout.Retro3 => DrawRetro(canvas, p),
            ClusterLayout.Carbon6 => DrawCarbon(canvas, p),
            ClusterLayout.LcdStrip => DrawLcd(canvas, p),
            _ => DrawSport(canvas, p),
        };
        for (int i = 0; i < _slots.Count && i < _slotRects.Length; i++)
            _slots[i].Draw(canvas, _slotRects[i]);
    }

    private static RectF Circle(float cx, float cy, float d) => new(cx - d / 2, cy - d / 2, d, d);

    private static void ChromeRing(ICanvas c, RectF r, float width)
    {
        c.StrokeColor = Color.FromArgb("#D8DCE2");
        c.StrokeSize = width;
        c.DrawEllipse(r.Inflate(width / 2, width / 2));
        c.StrokeColor = Color.FromArgb("#6E737A");
        c.StrokeSize = Math.Max(1, width / 3);
        c.DrawEllipse(r.Inflate(width, width));
    }

    private static void FillVertical(ICanvas c, RectF area, string top, string bottom) =>
        c.SetFillPaint(new LinearGradientPaint(
            new PaintGradientStop[] { new(0, Color.FromArgb(top)), new(1, Color.FromArgb(bottom)) },
            new Point(0, 0), new Point(0, 1)), area);

    // Hooded housing: two big dials overlapping in the middle, one small dial each side.
    private static RectF[] DrawSport(ICanvas c, RectF p)
    {
        var hood = new PathF();
        hood.MoveTo(p.Left + p.Width * 0.02f, p.Bottom - p.Height * 0.12f);
        hood.CurveTo(p.Left, p.Top + p.Height * 0.25f, p.Left + p.Width * 0.18f, p.Top + p.Height * 0.02f, p.Center.X, p.Top);
        hood.CurveTo(p.Right - p.Width * 0.18f, p.Top + p.Height * 0.02f, p.Right, p.Top + p.Height * 0.25f, p.Right - p.Width * 0.02f, p.Bottom - p.Height * 0.12f);
        hood.QuadTo(p.Center.X, p.Bottom + p.Height * 0.02f, p.Left + p.Width * 0.02f, p.Bottom - p.Height * 0.12f);
        hood.Close();
        FillVertical(c, p, "#2A2A2E", "#08080A");
        c.FillPath(hood);
        c.StrokeColor = Color.FromArgb("#4A4D52");
        c.StrokeSize = 2;
        c.DrawPath(hood);

        float big = p.Height * 0.74f, small = p.Height * 0.42f;
        float cy = p.Top + p.Height * 0.48f;
        var bigL = Circle(p.Center.X - big * 0.47f, cy, big);
        var bigR = Circle(p.Center.X + big * 0.47f, cy, big);
        var smallL = Circle(p.Left + p.Width * 0.115f, cy + p.Height * 0.04f, small);
        var smallR = Circle(p.Right - p.Width * 0.115f, cy + p.Height * 0.04f, small);
        foreach (var r in new[] { smallL, smallR, bigL, bigR }) ChromeRing(c, r, Math.Max(2, p.Height * 0.012f));

        // Info strip under the hood, between the big dials.
        var strip = new RectF(p.Center.X - p.Width * 0.11f, p.Bottom - p.Height * 0.2f, p.Width * 0.22f, p.Height * 0.09f);
        c.FillColor = Color.FromArgb("#0E1A12");
        c.FillRoundedRectangle(strip, 4);
        c.FontColor = Color.FromArgb("#7FE3A0");
        c.Font = new Microsoft.Maui.Graphics.Font("monospace", 700);
        c.FontSize = Math.Clamp(strip.Height * 0.55f, 8, 18);
        c.DrawString(DateTime.Now.ToString("HH:mm"), strip, HorizontalAlignment.Center, VerticalAlignment.Center);
        return new[] { bigL, bigR, smallL, smallR };
    }

    // Chrome-trimmed binnacle, three white dials, the middle one largest.
    private static RectF[] DrawRetro(ICanvas c, RectF p)
    {
        var body = new RectF(p.Left + p.Width * 0.04f, p.Top + p.Height * 0.08f, p.Width * 0.92f, p.Height * 0.84f);
        FillVertical(c, body, "#3A2E26", "#17110D");
        c.FillRoundedRectangle(body, body.Height * 0.45f);
        c.StrokeColor = Color.FromArgb("#C9CDD3");
        c.StrokeSize = Math.Max(2, p.Height * 0.015f);
        c.DrawRoundedRectangle(body, body.Height * 0.45f);

        float big = p.Height * 0.78f, side = p.Height * 0.6f, cy = p.Center.Y;
        var mid = Circle(p.Center.X, cy, big);
        var left = Circle(p.Center.X - big * 0.5f - side * 0.55f, cy, side);
        var right = Circle(p.Center.X + big * 0.5f + side * 0.55f, cy, side);
        foreach (var r in new[] { left, right, mid }) ChromeRing(c, r, Math.Max(3, p.Height * 0.02f));
        return new[] { mid, left, right };
    }

    // Wide black dash panel: two big dials in the middle, two small each side, lamps above.
    private static RectF[] DrawCarbon(ICanvas c, RectF p)
    {
        var panel = new PathF();
        panel.MoveTo(p.Left, p.Top + p.Height * 0.04f);
        panel.LineTo(p.Right, p.Top + p.Height * 0.04f);
        panel.LineTo(p.Right - p.Width * 0.04f, p.Bottom - p.Height * 0.02f);
        panel.LineTo(p.Left + p.Width * 0.04f, p.Bottom - p.Height * 0.02f);
        panel.Close();
        FillVertical(c, p, "#1C1D20", "#0A0A0B");
        c.FillPath(panel);
        c.StrokeColor = Color.FromArgb("#34363A");
        c.StrokeSize = 2;
        c.DrawPath(panel);

        float big = p.Height * 0.6f, small = p.Height * 0.38f, cy = p.Top + p.Height * 0.47f;
        float gap = p.Width * 0.012f;
        var bigL = Circle(p.Center.X - big / 2 - gap, cy, big);
        var bigR = Circle(p.Center.X + big / 2 + gap, cy, big);
        float sy = cy - p.Height * 0.04f;
        var s2 = Circle(bigL.Left - small * 0.62f - gap, sy, small);
        var s1 = Circle(s2.Left - small * 0.58f - gap, sy, small);
        var s3 = Circle(bigR.Right + small * 0.62f + gap, sy, small);
        var s4 = Circle(s3.Right + small * 0.58f + gap, sy, small);
        foreach (var r in new[] { s1, s2, bigL, bigR, s3, s4 })
        {
            c.FillColor = Color.FromArgb("#050505");
            c.FillEllipse(r.Inflate(r.Width * 0.07f, r.Width * 0.07f));
            ChromeRing(c, r, Math.Max(1.5f, p.Height * 0.008f));
        }

        // Indicator lamps above (dim), and switch blanks under the small dials.
        c.FillColor = Color.FromArgb("#5A3A22");
        foreach (float x in new[] { 0.33f, 0.5f, 0.67f })
            c.FillCircle(p.Left + p.Width * x, p.Top + p.Height * 0.11f, p.Height * 0.025f);
        c.FillColor = Color.FromArgb("#2A2C30");
        foreach (var r in new[] { s1, s2, s3, s4 })
            c.FillCircle(r.Center.X, p.Bottom - p.Height * 0.14f, p.Height * 0.045f);
        return new[] { bigL, bigR, s1, s2, s3, s4 };
    }

    // Dark dash recess with a red segment display: three readouts side by side.
    private static RectF[] DrawLcd(ICanvas c, RectF p)
    {
        var recess = new RectF(p.Left + p.Width * 0.05f, p.Top + p.Height * 0.12f, p.Width * 0.9f, p.Height * 0.76f);
        c.FillColor = Color.FromArgb("#121214");
        c.FillRoundedRectangle(recess, p.Height * 0.08f);
        var glass = recess.Inflate(-p.Width * 0.03f, -p.Height * 0.1f);
        c.FillColor = Color.FromArgb("#1A0503");
        c.FillRoundedRectangle(glass, 6);
        c.StrokeColor = Color.FromArgb("#3A0E0A");
        c.StrokeSize = 2;
        c.DrawRoundedRectangle(glass, 6);

        float gap = glass.Width * 0.03f, boxW = (glass.Width - 2 * gap) / 3;
        var boxes = new RectF[3];
        for (int i = 0; i < 3; i++)
            boxes[i] = new RectF(glass.Left + i * (boxW + gap), glass.Top + glass.Height * 0.08f, boxW, glass.Height * 0.84f);
        return boxes;
    }

    // ---- VESS: the rendered cluster picture, live needles, and a centre screen ----
    // Fractions of the picture (x, y, width, height). Needle boxes are the dial circles.
    // Screen rows sit on the centre display. Adjusted to the rendered housing.

    private readonly record struct VessSlot(string Pref, string Fallback, string Name, bool Needle, float X, float Y, float W, float H);

    private static readonly VessSlot[] VessSlots =
    {
        new("vess.needle.left", LiveKeys.Coolant, "Left small dial", true, 0.05f, 0.36f, 0.17f, 0.28f),
        new("vess.needle.tach", LiveKeys.Rpm, "Tachometer", true, 0.21f, 0.28f, 0.26f, 0.42f),
        new("vess.needle.speed", LiveKeys.Speed, "Speedometer", true, 0.48f, 0.28f, 0.26f, 0.42f),
        new("vess.needle.right", LiveKeys.FuelLevel, "Right small dial", true, 0.78f, 0.40f, 0.15f, 0.24f),
        new("vess.screen.0", LiveKeys.Gear, "Screen line 1", false, 0.38f, 0.675f, 0.24f, 0.048f),
        new("vess.screen.1", LiveKeys.Volts, "Screen line 2", false, 0.38f, 0.723f, 0.24f, 0.048f),
        new("vess.screen.2", LiveKeys.TransTemp, "Screen line 3", false, 0.38f, 0.771f, 0.24f, 0.048f),
    };

    private readonly List<FaceGauge> _vessNeedles = new();
    private readonly string[] _vessValue = new string[8];
    private readonly string[] _vessCaption = new string[8];
    private static IImage? _vessImage;
    private static int _vessImageState; // 0 none, 1 loading, 2 ready, 3 missing

    /// <summary>Readings the VESS cluster is showing, so the dashboard polls and streams them.</summary>
    public IReadOnlySet<string> ReadingKeys =>
        _look != ClusterLayout.Vess
            ? new HashSet<string>()
            : VessSlots.Select(SavedKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Name of a needle or screen line, for the picker title.</summary>
    public string SlotTitle(int slot) =>
        slot >= 0 && slot < VessSlots.Length ? VessSlots[slot].Name : "Cluster";

    /// <summary>Hold a dial or a screen line: that spot now shows this reading.</summary>
    public void AssignSlot(int slot, string key)
    {
        if (slot < 0 || slot >= VessSlots.Length) return;
        if (LiveParameterCatalog.ByKey(key) is null) return;
        Preferences.Default.Set(VessSlots[slot].Pref, key);
        ApplyVessSlot(slot);
        Invalidate();
    }

    /// <summary>One live sample. Needles move and the centre screen updates.</summary>
    public void Push(LiveSample sample)
    {
        if (_look != ClusterLayout.Vess) return;
        int needle = 0;
        for (int i = 0; i < VessSlots.Length; i++)
        {
            var param = LiveParameterCatalog.ByKey(SavedKey(VessSlots[i]));
            if (param is null) continue;
            double? value = null;
            if (sample.Fast is { } fast && fast.TryGetValue(param.Key, out var streamed)) value = streamed;
            else try { value = param.Selector(sample); } catch { /* a selector that has no sample yet */ }
            if (VessSlots[i].Needle)
            {
                if (needle < _vessNeedles.Count && value is { } v) _vessNeedles[needle].Value = v;
                needle++;
            }
            else
            {
                _vessCaption[i] = param.Name;
                _vessValue[i] = value is { } n ? n.ToString("F" + param.Decimals) + (string.IsNullOrEmpty(param.Unit) ? "" : " " + param.Unit) : "--";
            }
        }
        Invalidate();
    }

    private static string SavedKey(VessSlot slot)
    {
        string key = Preferences.Default.Get(slot.Pref, slot.Fallback);
        return LiveParameterCatalog.ByKey(key) is null ? slot.Fallback : key;
    }

    private void EnsureVessNeedles()
    {
        int n = VessSlots.Count(s => s.Needle);
        while (_vessNeedles.Count < n) _vessNeedles.Add(new FaceGauge());
        int needle = 0;
        for (int i = 0; i < VessSlots.Length; i++)
            if (VessSlots[i].Needle) ApplyVessSlot(i, needle++);
    }

    private void ApplyVessSlot(int slot, int needleIndex = -1)
    {
        var spec = VessSlots[slot];
        var param = LiveParameterCatalog.ByKey(SavedKey(spec));
        if (param is null) return;
        if (!spec.Needle)
        {
            _vessCaption[slot] = param.Name;
            if (string.IsNullOrEmpty(_vessValue[slot])) _vessValue[slot] = "--";
            return;
        }
        if (needleIndex < 0)
        {
            needleIndex = 0;
            for (int i = 0; i < slot; i++) if (VessSlots[i].Needle) needleIndex++;
        }
        if (needleIndex >= _vessNeedles.Count) return;
        var g = _vessNeedles[needleIndex];
        g.MinValue = param.Min;
        g.MaxValue = param.Max;
        g.Title = param.Name;
        g.Unit = param.Unit;
    }

    private RectF[] DrawVess(ICanvas c, RectF view)
    {
        EnsureVessNeedles();
        EnsureVessImage();
        var img = _vessImage;
        float aspect = img is { Height: > 0 } ? img.Width / img.Height : 1.2f;
        float w = Math.Min(view.Width * 0.98f, view.Height * 0.92f * aspect);
        float h = w / aspect;
        var p = new RectF(view.Center.X - w / 2f, view.Center.Y - h / 2f, w, h);

        if (img is null)
        {
            c.FontColor = Color.FromArgb("#9AA3B2");
            c.FontSize = 16;
            c.DrawString(_vessImageState == 3 ? "Cluster picture was not packed" : "Cluster picture loading",
                view, HorizontalAlignment.Center, VerticalAlignment.Center);
        }
        else
        {
            c.DrawImage(img, p.X, p.Y, p.Width, p.Height);
        }

        var hits = new RectF[VessSlots.Length];
        RectF? glass = null;
        for (int i = 0; i < VessSlots.Length; i++)
        {
            var s = VessSlots[i];
            var r = new RectF(p.X + s.X * p.Width, p.Y + s.Y * p.Height, s.W * p.Width, s.H * p.Height);
            hits[i] = r;
            if (!s.Needle) glass = glass is { } g ? Union(g, r) : r;
        }
        if (glass is { } screen)
        {
            var plate = screen.Inflate(p.Width * 0.01f, p.Height * 0.012f);
            c.FillColor = Color.FromArgb("#07140E");
            c.FillRoundedRectangle(plate, 6);
        }
        for (int i = 0; i < VessSlots.Length; i++)
        {
            if (VessSlots[i].Needle) continue;
            var r = hits[i];
            c.FontColor = Color.FromArgb("#8FBF9A");
            c.FontSize = Math.Clamp(r.Height * 0.34f, 9, 16);
            c.Font = Microsoft.Maui.Graphics.Font.Default;
            c.DrawString(_vessCaption[i] ?? VessSlots[i].Name, r.X, r.Y, r.Width * 0.46f, r.Height, HorizontalAlignment.Left, VerticalAlignment.Center);
            c.FontColor = Color.FromArgb("#D6FFE4");
            c.Font = new Microsoft.Maui.Graphics.Font("monospace", 700);
            c.FontSize = Math.Clamp(r.Height * 0.62f, 11, 28);
            c.DrawString(string.IsNullOrEmpty(_vessValue[i]) ? "--" : _vessValue[i], r.X + r.Width * 0.46f, r.Y, r.Width * 0.54f, r.Height, HorizontalAlignment.Right, VerticalAlignment.Center);
        }
        int needle = 0;
        for (int i = 0; i < VessSlots.Length; i++)
        {
            if (!VessSlots[i].Needle) continue;
            if (needle < _vessNeedles.Count) _vessNeedles[needle].DrawNeedle(c, hits[i]);
            needle++;
        }

        c.FontColor = Color.FromArgb("#66706A");
        c.Font = Microsoft.Maui.Graphics.Font.Default;
        c.FontSize = 11;
        c.DrawString("Hold a dial or a screen line to choose what it shows",
            view.X, p.Bottom + 4, view.Width, 18, HorizontalAlignment.Center, VerticalAlignment.Center);
        return hits;
    }

    private static RectF Union(RectF a, RectF b)
    {
        float left = Math.Min(a.Left, b.Left), top = Math.Min(a.Top, b.Top);
        return new RectF(left, top, Math.Max(a.Right, b.Right) - left, Math.Max(a.Bottom, b.Bottom) - top);
    }

    private void EnsureVessImage()
    {
        if (_vessImage is not null || _vessImageState != 0) return;
        _vessImageState = 1;
        _ = Task.Run(async () =>
        {
            IImage? img = null;
            try
            {
                using var s = await FileSystem.OpenAppPackageFileAsync("vess_cluster.png");
                img = PlatformImage.FromStream(s);
            }
            catch { img = null; }
            _vessImage = img;
            _vessImageState = img is null ? 3 : 2;
            if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(Invalidate);
            else Invalidate();
        });
    }
}
