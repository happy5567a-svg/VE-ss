using System.Globalization;
using GTScan.Models;
using GTScan.Services;
using Microsoft.Maui.Controls.Shapes;

namespace GTScan.Controls;

/// <summary>
/// theme2: the race-dash strip (Live data → Race dash, Pages/RaceDashPage): shift lights, RPM, speed and the 8 pinned gauges
/// (LiveValueStyle.Pins), streamed as DPIDs through LiveStreamHub. ACTIVE when on: it transmits
/// ($2C, $AA, $3E) like any live data screen, so it only runs after you tap Start, and it stops
/// when that tab is left. It comes back on by itself on return if it was left on.
/// </summary>
public sealed class HomeGaugeStrip : ContentView
{
    private const string OnKey = "home.gaugesOn";
    private const int ShiftSegments = 14;
    private const double ShiftMaxRpm = 6500;

    private readonly Label _rpm = new() { Text = "– – – –", FontSize = 46, FontAttributes = FontAttributes.Bold, TextColor = Colors.White, LineHeight = 0.9 };
    private readonly Label _speed = new() { Text = "–", FontSize = 32, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.End };
    private readonly Label _status = new() { FontSize = 11, FontFamily = "monospace", TextColor = Color.FromArgb("#7C7E88"), MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation };
    private readonly Button _toggle;
    private readonly BoxView[] _shift = new BoxView[ShiftSegments];
    private readonly Grid _gaugeGrid = new() { ColumnSpacing = 6, RowSpacing = 6 };
    private readonly List<(PinnedPid Pin, PidDefinition? Def, Label Value, Label Unit, BoxView Bar)> _cells = new();
    // nav33 (Blueprint v3 Race & 6L80E Shift Dash): an RPM dial, a 1-6 gear strip and TCC / trans-temp badges.
    // The gear strip and badges light only from values you have pinned (a TCM "gear" PID, a "TCC" PID, trans
    // temperature); nothing is guessed from RPM and speed.
    private readonly SfDialGauge _dial = new()
    {
        MinValue = 0, MaxValue = 7000, WarningThreshold = 5000, DangerThreshold = 5800,
        Title = "RPM", Unit = "rpm", HeightRequest = 230,
    };
    private readonly Border[] _gearCells = new Border[6];
    private readonly Label[] _gearText = new Label[6];
    private readonly Label _gearHint = new() { FontSize = 11, TextColor = Color.FromArgb("#8A8C96"), LineBreakMode = LineBreakMode.WordWrap };
    private readonly Label _tccBadge = new() { FontSize = 11, FontAttributes = FontAttributes.Bold, Text = "TCC –" };
    private readonly Label _tempBadge = new() { FontSize = 11, FontAttributes = FontAttributes.Bold, Text = "Trans –" };
    private int _gearCell = -1, _tccCell = -1, _tempCell = -1;
    private IDispatcherTimer? _timer;
    private bool _running;
    private bool _busy;
    private bool _shown;

    private static readonly PidDefinition RpmPid = GTScan.Core.Diagnostics.GmPidCatalog.Rpm;
    private static readonly PidDefinition SpeedPid = GTScan.Core.Diagnostics.GmPidCatalog.VehicleSpeed;

