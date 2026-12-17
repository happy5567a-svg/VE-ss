using System.Numerics;
using GTScan.Services;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Graphics.Platform;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;
using IImage = Microsoft.Maui.Graphics.IImage;

namespace GTScan.Controls;

/// <summary>
/// App-wide "lit" state for badge icons: false until a vehicle is connected. The Hub sets
/// it from the connection; every <see cref="BadgeIcon"/> that doesn't set Lit itself
/// follows it, on every page.
/// </summary>
public static class IconLight
{
    private static bool _connected;

    public static event Action? Changed;

    public static bool Connected
    {
        get => _connected;
        set
        {
            if (_connected == value) return;
            _connected = value;
            Changed?.Invoke();
        }
    }

    /// <summary>Redraws every badge, e.g. after Settings → Icon colour changes.</summary>
    public static void Refresh() => Changed?.Invoke();
}

/// <summary>
/// A round badge with a line icon, drawn in code so it can change colour live: white on
/// a black disc while nothing is connected, then a rich blue or green disc (Settings →
/// Icon colour when connected) once the car is connected. Sharp at any size.
/// </summary>
public sealed class BadgeIcon : GraphicsView, IDrawable
{
    // Disc, ring, ring opacity, glyph.
    private static readonly (Color Disc, Color Ring, float RingAlpha, Color Glyph) Unlit =
        (Color.FromArgb("#0D1117"), Colors.White, 0.45f, Color.FromArgb("#F2F4F8"));

    /// <summary>Neon colour per Settings → Icon colour; the drawn badges and the pack art share it.</summary>
    private static readonly Dictionary<string, Color> Neon = new()
    {
        ["Blue"] = Color.FromArgb("#1F6BFF"),
        ["Green"] = Color.FromArgb("#00D45A"),
        ["Cyan"] = Color.FromArgb("#00C8E8"),
        ["Purple"] = Color.FromArgb("#9B4DFF"),
        ["Red"] = Color.FromArgb("#FF2E3B"),
        ["Orange"] = Color.FromArgb("#FF7A00"),
    };

    private static (Color Disc, Color Ring, float RingAlpha, Color Glyph) LitPalette(Color c) =>
        (Mix(Colors.Black, c, 0.18f), c, 1f, Mix(c, Colors.White, 0.35f));

    /// <summary>This badge's lit colour: its own module/section colour, or the one Settings colour.</summary>
    private Color AccentColour()
    {
        string colour = AppSettings.IconColour;
        if (colour == IconPalette.PerModule) return IconPalette.Accent(Glyphs.Resolve(Glyph) ?? PackKey(Glyph) ?? Glyph);
        return Neon.TryGetValue(colour, out var n) ? n : Neon["Blue"];
    }

    // The pack art comes in three cell sizes (192, 128 and 96 px); the smallest one that
    // still covers the badge's real pixel size is drawn, so the art is never squashed
    // more than a little at draw time. That squashing is what made small badges soft.
    private static string SheetFile(string set, float sizeDp)
    {
        double density = DeviceDisplay.Current.MainDisplayInfo.Density;
        if (density <= 0) density = 3;
        double px = sizeDp * density;
        string suffix = px <= 100 ? "_96" : px <= 136 ? "_128" : "";
        return $"badges_{set}{suffix}.webp";
    }

    // Icon pack art: one sheet per colour in Resources/Raw/badges (badges_off.webp is the
    // white set, badges_blue.webp etc. the lit sets), 6 badges of 192 px per row in this order.
    // Each sheet loads once and is shared by every badge; a key with no art falls back to
    // the drawn icon.
    private const int PackColumns = 6;
    private static readonly string[] PackKeys =
    {
        "icon_ecm", "icon_tcm", "icon_ebcm", "icon_bcm", "icon_ipc", "icon_radio", "icon_sdm", "icon_ecc", "icon_module",
        "hub_codes", "hub_modulediag", "hub_fullscan", "hub_live", "hub_gauges", "hub_datalog", "hub_charging",
        "hub_vehicleinfo", "hub_readiness", "hub_mode06", "hub_precheck", "hub_logger", "hub_sniffer", "hub_terminal",
        "hub_binviewer", "hub_routines", "hub_actuators", "hub_immo", "hub_rescan", "hub_settings",
        "back", "car", "plug", "unlink", "wrench", "volts", "live",
        "hub_probe", "hub_capture", "hub_reference", "hub_sandbox", "icon_eps", "icon_sas", "icon_menu", "unplug", "link", "hub_o2",
    };

