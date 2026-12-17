using GTScan.Core.Diagnostics;
using GTScan.Models;

namespace GTScan.Controls;

/// <summary>What a reading's band means. The same three colours everywhere: green OK, amber warning, red fault.</summary>
public enum LimitLevel
{
    Ok,
    Warn,
    Fault,
}

/// <summary>One coloured stretch of a scale, From to To in the reading's own units.</summary>
public sealed record LimitBand(double From, double To, LimitLevel Level);

/// <summary>
/// The limits for one reading: its usual scale, the green / amber / red bands, the gradient scheme
/// its bars are filled with, and whether the axis runs backwards (vacuum, knock retard) or is
/// centred on zero (fuel trims).
/// </summary>
public sealed record PidLimit(
    string Key,
    string Unit,
    double Min,
    double Max,
    IReadOnlyList<LimitBand> Bands,
    GaugeScheme Scheme = GaugeScheme.Mono,
    bool Inverted = false,
    bool Centered = false)
{
    public LimitLevel LevelAt(double v)
    {
        foreach (var b in Bands)
            if (v >= b.From && v <= b.To) return b.Level;
        // Off the table's ends: the nearest band's meaning.
        if (Bands.Count == 0) return LimitLevel.Ok;
        return v < Bands[0].From ? Bands[0].Level : Bands[^1].Level;
    }

    public Color ColorAt(double v) => PidLimits.ColorOf(LevelAt(v));

    /// <summary>Where the amber band starts on the high side (double.MaxValue when there is none).</summary>
    public double WarnAbove => Bands.Where(b => b.Level != LimitLevel.Ok && b.From > CentreOk).Select(b => b.From).DefaultIfEmpty(double.MaxValue).Min();

    /// <summary>Where the red band starts on the high side (double.MaxValue when there is none).</summary>
    public double FaultAbove => Bands.Where(b => b.Level == LimitLevel.Fault && b.From > CentreOk).Select(b => b.From).DefaultIfEmpty(double.MaxValue).Min();

    // Middle of the first green band, so "high side" means above the normal range.
    private double CentreOk => Bands.FirstOrDefault(b => b.Level == LimitLevel.Ok) is { } ok ? (ok.From + ok.To) / 2 : Min;
}

/// <summary>
/// One table of limits per reading, used by the Live Data bars, the gauges (dial zones, temperature
/// bands, segmented rings, cluster faces) and the chart limit lines, so a value is the same colour
/// wherever it is shown. Units are the app's internal ones (°C, kPa, V, %, degrees, RPM).
/// Look up by live key (LiveKeys) or by a datalog CSV column name.
/// </summary>
public static class PidLimits
{
    public static readonly Color OkColor = Color.FromArgb("#00E676");
    public static readonly Color WarnColor = Color.FromArgb("#FFB300");
    public static readonly Color FaultColor = Color.FromArgb("#FF1744");

    public static Color ColorOf(LimitLevel level) => level switch
    {
        LimitLevel.Fault => FaultColor,
        LimitLevel.Warn => WarnColor,
        _ => OkColor,
    };

    /// <summary>Pseudo keys for readings worked out on the phone (no LiveKeys entry).</summary>
    public const string Vacuum = "vacuum";
    public const string InjectorDuty = "injduty";

    // Green up to warn, amber to fault, red to max.
    private static LimitBand[] High(double min, double warn, double fault, double max) =>
        new[] { new LimitBand(min, warn, LimitLevel.Ok), new LimitBand(warn, fault, LimitLevel.Warn), new LimitBand(fault, max, LimitLevel.Fault) };

    // Red up to fault, amber to warn, green to max (oil pressure, oil life: low is bad).
    private static LimitBand[] Low(double min, double fault, double warn, double max) =>
        new[] { new LimitBand(min, fault, LimitLevel.Fault), new LimitBand(fault, warn, LimitLevel.Warn), new LimitBand(warn, max, LimitLevel.Ok) };

    // Red, amber, green, amber, red (battery voltage).
    private static LimitBand[] Both(double min, double lowFault, double lowWarn, double highWarn, double highFault, double max) =>
        new[]
        {
            new LimitBand(min, lowFault, LimitLevel.Fault), new LimitBand(lowFault, lowWarn, LimitLevel.Warn),
            new LimitBand(lowWarn, highWarn, LimitLevel.Ok),
            new LimitBand(highWarn, highFault, LimitLevel.Warn), new LimitBand(highFault, max, LimitLevel.Fault),
        };

    // Symmetric about zero: green within ok, amber to warn, red beyond (fuel trims).
    private static LimitBand[] Centre(double limit, double ok, double warn) =>
        Both(-limit, -warn, -ok, ok, warn, limit);