    public HomeGaugeStrip()
    {
        _toggle = new Button
        {
            Text = "Start", FontSize = 14, FontAttributes = FontAttributes.Bold, HeightRequest = 36, Padding = new Thickness(14, 0),
            CornerRadius = 10, TextColor = Colors.White, BackgroundColor = LiveValueStyle.NeonRed,
        };
        _toggle.Clicked += async (_, _) => await ToggleAsync();

        var shiftRow = new Grid { ColumnSpacing = 3, HeightRequest = 7 };
        for (int i = 0; i < ShiftSegments; i++)
        {
            shiftRow.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            _shift[i] = new BoxView { CornerRadius = 2, Color = Color.FromArgb("#1E1E24") };
            shiftRow.Add(_shift[i], i, 0);
        }

        var rpmBox = new VerticalStackLayout { Spacing = 0, Children = { _rpm, Caption("RPM") } };
        var speedBox = new VerticalStackLayout { Spacing = 0, HorizontalOptions = LayoutOptions.End, Children = { _speed, Caption("KM/H", end: true) } };
        var top = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        top.Add(rpmBox, 0, 0);
        top.Add(speedBox, 1, 0);

        for (int c = 0; c < 4; c++) _gaugeGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        // nav33: 6L80E gear strip and badges.
        var gears = new Grid { ColumnSpacing = 6 };
        for (int i = 0; i < 6; i++)
        {
            gears.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            _gearText[i] = new Label { Text = (i + 1).ToString(CultureInfo.InvariantCulture), FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = UiKit.Text2, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
            _gearCells[i] = new Border
            {
                HeightRequest = 40, StrokeThickness = 2, Stroke = UiKit.Edge, BackgroundColor = UiKit.Card2,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8) }, Content = _gearText[i],
            };
            gears.Add(_gearCells[i], i, 0);
        }
        static Border Pill(Label l) => new()
        {
            Padding = new Thickness(8, 2), StrokeThickness = 0, BackgroundColor = UiKit.Card2,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(6) }, Content = l,
        };
        _tccBadge.TextColor = _tempBadge.TextColor = UiKit.Text2;
        var gearHead = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 6 };
        gearHead.Add(new Label { Text = "6L80E TRANSMISSION", FontSize = 12, FontAttributes = FontAttributes.Bold, CharacterSpacing = 1, TextColor = UiKit.Text2, VerticalOptions = LayoutOptions.Center }, 0, 0);
        gearHead.Add(Pill(_tempBadge), 1, 0);
        gearHead.Add(Pill(_tccBadge), 2, 0);
        var gearCard = new Border
        {
            BackgroundColor = UiKit.Card2, Stroke = UiKit.Edge, StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) }, Padding = new Thickness(10, 8),
            Content = new VerticalStackLayout { Spacing = 8, Children = { gearHead, gears, _gearHint } },
        };

        var foot = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
        foot.Add(_status, 0, 0);
        foot.Add(_toggle, 1, 0);
        _status.VerticalOptions = LayoutOptions.Center;

        Content = new Border
        {
            BackgroundColor = UiKit.C("CardBackground", "#0D0D10"),
            Stroke = UiKit.C("CardBorder", "#26262C"),
            StrokeThickness = 1.5,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(16) },
            Padding = new Thickness(12, 10),
            Content = new VerticalStackLayout { Spacing = 8, Children = { shiftRow, _dial, top, gearCard, _gaugeGrid, foot } },
        };

        BuildCells();
        // Pins and colours can change on the DPID stream page; follow them while this view is on screen.
        Loaded += (_, _) => { LiveValueStyle.Changed -= OnStyleChanged; LiveValueStyle.Changed += OnStyleChanged; };
        Unloaded += (_, _) => LiveValueStyle.Changed -= OnStyleChanged;
        UpdateIdle();
    }

    private void OnStyleChanged(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(async () =>
    {
        BuildCells();
        if (_running) await RestartAsync();
    });

    private static Label Caption(string text, bool end = false) => new()
    {
        Text = text, FontSize = 12, FontAttributes = FontAttributes.Bold, CharacterSpacing = 2,
        TextColor = Color.FromArgb("#8A8C96"), HorizontalTextAlignment = end ? TextAlignment.End : TextAlignment.Start,
    };

    // ------------------------------------------------------------------
    // Cells
    // ------------------------------------------------------------------

    /// <summary>log2: Settings → Home screen → Gauge size changed.</summary>
    public void Restyle() => BuildCells();

    private void BuildCells()
    {
        double k = AppSettings.HomeGaugeSize / 100.0;
        _rpm.FontSize = 46 * k;
        _speed.FontSize = 32 * k;
        _gaugeGrid.Clear();
        _gaugeGrid.RowDefinitions.Clear();
        _cells.Clear();
        var pins = LiveValueStyle.Pins;
        for (int i = 0; i < pins.Count; i++)
        {
            if (i % 4 == 0) _gaugeGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var pin = pins[i];
            var module = LiveValueStyle.ModuleFor(pin.Module);
            var def = DpidPresetBuilder.Resolve(module, pin.Pid);

            var name = new Label { FontSize = 11 * k, TextColor = Color.FromArgb("#9A9CA6"), MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation, Text = ShortName(def, pin) };
            var value = new Label { FontSize = 16 * k, FontAttributes = FontAttributes.Bold, FontFamily = "monospace", TextColor = Colors.White, Text = "–" };
            var unit = new Label { FontSize = 11 * k, TextColor = Color.FromArgb("#9A9CA6"), Text = def is null ? "" : " " + def.Unit, VerticalOptions = LayoutOptions.End, Margin = new Thickness(0, 0, 0, 2) };
            var bar = new BoxView { HeightRequest = 4, CornerRadius = 2, HorizontalOptions = LayoutOptions.Start, WidthRequest = 0, Color = LiveValueStyle.NeonGreen };
            // 3D: a coloured glow under the value and the bar so they read as lit and sharp. Off while idle;
            // OnTick turns it on and tints it to the live reading's colour.
            value.Shadow = new Shadow { Brush = new SolidColorBrush(LiveValueStyle.NeonGreen), Offset = Point.Zero, Radius = 7, Opacity = 0f };
            bar.Shadow = new Shadow { Brush = new SolidColorBrush(LiveValueStyle.NeonGreen), Offset = Point.Zero, Radius = 5, Opacity = 0f };
            var track = new Grid { HeightRequest = 4, BackgroundColor = Color.FromArgb("#26262E"), Children = { bar } };

            var body = new VerticalStackLayout
            {
                Spacing = 2,
                Children = { name, new HorizontalStackLayout { Children = { value, unit } }, track },
            };
            // Glossy sheen across the top edge, behind the text so the numbers stay crisp.
            var gloss = new Border
            {
                HeightRequest = 15, VerticalOptions = LayoutOptions.Start, InputTransparent = true, StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8, 8, 0, 0) },
                Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb("#2EFFFFFF"), 0f),
                    new GradientStop(Color.FromArgb("#00FFFFFF"), 1f),
                }, new Point(0, 0), new Point(0, 1)),
            };

            var cell = new Border
            {
                // Bevelled, top-lit fill: lighter at the top edge, dark at the base, so the cell looks raised.
                Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb("#21232B"), 0f),
                    new GradientStop(Color.FromArgb("#15161B"), 0.5f),
                    new GradientStop(Color.FromArgb("#0C0D11"), 1f),
                }, new Point(0, 0), new Point(0, 1)),
                Stroke = Color.FromArgb("#2E2F38"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8) },
                Padding = new Thickness(7, 6),
                Shadow = new Shadow { Brush = new SolidColorBrush(Colors.Black), Offset = new Point(0, 3), Radius = 8, Opacity = 0.5f },
                Content = new Grid { Children = { gloss, body } },
            };
            cell.SetValue(SemanticProperties.DescriptionProperty, name.Text);
            _gaugeGrid.Add(cell, i % 4, i / 4);
            _cells.Add((pin, def, value, unit, bar));
        }
        FindShiftCells();
    }

    /// <summary>nav33: which pinned values feed the gear strip and the badges (by the PID's name).</summary>
    private void FindShiftCells()
    {
        static bool Has(PidDefinition? d, string word) => d?.Name?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;
        _gearCell = _cells.FindIndex(c => Has(c.Def, "gear") && !Has(c.Def, "ratio"));
        _tccCell = _cells.FindIndex(c => Has(c.Def, "tcc"));
        _tempCell = _cells.FindIndex(c => Has(c.Def, "trans") && (Has(c.Def, "temp") || c.Def!.Unit.Contains('°')));
        _gearHint.Text = "Pin a TCM gear value on the DPID stream page to light the gear strip.";
        _gearHint.IsVisible = _gearCell < 0;
    }

    private void ShowGear(int gear)
    {
        for (int i = 0; i < 6; i++)
        {
            bool on = gear == i + 1;
            _gearCells[i].Stroke = on ? UiKit.Cyan : UiKit.Edge;
            _gearText[i].TextColor = on ? UiKit.Cyan : UiKit.Text2;
        }
    }

    private static string ShortName(PidDefinition? def, PinnedPid pin)
    {
        if (def is null) return $"${pin.Pid:X4}";
        string n = def.Name;
        // Short labels for the common ones; the full name is on the DPID stream page.
        return pin.Pid switch
        {
            0x0005 => "Coolant",
            0x1154 => "Oil temp",
            0x1470 => "Oil press",   // 9 Dec: real kPa DID (0x115C is an A/D %)
            0x1940 => "Trans",
            0x000B => "MAP",
            0x000F => "Intake air",
            0x0011 => "Throttle",
            0x0042 => "Volts",
            0x0010 => "MAF",
            0x000E => "Spark",
            _ => n.Length > 14 ? n[..14] : n,
        };
    }

    // ------------------------------------------------------------------
    // Start / stop
    // ------------------------------------------------------------------

    /// <summary>Called when the Race dash tab appears: resumes the stream if it was left on.</summary>
    public async Task ShownAsync()
    {
        _shown = true;
        try { await DidCatalog.LoadAsync(); } catch { /* catalog widths only */ }
        if (!_shown) return;
        BuildCells();
        var scantool = UiKit.Service<IScantoolService>();
        if (!_running && Preferences.Default.Get(OnKey, false) && scantool.IsConnected && !scantool.MonitorSilent && !scantool.BusQuiet)
            await StartAsync();
        else
            UpdateIdle();
    }

    /// <summary>Called when the Race dash tab is left: stops transmitting (the choice to have it on is kept).</summary>
    public async Task HiddenAsync()
    {
        _shown = false;
        if (_running) await StopAsync(remember: false);
    }

    private async Task ToggleAsync()
    {
        if (_busy) return;
        if (_running) { await StopAsync(remember: true); return; }
        var scantool = UiKit.Service<IScantoolService>();
        if (!scantool.IsConnected) { _status.Text = "Connect first."; return; }
        if (scantool.MonitorSilent || scantool.BusQuiet) { _status.Text = "A listen-only capture holds the bus. Stop it first."; return; }
        Preferences.Default.Set(OnKey, true);
        await StartAsync();
    }

    private async Task RestartAsync()
    {
        await StopAsync(remember: false);
        if (_shown) await StartAsync();
    }

    private async Task StartAsync()
    {
        if (_busy) return;
        _busy = true;
        _toggle.IsEnabled = false;
        _status.Text = "Starting the stream (transmitting)…";
        try
        {
            var stream = LiveStreamHub.Stream;
            var byModule = _cells.Where(c => c.Def is not null)
                .GroupBy(c => c.Pin.Module)
                .ToDictionary(g => g.Key, g => g.Select(c => c.Def! with { Rate = DpidStreamRate.Medium }).ToList());
            if (!byModule.ContainsKey("ECM")) byModule["ECM"] = new();
            byModule["ECM"].Insert(0, RpmPid with { Rate = DpidStreamRate.Fast });
            byModule["ECM"].Insert(1, SpeedPid with { Rate = DpidStreamRate.Medium });

            var notes = new List<string>();
            foreach (var (key, pids) in byModule)
            {
                var result = await stream.StartDynamicStreamAsync(LiveValueStyle.ModuleFor(key), pids);
                if (!result.Ok) notes.Add($"{key}: {result.Message}");
            }
            _running = stream.IsStreaming;
            _status.Text = _running
                ? (notes.Count == 0 ? "Streaming" : string.Join(" ", notes))
                : (notes.Count == 0 ? "Couldn't start the stream." : string.Join(" ", notes));
            if (_running)
            {
                _timer ??= Dispatcher.CreateTimer();
                _timer.Interval = TimeSpan.FromMilliseconds(200);
                _timer.Tick -= OnTick;
                _timer.Tick += OnTick;
                _timer.Start();
                if (!_shown) await StopAsync(remember: false);
            }
        }
        catch (Exception ex)
        {
            _status.Text = "Couldn't start: " + ex.Message;
            _running = false;
        }
        finally
        {
            _busy = false;
            _toggle.IsEnabled = true;
            UpdateButton();
        }
    }

    private async Task StopAsync(bool remember)
    {
        _busy = true;
        _timer?.Stop();
        if (remember) Preferences.Default.Set(OnKey, false);
        try { await LiveStreamHub.Stream.StopStreamAsync(); } catch { /* the stream page reports its own errors */ }
        _running = false;
        _busy = false;
        UpdateIdle();
    }

    // ------------------------------------------------------------------
    // Display
    // ------------------------------------------------------------------

    private void OnTick(object? sender, EventArgs e)
    {
        var stream = LiveStreamHub.Stream;
        if (!stream.IsStreaming) { _running = false; _timer?.Stop(); UpdateIdle(); return; }

        if (stream.TryGetValue(GmlanModuleTarget.Ecm, RpmPid.PidCode, out var rpm))
        {
            _rpm.Text = rpm.Value.ToString("#,0", CultureInfo.InvariantCulture);
            _rpm.TextColor = LiveValueStyle.ColourFor(GmlanModuleTarget.Ecm, RpmPid, rpm.Value);
            _dial.Value = rpm.Value;
            int lit = (int)Math.Round(Math.Clamp(rpm.Value / ShiftMaxRpm, 0, 1) * ShiftSegments);
            for (int i = 0; i < ShiftSegments; i++)
                _shift[i].Color = i >= lit ? Color.FromArgb("#1E1E24") : i < 8 ? LiveValueStyle.NeonGreen : i < 11 ? LiveValueStyle.Amber : LiveValueStyle.NeonRed;
        }
        if (stream.TryGetValue(GmlanModuleTarget.Ecm, SpeedPid.PidCode, out var spd))
        {
            _speed.Text = spd.Value.ToString("0", CultureInfo.InvariantCulture);
            _speed.TextColor = LiveValueStyle.ColourFor(GmlanModuleTarget.Ecm, SpeedPid, spd.Value);
        }

        foreach (var c in _cells)
        {
            if (c.Def is null) { c.Value.Text = "n/a"; continue; }
            var module = LiveValueStyle.ModuleFor(c.Pin.Module);
            if (!stream.TryGetValue(module, c.Pin.Pid, out var v)) continue;
            c.Value.Text = DpidPresetBuilder.Format(c.Def, v.Value).Replace(" " + c.Def.Unit, "").Trim();
            var colour = LiveValueStyle.ColourFor(module, c.Def, v.Value);
            c.Value.TextColor = colour;
            double frac = Math.Clamp(v.Value / BarMax(c.Def), 0, 1);
            double width = (c.Bar.Parent as View)?.Width ?? 0;
            c.Bar.WidthRequest = width > 0 ? width * frac : 0;
            c.Bar.Color = LiveValueStyle.Mode == ValueColourMode.ByRange ? colour : LiveValueStyle.RangeColour(module, c.Def, v.Value);
            if (c.Value.Shadow is { } vg) { vg.Brush = new SolidColorBrush(colour); vg.Opacity = 0.75f; }
            if (c.Bar.Shadow is { } bg) { bg.Brush = new SolidColorBrush(c.Bar.Color); bg.Opacity = 0.85f; }
        }

        // nav33: gear strip and badges from the pinned values.
        if (_gearCell >= 0 && _cells[_gearCell] is { Def: not null } g
            && stream.TryGetValue(LiveValueStyle.ModuleFor(g.Pin.Module), g.Pin.Pid, out var gv))
            ShowGear((int)Math.Round(gv.Value));
        if (_tccCell >= 0 && _cells[_tccCell] is { Def: { } td } tc
            && stream.TryGetValue(LiveValueStyle.ModuleFor(tc.Pin.Module), tc.Pin.Pid, out var tv))
            _tccBadge.Text = "TCC " + DpidPresetBuilder.Format(td, tv.Value);
        if (_tempCell >= 0 && _cells[_tempCell] is { Def: { } md } mc
            && stream.TryGetValue(LiveValueStyle.ModuleFor(mc.Pin.Module), mc.Pin.Pid, out var mv))
            _tempBadge.Text = "Trans " + DpidPresetBuilder.Format(md, mv.Value);

        double fps = stream.ActiveModules.Sum(m => stream.FramesPerSecond(m));
        _status.Text = $"{string.Join(" · ", stream.ActiveModules.Select(LiveValueStyle.ModuleKey))} · DPID · {fps:0} fps";
    }

    /// <summary>Full scale for a gauge's bar, from its limits or its unit.</summary>
    private static double BarMax(PidDefinition def)
    {
        string unit = def.Unit.Trim().ToLowerInvariant();
        if (def.PidCode == 0x1470) return 700;
        return unit switch
        {
            "°c" => 130,
            "kpa" => 110,
            "%" => 100,
            "v" or "volts" => 16,
            "rpm" => ShiftMaxRpm,
            "g/s" => 250,
            _ => 255,
        };
    }

    private void UpdateIdle()
    {
        _rpm.Text = "– – – –";
        _rpm.TextColor = Color.FromArgb("#3A3A44");
        _speed.Text = "–";
        _speed.TextColor = Color.FromArgb("#3A3A44");
        foreach (var s in _shift) s.Color = Color.FromArgb("#1E1E24");
        _dial.Value = 0;
        ShowGear(0);
        _tccBadge.Text = "TCC –";
        _tempBadge.Text = "Trans –";
        foreach (var c in _cells)
        {
            c.Value.Text = "–"; c.Value.TextColor = Color.FromArgb("#5E606A"); c.Bar.WidthRequest = 0;
            if (c.Value.Shadow is { } vg) vg.Opacity = 0f;
            if (c.Bar.Shadow is { } bg) bg.Opacity = 0f;
        }
        string now = _status.Text ?? "";
        bool keep = now.StartsWith("Couldn't") || now.StartsWith("Connect") || now.StartsWith("A listen") || now.Contains(": ");
        if (!keep)
            _status.Text = "Tap Start for live gauges (transmits). Long-press a value on the DPID stream page to pin it here.";
        UpdateButton();
    }

    private void UpdateButton()
    {
        _toggle.Text = _running ? "Stop" : "Start";
        _toggle.BackgroundColor = _running ? Color.FromArgb("#2A2A32") : LiveValueStyle.NeonRed;
    }
}
