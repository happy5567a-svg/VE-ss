using System.Globalization;
using GTScan.Controls.DashTheme;
using GTScan.Models;
using GTScan.Services;
using Microsoft.Maui.Dispatching;

namespace GTScan.Controls;

/// <summary>
/// dashtheme1: one gauge drawn entirely as vectors in the current gauge theme (Services/DashThemeService):
/// radial dial, analog meter, bar, digital box or graph. Sharp at any size because nothing is a bitmap.
///
/// It takes the same bindable properties as <see cref="SfDialGauge"/> and <see cref="SfBarGauge"/>, so a
/// page swaps one for the other without touching its bindings. Two things keep it smooth:
///   • every colour is turned into a Color once, when the theme, the gauge's colour edits or its limits
///     change, never while drawing; the scale, bands and tick labels are laid out once per size;
///   • a new reading only moves the needle's target. One shared frame clock, paced to the display (at
///     most 90 Hz), eases every gauge towards its target and redraws it, and stops when all have settled.
/// </summary>
public sealed class ThemedGauge : GraphicsView, IDrawable
{
    // ---- Properties shared with SfDialGauge / SfBarGauge (same names and defaults) ----

    public static readonly BindableProperty ValueProperty = Prop(nameof(Value), 0.0, (g, _) => g.OnReading());
    public static readonly BindableProperty MinValueProperty = Prop(nameof(MinValue), 0.0, Restyle);
    public static readonly BindableProperty MaxValueProperty = Prop(nameof(MaxValue), 100.0, Restyle);
    public static readonly BindableProperty TitleProperty = Prop(nameof(Title), "", Relayout);
    public static readonly BindableProperty UnitProperty = Prop(nameof(Unit), "", Relayout);
    public static readonly BindableProperty PrimaryColorProperty = Prop(nameof(PrimaryColor), Color.FromArgb("#00E5FF"), Restyle);
    public static readonly BindableProperty WarningThresholdProperty = Prop(nameof(WarningThreshold), double.MaxValue, Restyle);
    public static readonly BindableProperty DangerThresholdProperty = Prop(nameof(DangerThreshold), double.MaxValue, Restyle);
    public static readonly BindableProperty PeakValueProperty = Prop(nameof(PeakValue), double.NaN, Redraw);
    public static readonly BindableProperty SweepAngleProperty = Prop(nameof(SweepAngle), 270.0, Relayout);
    public static readonly BindableProperty MajorTickCountProperty = Prop(nameof(MajorTickCount), 0, Relayout);
    public static readonly BindableProperty ColorModeProperty = Prop(nameof(ColorMode), GaugeColorMode.Zones, Restyle);
    public static readonly BindableProperty SchemeProperty = Prop(nameof(Scheme), GaugeScheme.Mono, Restyle);
    public static readonly BindableProperty ShowNeedleProperty = Prop(nameof(ShowNeedle), true, Relayout);
    public static readonly BindableProperty ShowBarProperty = Prop(nameof(ShowBar), true, Relayout);
    public static readonly BindableProperty ShowScaleProperty = Prop(nameof(ShowScale), true, Relayout);
    public static readonly BindableProperty SegmentsProperty = Prop(nameof(Segments), 0, Relayout);
    public static readonly BindableProperty BigReadoutProperty = Prop(nameof(BigReadout), false, Relayout);
    public static readonly BindableProperty ArcWidthProperty = Prop(nameof(ArcWidth), 0.09, Relayout);
    public static readonly BindableProperty LimitKeyProperty = Prop<string?>(nameof(LimitKey), null, Restyle);
    public static readonly BindableProperty ShowBandsProperty = Prop(nameof(ShowBands), false, Relayout);
    public static readonly BindableProperty SecondValueProperty = Prop(nameof(SecondValue), double.NaN, Redraw);
    public static readonly BindableProperty ReadoutOfMaxProperty = Prop(nameof(ReadoutOfMax), false, Redraw);
    public static readonly BindableProperty VerticalProperty = Prop(nameof(Vertical), false, Relayout);
    public static readonly BindableProperty ThicknessProperty = Prop(nameof(Thickness), 10.0, Relayout);

    // ---- Theme properties ----