    // Fixed 10 Dec 2026: amber beyond ±10 %, red beyond ±20 % (GM: ±10 % normal; notes 07 §2.2; matches the
    // Health Check). It was 5 / 10, which painted healthy trims amber and +12 % red.
    private static PidLimit Trim(string key) => new(key, "%", -25, 25, Centre(25, 10, 20), GaugeScheme.Mono, Centered: true);

    private static readonly PidLimit[] Table =
    {
        new(LiveKeys.Coolant, "°C", -40, 140, High(-40, 105, 115, 140), GaugeScheme.Heat),
        new(LiveKeys.Iat, "°C", -40, 100, High(-40, 55, 65, 100), GaugeScheme.Heat),
        new(LiveKeys.OilTemp, "°C", -40, 160, High(-40, 130, 145, 160), GaugeScheme.Heat),
        new(LiveKeys.TransTemp, "°C", -40, 150, High(-40, 120, 135, 150), GaugeScheme.Heat),
        // High side fixed 10 Dec 2026: GM RVC Charge mode runs up to 15.5 V, so amber above 15.0 V (GM charging test
        // limit, as the Health Check), red above 15.5 V. It was 14.8 / 15.2, which flagged a healthy Charge mode.
        new(LiveKeys.Volts, "V", 8, 16, Both(8, 11.5, 12.2, 15.0, 15.5, 16), GaugeScheme.Voltage),
        new(LiveKeys.Knock, "°", 0, 15, High(0, 1, 3, 15), GaugeScheme.Heat, Inverted: true),
        // MAP: an NA engine never reaches the amber band; it is there for boost.
        new(LiveKeys.Map, "kPa", 0, 250, High(0, 170, 200, 250), GaugeScheme.Boost),
        new(Vacuum, "kPa", 0, 100, new[] { new LimitBand(0, 100, LimitLevel.Ok) }, GaugeScheme.Boost, Inverted: true),
        new(InjectorDuty, "%", 0, 100, High(0, 80, 90, 100), GaugeScheme.Heat),
        Trim(LiveKeys.Stft1), Trim(LiveKeys.Stft2), Trim(LiveKeys.Ltft1), Trim(LiveKeys.Ltft2),
        new(LiveKeys.Rpm, "RPM", 0, 8000, High(0, 6000, 6400, 8000), GaugeScheme.Throttle),
        new(LiveKeys.OilPressure, "kPa", 0, 600, Low(0, 70, 140, 600), GaugeScheme.Boost),
        new(LiveKeys.OilLife, "%", 0, 100, Low(0, 10, 20, 100), GaugeScheme.Mono),
    };

    // Datalog CSV headers (DatalogService) that carry one of the readings above.
    private static readonly Dictionary<string, string> Headers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Coolant_C"] = LiveKeys.Coolant, ["IAT_C"] = LiveKeys.Iat, ["OilTemp_C"] = LiveKeys.OilTemp,
        ["TransTemp_C"] = LiveKeys.TransTemp, ["Battery_V"] = LiveKeys.Volts, ["ModuleVoltage_V"] = LiveKeys.Volts,
        ["KnockRetard_deg"] = LiveKeys.Knock, ["MAP_kPa"] = LiveKeys.Map, ["RPM"] = LiveKeys.Rpm,
        ["STFT1_pct"] = LiveKeys.Stft1, ["STFT2_pct"] = LiveKeys.Stft2, ["LTFT1_pct"] = LiveKeys.Ltft1, ["LTFT2_pct"] = LiveKeys.Ltft2,
        ["OilPress_kPa"] = LiveKeys.OilPressure, ["OilLife_pct"] = LiveKeys.OilLife,
    };

    private static readonly Dictionary<string, PidLimit> ByKey = Table.ToDictionary(l => l.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>The limits for a live key or a datalog column name, or null when the reading has none.</summary>
    public static PidLimit? For(string? keyOrName)
    {
        if (string.IsNullOrWhiteSpace(keyOrName)) return null;
        if (ByKey.TryGetValue(keyOrName, out var l)) return l;
        return Headers.TryGetValue(keyOrName, out var k) && ByKey.TryGetValue(k, out l) ? l : null;
    }

    /// <summary>The bands clipped to a gauge's own scale (bands outside it are dropped).</summary>
    public static IEnumerable<LimitBand> Clip(PidLimit limit, double min, double max)
    {
        foreach (var b in limit.Bands)
        {
            double from = Math.Max(b.From, min), to = Math.Min(b.To, max);
            if (to > from) yield return b with { From = from, To = to };
        }
    }
}