    private static readonly Dictionary<string, IImage?> PackImages = new();
    private static readonly HashSet<string> PackLoading = new();

    private static string? PackKey(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        string bare = Path.GetFileNameWithoutExtension(name);
        foreach (var k in new[] { bare, "hub_" + bare, "icon_" + bare })
        {
            if (Array.IndexOf(PackKeys, k) >= 0) return k;
        }
        return null;
    }

    /// <summary>GT Scan New: raised once per picture when it finishes loading; only badges waiting for it redraw.</summary>
    private static event Action<string>? PackLoaded;

    // The pictures this badge asked for that weren't loaded yet.
    private readonly HashSet<string> _waitingFor = new();

    private IImage? PackImage(string file)
    {
        lock (PackImages)
        {
            if (PackImages.TryGetValue(file, out var img)) return img;
            _waitingFor.Add(file);
            if (!PackLoading.Add(file)) return null;
        }
        _ = Task.Run(async () =>
        {
            IImage? img = null;
            try
            {
                using var s = await FileSystem.OpenAppPackageFileAsync("badges/" + file);
                img = PlatformImage.FromStream(s);
            }
            catch { }
            lock (PackImages) { PackImages[file] = img; PackLoading.Remove(file); }
            // GT Scan called IconLight.Refresh() here, which re-animated every badge in the app for each
            // picture that loaded. Now only the badges waiting for this picture redraw, once.
            PackLoaded?.Invoke(file);
        });
        return null;
    }

    public static readonly BindableProperty GlyphProperty =
        BindableProperty.Create(nameof(Glyph), typeof(string), typeof(BadgeIcon), null, propertyChanged: Redraw);

    /// <summary>Optional different icon while lit (e.g. plug → unplug).</summary>
    public static readonly BindableProperty LitGlyphProperty =
        BindableProperty.Create(nameof(LitGlyph), typeof(string), typeof(BadgeIcon), null, propertyChanged: Redraw);

    /// <summary>Null follows <see cref="IconLight.Connected"/>; true/false forces it (module tiles).</summary>
    public static readonly BindableProperty LitProperty =
        BindableProperty.Create(nameof(Lit), typeof(bool?), typeof(BadgeIcon), null, propertyChanged: (b, _, _) => ((BadgeIcon)b).UpdateLit());

    /// <summary>False draws the icon alone, without the round disc.</summary>
    public static readonly BindableProperty ShowBadgeProperty =
        BindableProperty.Create(nameof(ShowBadge), typeof(bool), typeof(BadgeIcon), true, propertyChanged: Redraw);