    public static readonly BindableProperty FormProperty = Prop(nameof(Form), ThemeGaugeForm.Dial, Restyle);
    /// <summary>The reading this gauge shows, as a live key: picks the theme's own gauge for it. Defaults to LimitKey.</summary>
    public static readonly BindableProperty ThemeKeyProperty = Prop<string?>(nameof(ThemeKey), null, Restyle);
    /// <summary>Where this gauge's colour edits are saved ("dash.…", "live.rpm", "o2.b1s1", "vdash.…"). Empty: no edits.</summary>
    public static readonly BindableProperty GaugeIdProperty = Prop<string?>(nameof(GaugeId), null, Restyle);
    /// <summary>A theme screen hands each gauge its exact pack definition (range, bands, text boxes).</summary>
    public static readonly BindableProperty ThemeDefProperty = Prop<ThemeGaugeDef?>(nameof(ThemeDef), null, Restyle);
    /// <summary>Title, value and unit drawn by the gauge itself. Off where the page has its own labels (bar tiles).</summary>
    public static readonly BindableProperty ShowTextProperty = Prop(nameof(ShowText), true, Relayout);
    /// <summary>Decimal places for the drawn value; -1 picks from the scale.</summary>
    public static readonly BindableProperty DecimalsProperty = Prop(nameof(Decimals), -1, Relayout);
    /// <summary>Long-press opens this gauge's colour editor (pages where the card has no long-press of its own).</summary>
    public static readonly BindableProperty EditOnLongPressProperty = Prop(nameof(EditOnLongPress), false, (g, _) => g.UpdateLongPress());

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double MinValue { get => (double)GetValue(MinValueProperty); set => SetValue(MinValueProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public Color PrimaryColor { get => (Color)GetValue(PrimaryColorProperty); set => SetValue(PrimaryColorProperty, value); }
    public double WarningThreshold { get => (double)GetValue(WarningThresholdProperty); set => SetValue(WarningThresholdProperty, value); }
    public double DangerThreshold { get => (double)GetValue(DangerThresholdProperty); set => SetValue(DangerThresholdProperty, value); }
    public double PeakValue { get => (double)GetValue(PeakValueProperty); set => SetValue(PeakValueProperty, value); }
    public double SweepAngle { get => (double)GetValue(SweepAngleProperty); set => SetValue(SweepAngleProperty, value); }
    public int MajorTickCount { get => (int)GetValue(MajorTickCountProperty); set => SetValue(MajorTickCountProperty, value); }
    public GaugeColorMode ColorMode { get => (GaugeColorMode)GetValue(ColorModeProperty); set => SetValue(ColorModeProperty, value); }
    public GaugeScheme Scheme { get => (GaugeScheme)GetValue(SchemeProperty); set => SetValue(SchemeProperty, value); }
    public bool ShowNeedle { get => (bool)GetValue(ShowNeedleProperty); set => SetValue(ShowNeedleProperty, value); }
    public bool ShowBar { get => (bool)GetValue(ShowBarProperty); set => SetValue(ShowBarProperty, value); }
    public bool ShowScale { get => (bool)GetValue(ShowScaleProperty); set => SetValue(ShowScaleProperty, value); }
    public int Segments { get => (int)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public bool BigReadout { get => (bool)GetValue(BigReadoutProperty); set => SetValue(BigReadoutProperty, value); }
    public double ArcWidth { get => (double)GetValue(ArcWidthProperty); set => SetValue(ArcWidthProperty, value); }
    public string? LimitKey { get => (string?)GetValue(LimitKeyProperty); set => SetValue(LimitKeyProperty, value); }
    public bool ShowBands { get => (bool)GetValue(ShowBandsProperty); set => SetValue(ShowBandsProperty, value); }
    public double SecondValue { get => (double)GetValue(SecondValueProperty); set => SetValue(SecondValueProperty, value); }
    public bool ReadoutOfMax { get => (bool)GetValue(ReadoutOfMaxProperty); set => SetValue(ReadoutOfMaxProperty, value); }
    public bool Vertical { get => (bool)GetValue(VerticalProperty); set => SetValue(VerticalProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public ThemeGaugeForm Form { get => (ThemeGaugeForm)GetValue(FormProperty); set => SetValue(FormProperty, value); }
    public string? ThemeKey { get => (string?)GetValue(ThemeKeyProperty); set => SetValue(ThemeKeyProperty, value); }
    public string? GaugeId { get => (string?)GetValue(GaugeIdProperty); set => SetValue(GaugeIdProperty, value); }
    public ThemeGaugeDef? ThemeDef { get => (ThemeGaugeDef?)GetValue(ThemeDefProperty); set => SetValue(ThemeDefProperty, value); }
    public bool ShowText { get => (bool)GetValue(ShowTextProperty); set => SetValue(ShowTextProperty, value); }
    public int Decimals { get => (int)GetValue(DecimalsProperty); set => SetValue(DecimalsProperty, value); }
    public bool EditOnLongPress { get => (bool)GetValue(EditOnLongPressProperty); set => SetValue(EditOnLongPressProperty, value); }

    private static BindableProperty Prop<T>(string name, T def, Action<ThemedGauge, object?>? changed = null) =>
        BindableProperty.Create(name, typeof(T), typeof(ThemedGauge), def,
            propertyChanged: (b, _, n) => { try { changed?.Invoke((ThemedGauge)b, n); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"ThemedGauge.{name}: {ex.Message}"); } });

    private static void Restyle(ThemedGauge g, object? _) { g._styleDirty = true; g.RequestFrame(); }
    private static void Relayout(ThemedGauge g, object? _) { g._layoutDirty = true; g.RequestFrame(); }
    private static void Redraw(ThemedGauge g, object? _) => g.RequestFrame();

    /// <summary>The look this gauge is drawn with right now (for the colour editor's preview).</summary>
    public string ThemeName => DashThemeService.Current.Name;

    public ThemedGauge()
    {
        Drawable = this;
        BackgroundColor = Colors.Transparent;
        MinimumHeightRequest = 12;
        _ = DashThemeService.EnsureLoadedAsync();
        Loaded += (_, _) => { DashThemeService.Changed += OnThemeChanged; _styleDirty = true; RequestFrame(); };
        Unloaded += (_, _) => { DashThemeService.Changed -= OnThemeChanged; GaugeClock.Remove(this); };
    }

    private void OnThemeChanged() { _styleDirty = true; RequestFrame(); }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        _layoutDirty = true;
    }

    // ------------------------------------------------------------------
    // Readings, smoothing and the shared frame clock
    // ------------------------------------------------------------------

    private double _target, _shown;
    private bool _primed;
    private double _sessMin = double.NaN, _sessMax = double.NaN, _sum;
    private long _count;
    private double _timeConstantMs = 70;
    private bool _sweeping;
    private readonly Queue<(long T, double V)> _trace = new();
    private const int TraceWindowMs = 30_000;

    private void OnReading()
    {
        double v = Value;
        if (double.IsNaN(v) || double.IsInfinity(v)) return;
        if (!MainThread.IsMainThread) { MainThread.BeginInvokeOnMainThread(OnReading); return; }

        if (double.IsNaN(_sessMin) || v < _sessMin) _sessMin = v;
        if (double.IsNaN(_sessMax) || v > _sessMax) _sessMax = v;
        _sum += v;
        _count++;
        if (Form == ThemeGaugeForm.Graph) AddTrace(v);
        if (_sweeping) return;
        SetTarget(v);
    }

    private void SetTarget(double v)
    {
        _target = v;
        if (!_primed || !AppSettings.Animations)
        {
            _primed = true;
            _shown = v;
        }
        RequestFrame();
    }

    private void AddTrace(double v)
    {
        long now = Environment.TickCount64;
        _trace.Enqueue((now, v));
        while (_trace.Count > 0 && now - _trace.Peek().T > TraceWindowMs) _trace.Dequeue();
        while (_trace.Count > 1200) _trace.Dequeue();
    }

    /// <summary>Forgets the session min / max / average and the graph trace.</summary>
    public void ResetStats()
    {
        _sessMin = _sessMax = double.NaN;
        _sum = 0;
        _count = 0;
        _trace.Clear();
        RequestFrame();
    }

    private void RequestFrame() => GaugeClock.Wake(this);

    /// <summary>One clock step: eases the needle; false once it has settled (the clock then lets it rest).</summary>
    internal bool Step(double dtMs)
    {
        double gap = _target - _shown;
        double eps = Math.Max(Math.Abs(MaxValue - MinValue) * 0.001, 1e-6);
        if (Math.Abs(gap) <= eps) { _shown = _target; return false; }
        _shown += gap * (1 - Math.Exp(-dtMs / _timeConstantMs));
        return true;
    }

    // A graph scrolls even while its value holds, but at about 20 frames a second, not the display's rate.
    private bool _scrollQueued;

    private void QueueScroll()
    {
        if (_scrollQueued || !IsLoaded) return;
        _scrollQueued = true;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), () =>
        {
            _scrollQueued = false;
            if (IsLoaded && IsVisible) RequestFrame();
        });
    }

    /// <summary>Runs the needle up to full scale and back once (~900 ms), like the other dials.</summary>
    public async Task SweepAsync()
    {
        if (_sweeping || !AppSettings.Animations) return;
        _sweeping = true;
        _timeConstantMs = 140;
        try
        {
            _primed = true;
            _target = MaxValue;
            RequestFrame();
            await Task.Delay(450);
            _target = Math.Clamp(Value, MinValue, MaxValue);
            RequestFrame();
            await Task.Delay(450);
        }
        finally
        {
            _timeConstantMs = 70;
            _sweeping = false;
            SetTarget(Value);
        }
    }

    // ------------------------------------------------------------------
    // Long-press → colour editor
    // ------------------------------------------------------------------

    private CommunityToolkit.Maui.Behaviors.TouchBehavior? _touch;

    private void UpdateLongPress()
    {
        if (EditOnLongPress && _touch is null)
        {
            _touch = new CommunityToolkit.Maui.Behaviors.TouchBehavior { LongPressCommand = new Command(() => _ = OpenEditorAsync()) };
            Behaviors.Add(_touch);
        }
        else if (!EditOnLongPress && _touch is not null)
        {
            Behaviors.Remove(_touch);
            _touch = null;
        }
    }

    /// <summary>Opens the colour editor for this gauge.</summary>
    public Task OpenEditorAsync() => Pages.GaugeColourPage.OpenAsync(this);

    /// <summary>The colours this gauge would use with no edits of its own: for the editor's swatches.</summary>
    internal (Color Background, Color Face, Color Needle, Color Fill, Color Normal, Color Warn, Color Danger, Color Ticks, Color Text) ThemeColours()
    {
        var pal = BuildPalette(ResolveDef(), null);
        return (pal.Background, pal.Face, pal.Needle, pal.Fill, pal.Normal, pal.Warn, pal.Danger, pal.Ticks, pal.Text);
    }

    /// <summary>The scale this gauge is drawn on (the editor offers the redline within it).</summary>
    internal (double Min, double Max) ScaleRange => (Math.Min(MinValue, MaxValue), Math.Max(MinValue, MaxValue));

    // ------------------------------------------------------------------
    // Style: the theme definition and the colours, rebuilt only when something changes
    // ------------------------------------------------------------------

    private bool _styleDirty = true, _layoutDirty = true;
    private int _stamp;
    private ThemeGaugeDef _def = new();
    private bool _matched;       // the theme has its own gauge for this reading
    private bool _classic;
    private Palette _pal = new();
    private GaugeLook? _ownLook;

    private sealed class Palette
    {
        public Color Background = Colors.Black, Face = Colors.DimGray, Outline = Colors.LightGray, Needle = Colors.Olive,
            NeedleOutline = Colors.Yellow, Fill = Colors.Yellow, Ticks = Colors.White, Text = Colors.White, Units = Colors.Silver,
            Normal = Color.FromRgb(0, 192, 0), Warn = Color.FromRgb(255, 160, 0), Danger = Colors.Red,
            MaxBack = Color.FromRgb(128, 0, 0), MaxText = Colors.Red, MinBack = Color.FromRgb(0, 128, 0), MinText = Color.FromRgb(0, 255, 0),
            AvgBack = Color.FromRgb(0, 0, 128), AvgText = Color.FromRgb(0, 0, 255), Track = Colors.DimGray, Dim = Colors.DimGray,
            SecondNeedle = Colors.LightGray;
        public bool TransparentBack;
        public List<Band> Bands = new();
    }

    private readonly record struct Band(double From, double To, Color Color, double Inner, double Outer, LimitLevel Level);

    private void EnsureStyle()
    {
        if (!_styleDirty && _stamp == DashThemeService.Stamp) return;
        _styleDirty = false;
        _stamp = DashThemeService.Stamp;
        _def = ResolveDef();
        _ownLook = DashThemeService.LookFor(GaugeId);
        _pal = BuildPalette(_def, _ownLook);
        _layoutDirty = true;
    }

    private ThemeGaugeDef ResolveDef()
    {
        var theme = DashThemeService.Current;
        _classic = theme.Name == DashThemeService.ClassicName;
        double min = MinValue, max = MaxValue > MinValue ? MaxValue : MinValue + 1;
        var form = Form;

        if (ThemeDef is { } given)
        {
            _matched = true;
            return given;
        }

        if (_classic)
        {
            _matched = false;
            return ClassicDef(form, min, max);
        }

        string? key = ThemeKey ?? LimitKey;
        var pid = DashThemeService.ForLiveKey(key);
        var own = pid is null ? null : theme.FindGauge(pid.SaeId, 0);
        if (own is not null)
        {
            _matched = true;
            own = ScaleToLive(own, pid!);
            var bands = own.Bands.Where(b => b.To > min && b.From < max)
                .Select(b => b with { From = Math.Max(b.From, min), To = Math.Min(b.To, max) }).ToList();
            return own.Clone(min, max, bands, form);
        }

        _matched = false;
        var look = theme.FirstOfForm(form) ?? theme.FirstOfForm(ThemeGaugeForm.Dial) ?? ClassicDef(form, min, max);
        return look.Clone(min, max, LimitBands(min, max), form);
    }

    // The pack's O2 voltage gauges run 0..100 (hundredths of a volt); GT Scan's O2 readings are volts.
    private static ThemeGaugeDef ScaleToLive(ThemeGaugeDef d, ThemePid pid)
    {
        if (pid.Unit != "V" || d.Max <= 5) return d;
        const double k = 0.01;
        return d.Clone(d.Min * k, d.Max * k, d.Bands.Select(b => b with { From = b.From * k, To = b.To * k }).ToList());
    }

    // Bands for a reading the theme has no gauge for: the shared limits (amber and red), else the page's thresholds.
    private List<ThemeBand> LimitBands(double min, double max)
    {
        var list = new List<ThemeBand>();
        if (PidLimits.For(LimitKey ?? ThemeKey) is { } limit)
        {
            foreach (var b in PidLimits.Clip(limit, min, max))
                if (b.Level != LimitLevel.Ok)
                    list.Add(new ThemeBand(b.From, b.To, b.Level == LimitLevel.Fault ? unchecked((int)0xFFFF0000) : unchecked((int)0xFFFF8000), 90, 100));
            return list;
        }
        double warn = WarningThreshold, danger = DangerThreshold;
        if (warn < max) list.Add(new ThemeBand(Math.Max(warn, min), danger < max ? Math.Max(danger, min) : max, unchecked((int)0xFFFF8000), 90, 100));
        if (danger < max) list.Add(new ThemeBand(Math.Max(danger, min), max, unchecked((int)0xFFFF0000), 90, 100));
        return list;
    }

    // GT Scan classic: the app's own card colours, the page's accent, the amber / red limit zones.
    private ThemeGaugeDef ClassicDef(ThemeGaugeForm form, double min, double max)
    {
        static int A(Color c) => unchecked((int)c.ToUint());
        var on = new ThemeText(true, 0, 0, 100, 20, 4, 4, "%s", A(UiKit.Text), 0, true, 30);
        return new ThemeGaugeDef
        {
            Form = form, Min = min, Max = max, Bands = LimitBands(min, max),
            Needle = new ThemeNeedle(true, 18, 78, A(PrimaryColor), A(PrimaryColor)),
            Large = new ThemeTicks(8, 10, 1.6, A(UiKit.Muted)), Medium = new ThemeTicks(1, 6, 1, A(UiKit.Muted)), Small = new ThemeTicks(1, 3, 1, A(UiKit.Muted)),
            TickLabels = on with { Format = "%.0f", FontArgb = A(UiKit.Muted), H = 8 },
            Title = on with { X = 15, Y = 86, W = 70, H = 12, FontArgb = A(UiKit.Muted) },
            Value = on with { X = 20, Y = 60, W = 60, H = 16, Format = "%.0f" },
            Units = on with { X = 20, Y = 75, W = 60, H = 9, FontArgb = A(UiKit.Text2) },
            TickNumberRadius = 68,
            BackgroundArgb = 0, FaceArgb = 0, OutlineArgb = 0, OutlineWidth = 0,
            ShowPivot = true,
        };
    }

    private Palette BuildPalette(ThemeGaugeDef d, GaugeLook? own)
    {
        static Color C(int argb) => Color.FromUint(unchecked((uint)argb));
        var p = new Palette
        {
            Background = C(d.BackgroundArgb),
            Face = C(d.FaceArgb),
            Outline = C(d.OutlineArgb),
            Needle = C(d.Needle.Argb),
            NeedleOutline = C(d.Needle.OutlineArgb),
            Ticks = C(d.Large.Argb),
            Text = C(d.Value.Active ? d.Value.FontArgb : d.Title.FontArgb),
            Units = C(d.Units.FontArgb),
            MaxBack = C(d.ValueMax.BackArgb), MaxText = C(d.ValueMax.FontArgb),
            MinBack = C(d.ValueMin.BackArgb), MinText = C(d.ValueMin.FontArgb),
            AvgBack = C(d.ValueAvg.BackArgb), AvgText = C(d.ValueAvg.FontArgb),
            TransparentBack = _classic || (d.BackgroundArgb >> 24) == 0,
        };
        p.Fill = _classic ? PrimaryColor : p.NeedleOutline;
        if (_classic) { p.Track = UiKit.Edge; p.Units = UiKit.Text2; }
        else p.Track = Blend(p.Face, p.Outline, 0.18);

        // Zone colours: the theme's own band colours by meaning, else the app's.
        var bands = d.Bands.Select(b => new Band(b.From, b.To, C(b.Argb), b.Inner, b.Outer, LevelOf(b.Argb))).ToList();
        p.Normal = bands.FirstOrDefault(b => b.Level == LimitLevel.Ok).Color ?? (_classic ? PidLimits.OkColor : Color.FromRgb(0, 192, 0));
        p.Warn = bands.FirstOrDefault(b => b.Level == LimitLevel.Warn).Color ?? (_classic ? PidLimits.WarnColor : Color.FromRgb(255, 160, 0));
        p.Danger = bands.FirstOrDefault(b => b.Level == LimitLevel.Fault).Color ?? (_classic ? PidLimits.FaultColor : Colors.Red);

        // The defaults for all gauges, then this gauge's own edits on top.
        foreach (var look in new[] { DashThemeService.Defaults, own })
        {
            if (look is null) continue;
            p.Background = Hex(look.Background) ?? p.Background;
            if (look.Background is not null) p.TransparentBack = false;
            p.Face = Hex(look.Face) ?? p.Face;
            if (Hex(look.Needle) is { } n) { p.Needle = n; p.NeedleOutline = n; }
            p.Fill = Hex(look.Fill) ?? p.Fill;
            p.Normal = Hex(look.Normal) ?? p.Normal;
            p.Warn = Hex(look.Warning) ?? p.Warn;
            p.Danger = Hex(look.Danger) ?? p.Danger;
            p.Ticks = Hex(look.Ticks) ?? p.Ticks;
            if (Hex(look.Text) is { } t) { p.Text = t; p.Units = t.WithAlpha(0.75f); }
        }
        if (_classic && Hex(own?.Face) is null && Hex(DashThemeService.Defaults.Face) is null) p.Face = Colors.Transparent;

        bands = bands.Select(b => b with { Color = b.Level switch { LimitLevel.Fault => p.Danger, LimitLevel.Warn => p.Warn, _ => p.Normal } }).ToList();

        // Redline: the red zone starts there; amber stops at it.
        double? red = own?.Redline ?? DashThemeService.Defaults.Redline;
        if (red is { } r && r > d.Min && r < d.Max)
        {
            double inner = bands.FirstOrDefault(b => b.Level == LimitLevel.Fault).Inner is var i and > 0 ? i : 90;
            bands = bands.Where(b => b.Level != LimitLevel.Fault)
                .Select(b => b.Level == LimitLevel.Warn && b.To > r ? b with { To = r } : b)
                .Where(b => b.To > b.From).ToList();
            bands.Add(new Band(r, d.Max, p.Danger, inner, 100, LimitLevel.Fault));
        }
        p.Bands = bands;
        p.Dim = p.Track.WithAlpha(0.55f);
        p.SecondNeedle = Blend(p.Ticks, p.Face, 0.35);
        return p;
    }

    private static Color? Hex(string? hex) => AppSettings.ParseHexColour(hex);

    private static Color Blend(Color a, Color b, double t) =>
        Color.FromRgba(a.Red + (b.Red - a.Red) * t, a.Green + (b.Green - a.Green) * t, a.Blue + (b.Blue - a.Blue) * t, 1.0);

    // A band's meaning from its colour: red is danger, orange / yellow is warning, the rest normal.
    private static LimitLevel LevelOf(int argb)
    {
        int r = (argb >> 16) & 0xFF, g = (argb >> 8) & 0xFF, b = argb & 0xFF;
        if (r >= 180 && g < 90 && b < 90) return LimitLevel.Fault;
        if (r >= 180 && g >= 90 && b < 120) return LimitLevel.Warn;
        return LimitLevel.Ok;
    }

    private LimitLevel LevelAt(double v)
    {
        var level = LimitLevel.Ok;
        foreach (var b in _pal.Bands)
            if (v >= b.From && v <= b.To && b.Level > level) level = b.Level;
        return level;
    }

    private Color ZoneColour(LimitLevel l) => l switch { LimitLevel.Fault => _pal.Danger, LimitLevel.Warn => _pal.Warn, _ => _pal.Normal };

    // The bar / arc fill at a value: the zone's colour inside amber or red, else the fill colour
    // (classic gradient schemes keep their own colours along the scale).
    private Color _gradCache = Colors.Transparent;
    private double _gradAt = double.NaN;

    private Color FillAt(double v)
    {
        var level = LevelAt(v);
        if (level != LimitLevel.Ok) return ZoneColour(level);
        if (_classic && ColorMode == GaugeColorMode.Gradient)
        {
            double f = Frac(v);
            if (Math.Abs(f - _gradAt) > 0.004) { _gradAt = f; _gradCache = GaugeSchemes.At(Scheme, f, PrimaryColor); }
            return _gradCache;
        }
        return _pal.Fill;
    }

    private double Frac(double v)
    {
        double range = _def.Max - _def.Min;
        double f = range > 0 ? Math.Clamp((v - _def.Min) / range, 0, 1) : 0;
        return _def.Reversed ? 1 - f : f;
    }

    // ------------------------------------------------------------------
    // Text
    // ------------------------------------------------------------------

    private int AutoDecimals
    {
        get
        {
            if (Decimals >= 0) return Decimals;
            double range = Math.Abs(_def.Max - _def.Min);
            return range <= 2.5 ? 2 : range <= 30 ? 1 : 0;
        }
    }

    private string ValueText(double v)
    {
        string fmt = _def.Value.Format;
        if (!_matched || Decimals >= 0 || string.IsNullOrEmpty(fmt) || fmt.Contains("%s")) fmt = "%." + AutoDecimals + "f";
        return VdashReader.Printf(fmt, v);
    }

    private string StatText(ThemeText t, double v)
    {
        string fmt = t.Format;
        if (!_matched || Decimals >= 0) fmt = System.Text.RegularExpressions.Regex.Replace(fmt, @"%[-+ #0]*\d*(\.\d+)?[fgd]", "%." + AutoDecimals + "f");
        return VdashReader.Printf(fmt, v);
    }

    // "%s" in the pack is the reading's name; a literal title ("Throttle") shows on theme screens,
    // while a page's gauge keeps the page's own name.
    private string TitleText
    {
        get
        {
            string name = !string.IsNullOrWhiteSpace(Title) ? Title : DashThemeService.ForLiveKey(ThemeKey ?? LimitKey)?.Name ?? "";
            string fmt = _def.Title.Format;
            if (string.IsNullOrEmpty(fmt) || fmt.Contains("%s")) return VdashReader.Printf(string.IsNullOrEmpty(fmt) ? "%s" : fmt, 0, name);
            return ThemeDef is not null ? fmt : name;
        }
    }

    private string UnitText => !string.IsNullOrEmpty(Unit) ? Unit : DashThemeService.ForLiveKey(ThemeKey ?? LimitKey)?.Unit ?? "";

    private static void Text(ICanvas c, string text, float x, float y, float w, float h, int horz, int vert, Color color, float size, bool bold = false)
    {
        if (string.IsNullOrEmpty(text) || w <= 1 || h <= 1) return;
        c.FontColor = color;
        c.FontSize = Math.Max(5f, size);
        c.Font = bold ? Microsoft.Maui.Graphics.Font.DefaultBold : Microsoft.Maui.Graphics.Font.Default;
        c.DrawString(text, x, y, w, h,
            horz switch { 0 => HorizontalAlignment.Left, 1 => HorizontalAlignment.Right, _ => HorizontalAlignment.Center },
            vert switch { 2 => VerticalAlignment.Top, 3 => VerticalAlignment.Bottom, _ => VerticalAlignment.Center });
    }

    // A pack text box, placed in percent of the box it belongs to, with its background if it has one.
    private void Box(ICanvas c, ThemeText t, RectF area, string text, Color color, Color? back = null, float scale = 1f, bool bold = false)
    {
        if (!t.Active || string.IsNullOrEmpty(text)) return;
        float x = area.X + area.Width * (float)t.X / 100, y = area.Y + area.Height * (float)t.Y / 100;
        float w = area.Width * (float)t.W / 100, h = area.Height * (float)t.H / 100;
        if (back is { } b && !t.Transparent)
        {
            c.FillColor = b;
            c.FillRoundedRectangle(x, y, w, h, Math.Min(h * 0.2f, 4));
        }
        // Auto-sized font: as tall as the box allows, and narrow enough for the text.
        float size = Math.Min(h * 0.78f, w / Math.Max(2.2f, text.Length * 0.58f)) * scale;
        Text(c, text, x + 1, y, w - 2, h, t.HorzJust, t.VertJust, color, size, bold);
    }

    // ------------------------------------------------------------------
    // Drawing
    // ------------------------------------------------------------------

    public void Draw(ICanvas canvas, RectF rect)
    {
        if (rect.Width < 4 || rect.Height < 4) return;
        try
        {
            EnsureStyle();
            canvas.Antialias = true;
            double shown = Math.Clamp(_shown, Math.Min(_def.Min, _def.Max), Math.Max(_def.Min, _def.Max));
            switch (Form)
            {
                case ThemeGaugeForm.Bar: DrawBar(canvas, rect, shown); break;
                case ThemeGaugeForm.Digital: DrawDigital(canvas, rect); break;
                case ThemeGaugeForm.Meter: DrawMeter(canvas, rect, shown); break;
                case ThemeGaugeForm.Graph: DrawGraph(canvas, rect); break;
                default: DrawDial(canvas, rect, shown); break;
            }
            _layoutDirty = false;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"ThemedGauge.Draw: {ex.Message}");
        }
    }

    private void Backdrop(ICanvas c, RectF rect, float corner)
    {
        if (_pal.TransparentBack) return;
        c.FillColor = _pal.Background;
        c.FillRoundedRectangle(rect, corner);
    }

    // Angles are degrees from 3 o'clock, clockwise on screen (the same maths as GaugeArc).
    private static PointF At(float cx, float cy, float r, double deg)
    {
        double a = deg * Math.PI / 180.0;
        return new PointF(cx + (float)(Math.Cos(a) * r), cy + (float)(Math.Sin(a) * r));
    }

    // Fine enough that no facet is longer than about a pixel and a half, at any size.
    private static PathF ArcPath(float cx, float cy, float r, double from, double to)
    {
        double span = to - from;
        int steps = Math.Clamp((int)(Math.Abs(span) * Math.PI / 180 * r / 1.5), 6, 720);
        var path = new PathF();
        for (int i = 0; i <= steps; i++)
        {
            var p = At(cx, cy, r, from + span * i / steps);
            if (i == 0) path.MoveTo(p); else path.LineTo(p);
        }
        return path;
    }

    // ---- Dial (and the "styles" the Dashboard offers: rings, bands, twin needle, half arc) ----

    private readonly List<(PathF Path, Color Color, float Width, LineCap Cap)> _dialStatic = new();
    private readonly List<(PointF A, PointF B, Color Color, float Width)> _dialTicks = new();
    private readonly List<(string Text, RectF Box)> _dialLabels = new();
    private float _dcx, _dcy, _dr, _dStart, _dSweep, _dLabelSize;
    private RectF _dSquare;
    private SizeF _dSize;