    public string? Glyph { get => (string?)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string? LitGlyph { get => (string?)GetValue(LitGlyphProperty); set => SetValue(LitGlyphProperty, value); }
    public bool? Lit { get => (bool?)GetValue(LitProperty); set => SetValue(LitProperty, value); }
    public bool ShowBadge { get => (bool)GetValue(ShowBadgeProperty); set => SetValue(ShowBadgeProperty, value); }

    /// <summary>Settings → Icon style: your icon pack art, or the plain drawn icons.</summary>
    private static bool UsePack => AppSettings.IconStyle == "Icon pack";

    /// <summary>Settings → Icon style "Automotive": filled dash-light glyphs where there is one.</summary>
    private static bool UseAuto => AppSettings.IconStyle == "Automotive";

    /// <summary>Settings → Icon style "Illustrated" (ui1): full-colour art where there is one, the icon pack otherwise.</summary>
    private static bool UseIllustrated => AppSettings.IconStyle is "Illustrated" or "Pixel art" or "Neon";

    // Illustrated art in Resources/Raw/badges/illustrated (192 px PNGs): icon key → picture.
    // Keys with no picture fall back to the icon pack.
    private static readonly Dictionary<string, string> Illustrated = new()
    {
        ["icon_ecm"] = "ecm", ["icon_tcm"] = "tcm", ["icon_ebcm"] = "ebcm", ["icon_bcm"] = "bcm", ["icon_ipc"] = "ipc",
        ["icon_radio"] = "head_unit", ["icon_ecc"] = "climate_panel",
        ["icon_tdm"] = "tdm", ["icon_rfa"] = "rfa", ["icon_hvac"] = "hvac",
        ["hub_codes"] = "dtc_rpm", ["hub_fullscan"] = "obd_tech2", ["hub_live"] = "pid_data", ["hub_datalog"] = "data_logger",
        ["hub_logger"] = "log_analysis", ["hub_binviewer"] = "bin_folders", ["hub_gauges"] = "cluster_v8_red", ["car"] = "engine_308",
    };

    // Keys that only the illustrated set has a picture for: the other styles draw this stand-in.
    private static readonly Dictionary<string, string> StandIns = new()
    {
        ["icon_tdm"] = "icon_bcm", ["icon_rfa"] = "icon_bcm", ["icon_hvac"] = "icon_ecc",
    };

    /// <summary>The key the drawn / pack / automotive styles use for <paramref name="name"/> (TDM and RFA → BCM).</summary>
    public static string? Alias(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        string bare = Path.GetFileNameWithoutExtension(name.Trim());
        return StandIns.TryGetValue(bare, out var s) ? s : name;
    }

    private static string? IllustratedFile(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string bare = Path.GetFileNameWithoutExtension(name.Trim());
        foreach (var k in new[] { bare, "hub_" + bare, "icon_" + bare })
            if (Illustrated.TryGetValue(k, out var file)) return ArtPacks.Resolve(file);   // Pixel art / Neon packs, else illustrated
        return null;
    }

    private double _amount;          // 0 = white, 1 = fully lit; animated between
    private PathF? _path;
    private string? _pathKey;

    public BadgeIcon()
    {
        Drawable = this;
        BackgroundColor = Colors.Transparent;
        InputTransparent = true;
        WidthRequest = 48;
        HeightRequest = 48;
        _amount = TargetLit ? 1 : 0;
        Loaded += (_, _) => { IconLight.Changed += OnLightChanged; PackLoaded += OnPackLoaded; UpdateLit(animate: false); };
        Unloaded += (_, _) => { IconLight.Changed -= OnLightChanged; PackLoaded -= OnPackLoaded; };
    }

    // App buttons that work without a car are coloured from launch; car and module icons
    // wait for a connection.
    private static readonly HashSet<string> AlwaysLit = new() { "hub_settings", "back", "icon_menu", "wrench", "hub_rescan" };

    private bool TargetLit =>
        (Lit ?? (IconLight.Connected || AlwaysLit.Contains(Glyphs.Resolve(Glyph) ?? PackKey(Glyph) ?? ""))) &&
        AppSettings.IconColour != "White";

    private static void Redraw(BindableObject b, object o, object n) => ((BadgeIcon)b).Invalidate();

    private void OnLightChanged()
    {
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(() => UpdateLit());
        else UpdateLit();
    }

    private void OnPackLoaded(string file)
    {
        lock (PackImages) { if (!_waitingFor.Remove(file)) return; }
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(Invalidate);
        else Invalidate();
    }

    private void UpdateLit(bool animate = true)
    {
        double target = TargetLit ? 1 : 0;
        // Lit state unchanged (e.g. a colour setting changed): one redraw, no 320 ms animation.
        if (Math.Abs(target - _amount) < 0.001 && !this.AnimationIsRunning("BadgeLit"))
        {
            Invalidate();
            return;
        }
        this.AbortAnimation("BadgeLit");
        if (!animate || !AppSettings.Animations || !IsLoaded)
        {
            _amount = target;
            Invalidate();
            return;
        }
        new Animation(v => { _amount = v; Invalidate(); }, _amount, target, Easing.CubicOut)
            .Commit(this, "BadgeLit", length: 320);
    }

    public void Draw(ICanvas canvas, RectF rect)
    {
        float size = Math.Min(rect.Width, rect.Height);
        if (size < 6) return;
        float cx = rect.Center.X, cy = rect.Center.Y;
        float t = (float)Math.Clamp(_amount, 0, 1);
        canvas.Antialias = true;

        if (UseIllustrated && DrawIllustrated(canvas, cx, cy, size, t)) return;
        if (ShowBadge && (UsePack || UseIllustrated) && DrawPack(canvas, cx, cy, size, t)) return;

        var accent = AccentColour();
        var lit = LitPalette(accent);
        Color disc = Mix(Unlit.Disc, lit.Disc, t);
        Color ring = Mix(Unlit.Ring.WithAlpha(Unlit.RingAlpha), lit.Ring.WithAlpha(lit.RingAlpha), t);
        Color glyph = Mix(Unlit.Glyph, lit.Glyph, t);

        float glyphSize = size;
        if (ShowBadge)
        {
            // Inset a little so the lit glow ring has room inside the view.
            float ringWidth = Math.Max(1.25f, size / 24f);
            float r = size / 2f - Math.Max(ringWidth / 2f + 0.5f, size * 0.05f);
            var box = new RectF(cx - r, cy - r, 2 * r, 2 * r);

            // Disc: lit from the top left, darker at the rim.
            canvas.SaveState();
            canvas.SetFillPaint(new RadialGradientPaint
            {
                StartColor = Mix(disc, accent, 0.10f + 0.22f * t),
                EndColor = Mix(disc, Colors.Black, 0.35f),
                Center = new Point(0.35, 0.28),
                Radius = 0.85,
            }, box);
            canvas.FillCircle(cx, cy, r);
            canvas.RestoreState();

            // Ring, with a soft glow in the badge colour once lit.
            canvas.SaveState();
            if (t > 0.01f) canvas.SetShadow(SizeF.Zero, size / 7f, accent.WithAlpha(0.85f * t));
            canvas.StrokeColor = ring;
            canvas.StrokeSize = ringWidth;
            canvas.DrawCircle(cx, cy, r);
            canvas.RestoreState();

            // Glass highlight along the top of the disc.
            float hi = r - ringWidth * 1.6f;
            canvas.StrokeColor = Colors.White.WithAlpha(0.10f + 0.10f * t);
            canvas.StrokeSize = Math.Max(1f, ringWidth * 0.75f);
            canvas.StrokeLineCap = LineCap.Round;
            canvas.DrawArc(cx - hi, cy - hi, 2 * hi, 2 * hi, 150, 30, true, false);

            glyphSize = size * 0.54f;
        }

        string? key = Glyphs.Resolve(Alias(t >= 0.5f && !string.IsNullOrEmpty(LitGlyph) ? LitGlyph : Glyph));

        // Automotive set: a filled glyph, a touch bigger because it has no stroke width.
        if (UseAuto && key is not null && IconPalette.AutoGlyphs.TryGetValue(key, out var autoData))
        {
            float autoSize = ShowBadge ? size * 0.58f : size;
            var fill = PathFor("auto:" + key, autoData, autoSize, cx, cy);
            if (fill is null) return;
            canvas.SaveState();
            if (t > 0.01f) canvas.SetShadow(SizeF.Zero, size / 10f, accent.WithAlpha(0.7f * t));
            canvas.FillColor = glyph;
            canvas.FillPath(fill);
            canvas.RestoreState();
            return;
        }

        var path = key is not null && Glyphs.Paths.TryGetValue(key, out var data) ? PathFor(key, data, glyphSize, cx, cy) : null;
        if (path is null) return;

        canvas.SaveState();
        if (t > 0.01f) canvas.SetShadow(SizeF.Zero, size / 12f, accent.WithAlpha(0.6f * t));
        canvas.StrokeColor = glyph;
        canvas.StrokeSize = Math.Max(1.4f, 2.25f * glyphSize / 24f);
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.DrawPath(path);
        canvas.RestoreState();
    }

    // Illustrated: the picture in full colour (never recoloured); lit adds the badge glow behind it.
    private bool DrawIllustrated(ICanvas canvas, float cx, float cy, float size, float t)
    {
        string? file = IllustratedFile(t >= 0.5f && !string.IsNullOrEmpty(LitGlyph) ? LitGlyph : Glyph) ?? IllustratedFile(Glyph);
        if (file is null) return false;
        var img = PackImage(file);
        if (img is null) return false;   // still loading (redraws when it arrives) or missing: the pack art meanwhile
        float s = size * 0.94f;
        canvas.SaveState();
        // Glow: a soft radial fill behind the picture instead of a blurred shadow, which was blurred
        // again on every redraw and can force the view into software rendering.
        if (t > 0.01f)
        {
            var c = AccentColour();
            var box = new RectF(cx - size / 2f, cy - size / 2f, size, size);
            canvas.SetFillPaint(new RadialGradientPaint
            {
                Center = new Point(0.5, 0.5),
                Radius = 0.5,
                GradientStops = new[] { new PaintGradientStop(0.55f, c.WithAlpha(0.55f * t)), new PaintGradientStop(1f, c.WithAlpha(0f)) },
            }, box);
            canvas.FillEllipse(box);
        }
        canvas.DrawImage(img, cx - s / 2f, cy - s / 2f, s, s);
        canvas.RestoreState();
        return true;
    }

    // Cross-fades the white art into the coloured art as the badge lights up.
    private bool DrawPack(ICanvas canvas, float cx, float cy, float size, float t)
    {
        int offIndex = Array.IndexOf(PackKeys, PackKey(Alias(Glyph)));
        if (offIndex < 0) return false;
        int litIndex = Array.IndexOf(PackKeys, PackKey(Alias(!string.IsNullOrEmpty(LitGlyph) ? LitGlyph : Glyph)));
        if (litIndex < 0) litIndex = offIndex;

        var off = PackImage(SheetFile("off", size));
        string colour = AppSettings.IconColour;
        IImage? on = colour == IconPalette.PerModule ? PackImage(SheetFile("coded", size))
            : Neon.ContainsKey(colour) ? PackImage(SheetFile(colour.ToLowerInvariant(), size))
            : null;
        if (off is null && on is null) return false;

        if (off is not null && t < 1f) DrawCell(canvas, off, offIndex, cx, cy, size, on is null ? 1f : 1f - t);
        if (on is not null && t > 0f) DrawCell(canvas, on, litIndex, cx, cy, size, t);
        return true;
    }

    // Draws one badge out of a sheet: the whole sheet is drawn scaled and offset, clipped
    // to this badge's square.
    private static void DrawCell(ICanvas canvas, IImage sheet, int index, float cx, float cy, float size, float alpha)
    {
        int rows = (PackKeys.Length + PackColumns - 1) / PackColumns;
        float x = cx - size / 2f, y = cy - size / 2f;
        int col = index % PackColumns, row = index / PackColumns;
        canvas.SaveState();
        canvas.ClipRectangle(x, y, size, size);
        canvas.Alpha = alpha;
        canvas.DrawImage(sheet, x - col * size, y - row * size, PackColumns * size, rows * size);
        canvas.RestoreState();
    }

    // The outline is scaled and centred once per size, then reused for every frame.
    private PathF? PathFor(string key, string data, float glyphSize, float cx, float cy)
    {
        string cacheKey = $"{key}|{glyphSize:0.##}|{cx:0.##}|{cy:0.##}";
        if (_path is not null && _pathKey == cacheKey) return _path;

        var path = PathBuilder.Build(data);
        float scale = glyphSize / 24f;
        path.Transform(Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(cx - glyphSize / 2f, cy - glyphSize / 2f));
        _path = path;
        _pathKey = cacheKey;
        return path;
    }

    private static Color Mix(Color a, Color b, float t) => new(
        a.Red + (b.Red - a.Red) * t,
        a.Green + (b.Green - a.Green) * t,
        a.Blue + (b.Blue - a.Blue) * t,
        a.Alpha + (b.Alpha - a.Alpha) * t);
}