    private void LayoutDial(RectF rect)
    {
        var d = _def;
        double sweep = Math.Abs(SweepAngle - 270) > 0.5 ? Math.Clamp(SweepAngle, 90, 340) : d.ArcSweep;
        bool half = sweep < 230;
        float w = rect.Width, h = rect.Height;
        float margin = (float)Math.Clamp(d.Margin, 0, 30) / 200f;
        if (half)
        {
            _dr = Math.Min(w / 2f * (1 - margin), h / 1.25f);
            _dcx = rect.X + w / 2f;
            _dcy = rect.Y + _dr * 1.04f + 2;
        }
        else
        {
            float size = Math.Min(w, h);
            _dr = size / 2f * (1 - margin * 2);
            _dcx = rect.Center.X;
            _dcy = rect.Center.Y;
        }
        _dStart = (float)(Math.Abs(SweepAngle - 270) > 0.5 || _classic ? 90 + (360 - sweep) / 2 : 90 + d.ArcStart);
        _dSweep = (float)sweep;
        float side = _dr * 2 / (1 - margin * 2);
        _dSquare = new RectF(_dcx - side / 2, _dcy - side / 2, side, side);
        _dSize = rect.Size;

        _dialStatic.Clear();
        _dialTicks.Clear();
        _dialLabels.Clear();
        float r = _dr;

        // Classic track ring.
        if (_classic)
            _dialStatic.Add((ArcPath(_dcx, _dcy, r * 0.93f, _dStart, _dStart + _dSweep), _pal.Track, Math.Max(3, r * (float)Math.Clamp(ArcWidth, 0.03, 0.25)), LineCap.Round));

        // Bands, at their own radii (Temperature bands draws them wide).
        foreach (var b in _pal.Bands)
        {
            double inner = ShowBands ? 76 : b.Inner, outer = ShowBands ? 100 : b.Outer;
            if (_classic) { inner = ShowBands ? 80 : 89; outer = ShowBands ? 100 : 97; }
            float rm = r * (float)(inner + outer) / 200f, bw = Math.Max(2, r * (float)(outer - inner) / 100f);
            _dialStatic.Add((ArcPath(_dcx, _dcy, rm, AngleOf(b.From), AngleOf(b.To)), b.Color, bw, LineCap.Butt));
        }

        if (!ShowScale) return;

        // Ticks: the theme's own count on its own scale, else round steps for the page's range.
        int majors = MajorTickCount > 0 ? MajorTickCount : _matched && !_classic ? Math.Max(1, d.Large.Count) : NiceCount(d.Min, d.Max);
        int mediums = Math.Max(0, d.Medium.Count), smalls = Math.Max(0, d.Small.Count);
        int sub = (mediums + 1) * (smalls + 1);
        float outerR = r * (_classic ? 0.84f : 0.985f);
        float scale = r / 150f;
        for (int i = 0; i <= majors * sub; i++)
        {
            bool major = i % sub == 0, medium = !major && i % (smalls + 1) == 0;
            var t = major ? d.Large : medium ? d.Medium : d.Small;
            double f = i / (double)(majors * sub);
            double deg = _dStart + _dSweep * f;
            float len = r * (float)Math.Clamp(t.Length, 1, 40) / 100f * 0.8f;
            _dialTicks.Add((At(_dcx, _dcy, outerR, deg), At(_dcx, _dcy, outerR - len, deg), _pal.Ticks, Math.Max(0.8f, (float)t.Width * scale * 1.1f)));
        }

        if (!d.TickLabels.Active || r < 45) return;
        _dLabelSize = Math.Clamp(_dSquare.Height * (float)Math.Clamp(d.TickLabels.H, 4, 20) / 100f * 0.62f, 7, 30);
        float lr = r * (float)Math.Clamp(d.TickNumberRadius, 40, 95) / 100f;
        for (int i = 0; i <= majors; i++)
        {
            double f = i / (double)majors;
            double v = d.Min + (d.Max - d.Min) * (d.Reversed ? 1 - f : f);
            var p = At(_dcx, _dcy, lr, _dStart + _dSweep * f);
            string label = VdashReader.Printf(_matched && !_classic ? d.TickLabels.Format : LabelFormat(d.Max - d.Min), v / LabelDivisor);
            float bw = _dLabelSize * 3.4f, bh = _dLabelSize * 1.3f;
            _dialLabels.Add((label, new RectF(p.X - bw / 2, p.Y - bh / 2, bw, bh)));
        }
    }

    // The pack's multiplier ("x100" under RPM); pages' own scales over 2000 read in thousands.
    private double LabelDivisor => _matched && !_classic ? _def.Multiplier : Math.Abs(_def.Max) >= 2000 ? 1000 : 1;
    private string MultiplierLabel => LabelDivisor > 1 ? "x" + LabelDivisor.ToString("0", CultureInfo.InvariantCulture) : "";

    private static string LabelFormat(double range) => Math.Abs(range) < 5 ? "%.1f" : "%.0f";

    private static int NiceCount(double min, double max)
    {
        double range = Math.Abs(max - min);
        if (range <= 0) return 4;
        double raw = range / 6, mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), n = raw / mag;
        double step = (n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10) * mag;
        int count = (int)Math.Round(range / step);
        return Math.Clamp(count, 2, 12);
    }

    private float AngleOf(double v) => _dStart + _dSweep * (float)Frac(v);

    private void DrawDial(ICanvas c, RectF rect, double shown)
    {
        if (_layoutDirty || _dSize != rect.Size) LayoutDial(rect);
        var d = _def;
        float r = _dr, cx = _dcx, cy = _dcy;
        if (r < 8) return;

        Backdrop(c, rect, Math.Min(12, rect.Width * 0.06f));
        c.SaveState();
        c.ClipRectangle(rect);

        // Face and rim.
        if (_pal.Face.Alpha > 0.01f)
        {
            c.FillColor = _pal.Face;
            c.FillCircle(cx, cy, r);
        }
        if (d.OutlineWidth > 0 && _pal.Outline.Alpha > 0.01f)
        {
            c.StrokeColor = _pal.Outline;
            c.StrokeSize = Math.Max(1, (float)d.OutlineWidth * r / 150f);
            c.DrawCircle(cx, cy, r);
        }

        foreach (var (path, color, width, cap) in _dialStatic)
        {
            c.StrokeColor = color;
            c.StrokeSize = width;
            c.StrokeLineCap = cap;
            c.DrawPath(path);
        }

        // Value arc: classic dials and the ring styles (needle off or segmented).
        bool ring = Segments > 0 || !ShowNeedle;
        if ((_classic && ShowBar) || ring)
        {
            float ar = r * (_classic ? 0.93f : 0.8f), aw = Math.Max(3, r * (float)Math.Clamp(ArcWidth, 0.03, 0.25) * (ring && !_classic ? 1.4f : 1f));
            if (Segments > 0)
            {
                int n = Math.Clamp(Segments, 4, 60);
                c.StrokeLineCap = LineCap.Butt;
                c.StrokeSize = aw;
                double lit = Frac(shown);
                for (int i = 0; i < n; i++)
                {
                    double a = i / (double)n, b = (i + 1) / (double)n, mid = (a + b) / 2;
                    double v = d.Min + (d.Max - d.Min) * mid;
                    c.StrokeColor = mid <= lit ? FillAt(v) : _pal.Dim;
                    c.DrawPath(ArcPath(cx, cy, ar, _dStart + _dSweep * (a + 0.006), _dStart + _dSweep * (b - 0.006)));
                }
            }
            else
            {
                if (!_classic)
                {
                    c.StrokeColor = _pal.Dim;
                    c.StrokeSize = aw;
                    c.StrokeLineCap = LineCap.Round;
                    c.DrawPath(ArcPath(cx, cy, ar, _dStart, _dStart + _dSweep));
                }
                double fv = Frac(shown);
                if (fv > 0.004)
                {
                    c.StrokeColor = FillAt(shown);
                    c.StrokeSize = aw;
                    c.StrokeLineCap = LineCap.Round;
                    c.DrawPath(ArcPath(cx, cy, ar, _dStart, _dStart + _dSweep * fv));
                }
            }
        }

        c.StrokeLineCap = LineCap.Round;
        foreach (var (a, b, color, width) in _dialTicks)
        {
            c.StrokeColor = color;
            c.StrokeSize = width;
            c.DrawLine(a, b);
        }
        var labelColour = C(d.TickLabels.FontArgb, _pal.Ticks);
        foreach (var (text, box) in _dialLabels)
            Text(c, text, box.X, box.Y, box.Width, box.Height, 4, 4, labelColour, _dLabelSize);

        // Texts: the pack's boxes on full dials; a compact readout on the small and half ones.
        bool roomy = r >= 60 && ShowText;
        var sq = _dSquare;
        if (ShowText)
        {
            if (BigReadout)
            {
                string big = ReadoutOfMax ? $"{ValueText(_target)}/{ValueText(d.Max)}" : ValueText(_target);
                Text(c, big, cx - r * 0.75f, cy - r * 0.3f, r * 1.5f, r * 0.45f, 4, 4, ValueColour(), r * (ReadoutOfMax ? 0.24f : 0.36f), true);
                Text(c, UnitText, cx - r * 0.6f, cy + r * 0.14f, r * 1.2f, r * 0.2f, 4, 4, _pal.Units, r * 0.13f);
                Text(c, TitleText, cx - r * 0.7f, cy - r * 0.55f, r * 1.4f, r * 0.2f, 4, 4, _pal.Text, r * 0.13f);
            }
            else if (roomy && _dSweep >= 230)
            {
                Box(c, d.Title, sq, TitleText, C(d.Title.FontArgb, _pal.Text));
                Box(c, d.MultiplierText, sq, MultiplierLabel, C(d.MultiplierText.FontArgb, _pal.Text));
                if (!d.MultiplierText.Active && MultiplierLabel.Length > 0)
                    Text(c, MultiplierLabel, cx - r * 0.3f, cy - r * 0.45f, r * 0.6f, r * 0.16f, 4, 4, _pal.Units, r * 0.1f);
                Box(c, d.Value, sq, ValueText(_target), ValueColour(), bold: true);
                Box(c, d.Units, sq, UnitText, _pal.Units);
                if (!d.Value.Active) Text(c, ValueText(_target), cx - r * 0.5f, cy + r * 0.35f, r, r * 0.25f, 4, 4, ValueColour(), r * 0.2f, true);
                double max = !double.IsNaN(PeakValue) ? PeakValue : _sessMax;
                if (!double.IsNaN(max)) Box(c, d.ValueMax, sq, StatText(d.ValueMax, max), _pal.MaxText, _pal.MaxBack);
                if (!double.IsNaN(_sessMin)) Box(c, d.ValueMin, sq, StatText(d.ValueMin, _sessMin), _pal.MinText, _pal.MinBack);
                if (_count > 0) Box(c, d.ValueAvg, sq, StatText(d.ValueAvg, _sum / _count), _pal.AvgText, _pal.AvgBack);
            }
            else
            {
                // Small or half dial: value and unit under the hub, title along the bottom.
                bool halfDial = _dSweep < 230;
                float vy = halfDial ? cy - r * 0.42f : cy + r * 0.3f;
                Text(c, ValueText(_target), cx - r * 0.7f, vy, r * 1.4f, r * 0.32f, 4, 4, ValueColour(), Math.Max(9, r * 0.27f), true);
                Text(c, UnitText, cx - r * 0.6f, vy + r * 0.3f, r * 1.2f, r * 0.18f, 4, 4, _pal.Units, Math.Max(7, r * 0.14f));
                float ty = halfDial ? cy + r * 0.02f : cy + r * 0.72f;
                Text(c, TitleText, rect.X + 2, Math.Min(ty, rect.Bottom - r * 0.22f), rect.Width - 4, r * 0.22f, 4, 4, _pal.Text, Math.Max(7, r * 0.15f));
            }
        }

        // Min / max / average needles (when the pack turns them on), the twin needle, the peak mark.
        float needleLen = r * (float)Math.Clamp(d.Needle.Length, 30, 98) / 100f;
        if (!double.IsNaN(_sessMin) && d.MinNeedle.Active) ThinNeedle(c, cx, cy, needleLen * 0.92f, AngleOf(_sessMin), C(d.MinNeedle.OutlineArgb, _pal.MinText), r);
        if (!double.IsNaN(_sessMax) && d.MaxNeedle.Active) ThinNeedle(c, cx, cy, needleLen * 0.92f, AngleOf(double.IsNaN(PeakValue) ? _sessMax : PeakValue), C(d.MaxNeedle.OutlineArgb, _pal.MaxText), r);
        if (_count > 0 && d.AvgNeedle.Active) ThinNeedle(c, cx, cy, needleLen * 0.92f, AngleOf(_sum / _count), C(d.AvgNeedle.OutlineArgb, _pal.AvgText), r);
        if (!double.IsNaN(SecondValue)) ThinNeedle(c, cx, cy, needleLen * 0.9f, AngleOf(SecondValue), _pal.SecondNeedle, r);
        if (!double.IsNaN(PeakValue) && !d.MaxNeedle.Active)
        {
            var a = At(cx, cy, r * 0.99f, AngleOf(PeakValue));
            var b = At(cx, cy, r * 0.86f, AngleOf(PeakValue));
            c.StrokeColor = _pal.MaxText;
            c.StrokeSize = Math.Max(2, r * 0.025f);
            c.DrawLine(a, b);
        }

        if (ShowNeedle && d.Needle.Active)
        {
            float deg = AngleOf(shown);
            float half = Math.Max(1.4f, r * (float)Math.Clamp(d.Needle.Width, 4, 60) / 100f * 0.13f);
            var tip = At(cx, cy, needleLen, deg);
            var tail = At(cx, cy, r * 0.16f, deg + 180);
            var l = At(cx, cy, half, deg - 90);
            var rr = At(cx, cy, half, deg + 90);
            var path = new PathF();
            path.MoveTo(tip);
            path.LineTo(l);
            path.LineTo(tail);
            path.LineTo(rr);
            path.Close();
            c.FillColor = _pal.Needle;
            c.FillPath(path);
            c.StrokeColor = _pal.NeedleOutline;
            c.StrokeSize = Math.Max(0.8f, r / 150f * 1.3f);
            c.StrokeLineJoin = LineJoin.Round;
            c.DrawPath(path);
            if (d.ShowPivot)
            {
                c.FillColor = _pal.NeedleOutline;
                c.FillCircle(cx, cy, Math.Max(2.5f, r * 0.06f));
                c.FillColor = _pal.Needle;
                c.FillCircle(cx, cy, Math.Max(1.2f, r * 0.03f));
            }
        }
        c.RestoreState();
    }

    private static void ThinNeedle(ICanvas c, float cx, float cy, float len, float deg, Color color, float r)
    {
        c.StrokeColor = color;
        c.StrokeSize = Math.Max(1.2f, r * 0.015f);
        c.StrokeLineCap = LineCap.Round;
        c.DrawLine(At(cx, cy, r * 0.1f, deg + 180), At(cx, cy, len, deg));
    }

    private static Color C(int argb, Color fallback) => (argb >> 24) == 0 ? fallback : Color.FromUint(unchecked((uint)argb));

    // The number turns amber / red inside those zones, like the cards' borders.
    private Color ValueColour()
    {
        var level = LevelAt(_target);
        return level == LimitLevel.Ok ? _pal.Text : ZoneColour(level);
    }

    // ---- Analog meter (the pack's O2 gauges): a short fan, pivot below ----

    private void DrawMeter(ICanvas c, RectF rect, double shown)
    {
        var d = _def;
        Backdrop(c, rect, 6);
        var face = rect.Inflate(-Math.Max(1, rect.Width * 0.03f), -Math.Max(1, rect.Height * 0.03f));
        c.FillColor = _pal.Face;
        c.FillRoundedRectangle(face, Math.Min(8, face.Height * 0.08f));
        if (d.OutlineWidth > 0)
        {
            c.StrokeColor = _pal.Outline;
            c.StrokeSize = 1;
            c.DrawRoundedRectangle(face, Math.Min(8, face.Height * 0.08f));
        }

        double sweep = d.MeterSweep;
        double centre = 360 - d.MeterCenterAngle;   // pack: 90 = straight up; screen: 270 = up
        bool texts = ShowText && rect.Height >= 50;
        float bottomPad = texts ? face.Height * 0.32f : face.Height * 0.08f;
        float cx = face.Center.X, cy = face.Bottom - bottomPad;
        double halfRad = sweep / 2 * Math.PI / 180;
        float r = (float)Math.Min((cy - face.Y) * 0.92, face.Width / 2 * 0.92 / Math.Max(0.3, Math.Sin(halfRad)));
        if (r < 6) return;
        double start = centre - sweep / 2;
        float Ang(double v) => (float)(start + sweep * Frac(v));

        foreach (var b in _pal.Bands)
        {
            float rm = r * (float)(b.Inner + b.Outer) / 200f, bw = Math.Max(2, r * (float)(b.Outer - b.Inner) / 100f);
            c.StrokeColor = b.Color;
            c.StrokeSize = bw;
            c.StrokeLineCap = LineCap.Butt;
            c.DrawPath(ArcPath(cx, cy, rm, Ang(b.From), Ang(b.To)));
        }
        if (ShowScale)
        {
            int majors = _matched ? Math.Max(1, d.Large.Count) : NiceCount(d.Min, d.Max);
            c.StrokeColor = _pal.Ticks;
            for (int i = 0; i <= majors * 2; i++)
            {
                bool major = i % 2 == 0;
                double deg = start + sweep * i / (majors * 2.0);
                c.StrokeSize = major ? Math.Max(1, r / 80f) : Math.Max(0.7f, r / 140f);
                c.DrawLine(At(cx, cy, r * 0.98f, deg), At(cx, cy, r * (major ? 0.86f : 0.92f), deg));
            }
        }

        // Needle from the pivot.
        float deg2 = Ang(shown);
        c.StrokeColor = _pal.NeedleOutline;
        c.StrokeSize = Math.Max(1.5f, r / 45f);
        c.StrokeLineCap = LineCap.Round;
        c.DrawLine(new PointF(cx, cy), At(cx, cy, r * (float)Math.Clamp(d.Needle.Length, 30, 100) / 100f, deg2));
        c.FillColor = _pal.Needle;
        c.FillCircle(cx, cy, Math.Max(2, r / 22f));

        if (!texts) return;
        Box(c, d.Title, face, TitleText, C(d.Title.FontArgb, _pal.Text));
        Box(c, d.Value, face, ValueText(_target), ValueColour(), bold: true);
        Box(c, d.Units, face, UnitText, _pal.Units);
        if (!double.IsNaN(_sessMax)) Box(c, d.ValueMax, face, StatText(d.ValueMax, _sessMax), _pal.MaxText, _pal.MaxBack, 0.8f);
        if (!double.IsNaN(_sessMin)) Box(c, d.ValueMin, face, StatText(d.ValueMin, _sessMin), _pal.MinText, _pal.MinBack, 0.8f);
        if (_count > 0) Box(c, d.ValueAvg, face, StatText(d.ValueAvg, _sum / _count), _pal.AvgText, _pal.AvgBack, 0.8f);
    }

    // ---- Bar: the pack's bar with ticks and text boxes, or a slim strip on small cards ----

    private void DrawBar(ICanvas c, RectF rect, double shown)
    {
        var d = _def;
        bool vertical = Vertical || (ThemeDef is not null && d.BarVertical);
        bool strip = !ShowText || (vertical ? rect.Width < 46 : rect.Height < 44);
        float corner;
        RectF bar;
        if (strip)
        {
            float th = (float)Math.Clamp(Thickness, 3, 40);
            bar = vertical
                ? new RectF(rect.Center.X - th / 2, rect.Y + 2, th, rect.Height - 4)
                : new RectF(rect.X + 1, rect.Center.Y - th / 2, rect.Width - 2, th);
            if (vertical && rect.Width >= th * 3)
            {
                // Room beside it for the scale: a vertical tile's bar sits left of centre with ticks to its right.
                bar.X = rect.Center.X - th;
            }
            corner = th / 2;
        }
        else
        {
            Backdrop(c, rect, 6);
            var face = rect.Inflate(-1, -1);
            c.FillColor = _pal.Face;
            c.FillRoundedRectangle(face, 6);
            var a = d.BarArea;
            if (ThemeDef is null)
                a = vertical ? (30, 18, 26, 76) : (4, 44, 92, 26);
            bar = new RectF(face.X + face.Width * (float)a.X / 100, face.Y + face.Height * (float)a.Y / 100,
                face.Width * (float)a.W / 100, face.Height * (float)a.H / 100);
            corner = Math.Min(bar.Width, bar.Height) * 0.18f;

            Box(c, ThemeDef is null ? (vertical ? d.Title with { X = 0, Y = 0, W = 100, H = 10, VertJust = 2 } : d.Title with { X = 0, Y = 0, W = 64, H = 30 }) : d.Title,
                face, TitleText, C(d.Title.FontArgb, _pal.Text));
            Box(c, ThemeDef is null ? (vertical ? d.Value with { X = 0, Y = 9, W = 60, H = 8, Active = true } : d.Value with { X = 62, Y = 0, W = 24, H = 30, Active = true }) : d.Value,
                face, ValueText(_target), ValueColour(), bold: true);
            Box(c, ThemeDef is null ? (vertical ? d.Units with { X = 60, Y = 9, W = 40, H = 8, Active = true } : d.Units with { X = 86, Y = 0, W = 14, H = 30, Active = true }) : d.Units,
                face, UnitText, _pal.Units);
            if (ThemeDef is not null)
            {
                if (!double.IsNaN(_sessMax)) Box(c, d.ValueMax, face, StatText(d.ValueMax, _sessMax), _pal.MaxText, _pal.MaxBack, 0.8f);
                if (!double.IsNaN(_sessMin)) Box(c, d.ValueMin, face, StatText(d.ValueMin, _sessMin), _pal.MinText, _pal.MinBack, 0.8f);
                if (_count > 0) Box(c, d.ValueAvg, face, StatText(d.ValueAvg, _sum / _count), _pal.AvgText, _pal.AvgBack, 0.8f);
            }
        }

        // Track.
        c.FillColor = _classic ? UiKit.Edge : _pal.Track;
        c.FillRoundedRectangle(bar, corner);

        // Bands as a strip along the outer edge of the bar.
        foreach (var b in _pal.Bands)
        {
            float f0 = (float)Frac(b.From), f1 = (float)Frac(b.To);
            if (f1 < f0) (f0, f1) = (f1, f0);
            c.FillColor = b.Color.WithAlpha(strip ? 0.85f : 1f);
            if (vertical)
            {
                float bw = Math.Max(2, bar.Width * 0.28f);
                c.FillRectangle(bar.Right + 1.5f, bar.Bottom - bar.Height * f1, bw, bar.Height * (f1 - f0));
            }
            else
            {
                float bh = Math.Max(2, bar.Height * 0.28f);
                c.FillRectangle(bar.X + bar.Width * f0, bar.Y - bh - 1.5f, bar.Width * (f1 - f0), bh);
            }
        }

        // Fill from zero on scales that straddle it (fuel trims), else from the bottom.
        double origin = d.Min < 0 && d.Max > 0 ? 0 : d.Min;
        float a0 = (float)Frac(origin), a1 = (float)Frac(shown);
        if (a1 < a0) (a0, a1) = (a1, a0);
        if (a1 - a0 > 0.002f)
        {
            var fill = vertical
                ? new RectF(bar.X, bar.Bottom - bar.Height * a1, bar.Width, bar.Height * (a1 - a0))
                : new RectF(bar.X + bar.Width * a0, bar.Y, bar.Width * (a1 - a0), bar.Height);
            c.FillColor = FillAt(shown);
            c.FillRoundedRectangle(fill, Math.Min(corner, Math.Min(fill.Width, fill.Height) / 2));
            if (!_classic && !strip)
            {
                c.StrokeColor = _pal.NeedleOutline.WithAlpha(0.9f);
                c.StrokeSize = 1;
                c.DrawRoundedRectangle(fill, Math.Min(corner, Math.Min(fill.Width, fill.Height) / 2));
            }
        }
        if (!_classic && d.OutlineWidth > 0)
        {
            c.StrokeColor = _pal.Outline.WithAlpha(0.8f);
            c.StrokeSize = 1;
            c.DrawRoundedRectangle(bar, corner);
        }

        // Peak mark.
        if (!double.IsNaN(PeakValue))
        {
            float fp = (float)Frac(PeakValue);
            c.StrokeColor = _pal.MaxText;
            c.StrokeSize = 2;
            if (vertical) c.DrawLine(bar.X - 2, bar.Bottom - bar.Height * fp, bar.Right + 2, bar.Bottom - bar.Height * fp);
            else c.DrawLine(bar.X + bar.Width * fp, bar.Y - 2, bar.X + bar.Width * fp, bar.Bottom + 2);
        }

        // Scale: ticks (and numbers when there is room) on the side away from the bands.
        if (!ShowScale || (strip && !vertical)) return;
        int majors = _matched && !_classic ? Math.Clamp(d.Large.Count, 1, 20) : NiceCount(d.Min, d.Max);
        float tickLen = vertical ? Math.Max(3, bar.Width * 0.35f) : Math.Max(3, bar.Height * 0.35f);
        bool labels = vertical ? rect.Width - bar.Right > 22 || bar.X - rect.X > 22 : rect.Height - bar.Bottom > 10;
        float fs = vertical ? Math.Clamp(rect.Width * 0.11f, 7, 13) : Math.Clamp((rect.Bottom - bar.Bottom) * 0.6f, 7, 13);
        c.StrokeColor = _pal.Ticks;
        c.StrokeSize = 1;
        for (int i = 0; i <= majors; i++)
        {
            float f = i / (float)majors;
            double v = d.Min + (d.Max - d.Min) * (d.Reversed ? 1 - f : f);
            string label = VdashReader.Printf(LabelFormat(d.Max - d.Min), v);
            if (vertical)
            {
                float y = bar.Bottom - bar.Height * f;
                c.DrawLine(bar.X - tickLen, y, bar.X - 1, y);
                if (labels) Text(c, label, rect.X, y - fs * 0.7f, Math.Max(10, bar.X - tickLen - rect.X - 2), fs * 1.4f, 1, 4, _pal.Ticks, fs);
            }
            else
            {
                float x = bar.X + bar.Width * f;
                c.DrawLine(x, bar.Bottom + 1, x, bar.Bottom + tickLen);
                if (labels) Text(c, label, x - fs * 2, bar.Bottom + tickLen, fs * 4, fs * 1.4f, 4, 2, _pal.Ticks, fs);
            }
        }
    }

    // ---- Digital box ----

    private void DrawDigital(ICanvas c, RectF rect)
    {
        var d = _def;
        Backdrop(c, rect, 8);
        var face = rect.Inflate(-1, -1);
        c.FillColor = _pal.Face.Alpha > 0.01f ? _pal.Face : UiKit.Card2;
        c.FillRoundedRectangle(face, 8);
        if (d.OutlineWidth > 0 && _pal.Outline.Alpha > 0.01f)
        {
            c.StrokeColor = _pal.Outline.WithAlpha(0.7f);
            c.StrokeSize = 1;
            c.DrawRoundedRectangle(face, 8);
        }
        // The value's zone colour lights a slim edge, like the old card border.
        var level = LevelAt(_target);
        if (level != LimitLevel.Ok)
        {
            c.StrokeColor = ZoneColour(level);
            c.StrokeSize = 2;
            c.DrawRoundedRectangle(face.Inflate(-1, -1), 7);
        }
        if (!ShowText) return;

        if (_matched && ThemeDef is not null)
        {
            Box(c, d.Value, face, ValueText(_target), ValueColour(), bold: true);
            Box(c, d.Units, face, UnitText, _pal.Units);
            Box(c, d.Title, face, TitleText, C(d.Title.FontArgb, _pal.Text));
            if (!double.IsNaN(_sessMax)) Box(c, d.ValueMax, face, StatText(d.ValueMax, _sessMax), _pal.MaxText, _pal.MaxBack, 0.85f);
            if (!double.IsNaN(_sessMin)) Box(c, d.ValueMin, face, StatText(d.ValueMin, _sessMin), _pal.MinText, _pal.MinBack, 0.85f);
            return;
        }

        // A page's digital tile: title on top, a big number, unit and peak along the bottom.
        float pad = Math.Max(4, face.Height * 0.06f);
        float titleH = face.Height * 0.2f, unitH = face.Height * 0.18f;
        Text(c, TitleText, face.X + pad, face.Y + pad * 0.5f, face.Width - 2 * pad, titleH, 0, 4, _pal.Units, Math.Clamp(titleH * 0.72f, 8, 16));
        string text = ValueText(_target);
        float valueH = face.Height - titleH - unitH - pad * 1.5f;
        float size = Math.Min(valueH * 0.9f, (face.Width - 2 * pad) / Math.Max(3, text.Length * 0.6f));
        Text(c, text, face.X + pad, face.Y + pad * 0.5f + titleH, face.Width - 2 * pad, valueH, 0, 4, ValueColour(), size, true);
        float uy = face.Bottom - unitH - pad * 0.5f;
        Text(c, UnitText, face.X + pad, uy, face.Width / 2, unitH, 0, 4, _pal.Units, Math.Clamp(unitH * 0.7f, 7, 14));
        double peak = !double.IsNaN(PeakValue) ? PeakValue : _sessMax;
        if (!double.IsNaN(peak))
            Text(c, "max " + ValueText(peak), face.Center.X, uy, face.Width / 2 - pad, unitH, 1, 4, _pal.MaxText, Math.Clamp(unitH * 0.62f, 7, 13));
    }

    // ---- Graph: the last 30 s of this reading ----

    private void DrawGraph(ICanvas c, RectF rect)
    {
        var d = _def;
        Backdrop(c, rect, 6);
        var area = rect.Inflate(-2, -2);
        c.FillColor = _classic ? Colors.Transparent : Blend(_pal.Background, _pal.Face, 0.25);
        c.FillRoundedRectangle(area, 4);
        c.StrokeColor = _classic ? UiKit.Edge : _pal.Outline.WithAlpha(0.6f);
        c.StrokeSize = 1;
        c.DrawRoundedRectangle(area, 4);
        c.StrokeColor = (_classic ? UiKit.Edge : _pal.Track).WithAlpha(0.7f);
        for (int i = 1; i < 4; i++) c.DrawLine(area.X, area.Y + area.Height * i / 4, area.Right, area.Y + area.Height * i / 4);
        for (int i = 1; i < 6; i++) c.DrawLine(area.X + area.Width * i / 6, area.Y, area.X + area.Width * i / 6, area.Bottom);
        foreach (var b in _pal.Bands)
        {
            float y0 = area.Bottom - area.Height * (float)Frac(b.From), y1 = area.Bottom - area.Height * (float)Frac(b.To);
            c.FillColor = b.Color.WithAlpha(0.14f);
            c.FillRectangle(area.X, Math.Min(y0, y1), area.Width, Math.Abs(y0 - y1));
        }

        if (_trace.Count > 0)
        {
            long now = Environment.TickCount64;
            // A flat line keeps moving while the value holds steady.
            if (now - _trace.Last().T > 250) AddTrace(_trace.Last().V);
            var path = new PathF();
            bool first = true;
            foreach (var (t, v) in _trace)
            {
                float x = area.Right - area.Width * (float)((now - t) / (double)TraceWindowMs);
                float y = area.Bottom - area.Height * (float)Frac(v);
                if (first) { path.MoveTo(x, y); first = false; } else path.LineTo(x, y);
            }
            c.StrokeColor = _classic ? PrimaryColor : _pal.Fill;
            c.StrokeSize = Math.Max(1.5f, rect.Height / 70f);
            c.StrokeLineJoin = LineJoin.Round;
            c.DrawPath(path);
            QueueScroll();
        }

        if (ShowText && rect.Height > 60)
        {
            Text(c, TitleText, area.X + 6, area.Y + 2, area.Width * 0.6f, 16, 0, 4, _pal.Text, 11);
            Text(c, ValueText(_target) + " " + UnitText, area.X + area.Width * 0.4f, area.Y + 2, area.Width * 0.6f - 6, 16, 1, 4, ValueColour(), 12, true);
        }
    }
}

/// <summary>
/// The one frame clock every themed gauge shares, paced to the display's refresh rate (30 to 90 Hz).
/// Gauges ask for a frame when a reading, a colour or a size changes; each tick eases every waiting
/// gauge one step and redraws it once, so ten readings arriving between two frames still cost one draw.
/// The clock stops whenever nothing is moving.
/// </summary>
internal static class GaugeClock
{
    private static readonly HashSet<ThemedGauge> Waiting = new();
    private static IDispatcherTimer? _timer;
    private static long _last;

    public static void Wake(ThemedGauge g)
    {
        if (!MainThread.IsMainThread) { MainThread.BeginInvokeOnMainThread(() => Wake(g)); return; }
        Waiting.Add(g);
        if (_timer is null)
        {
            var dispatcher = g.Dispatcher ?? Application.Current?.Dispatcher;
            if (dispatcher is null) { g.Invalidate(); return; }
            double hz = 60;
            try { hz = DeviceDisplay.Current.MainDisplayInfo.RefreshRate; } catch { }
            if (hz < 30 || double.IsNaN(hz)) hz = 60;
            _timer = dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(1000.0 / Math.Min(hz, 90));
            _timer.IsRepeating = true;
            _timer.Tick += (_, _) => Tick();
        }
        if (!_timer.IsRunning)
        {
            _last = Environment.TickCount64;
            _timer.Start();
        }
    }

    public static void Remove(ThemedGauge g) => Waiting.Remove(g);

    private static void Tick()
    {
        long now = Environment.TickCount64;
        double dt = Math.Clamp(now - _last, 1, 100);
        _last = now;
        if (Waiting.Count == 0) { _timer?.Stop(); return; }
        foreach (var g in Waiting.ToArray())
        {
            bool moving;
            try { moving = g.Step(dt); }
            catch { moving = false; }
            g.Invalidate();
            if (!moving) Waiting.Remove(g);
        }
    }
}
