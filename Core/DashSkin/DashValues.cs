using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GTScan.Core.DashSkin;

/// <summary>Where a skin's values come from. Null = not available (gauge rests at zero, readout shows "--").</summary>
public interface IDashValueSource
{
    double? Get(string pid);
}

/// <summary>A source that also has text values (trip times "1:25", unit names, which sensor a value comes from).</summary>
public interface IDashTextSource
{
    string? GetText(string pid);
}

public static class DashText
{
    /// <summary>The text form of a value, when it has one: unit names first, then the source's own.</summary>
    public static string? Get(IDashValueSource values, string pid) =>
        DashUnits.Text(pid) ?? (values as IDashTextSource)?.GetText(pid);
}

/// <summary>Fixed values, for previewing a skin without the car.</summary>
public sealed class DemoValueSource : IDashValueSource, IDashTextSource
{
    public Dictionary<string, double> Values { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SAE.RPM"] = 3000, ["SAE.VSS"] = 100, ["SAE.ECT"] = 90, ["CALC.FUEL_LEVEL"] = 40, ["SAE.FLI"] = 55,
        ["SAE.EOT"] = 85, ["GM.ENGINE.EOP"] = 300, ["GM.VOLTS"] = 14.2, ["SAE.IAT"] = 30, ["SAE.AAT"] = 22, ["SAE.MAF"] = 25,
        ["CALC.GEAR.CURRENT"] = 3, ["CALC.FUEL_FLOW"] = 8.5, ["CALC.FC.IFC"] = 12.4,
        ["CALC.AFR_ACTUAL"] = 14.7, ["CALC.AFR_COMMANDED"] = 14.7, ["CALC.ENGINE_POWER"] = 45, ["CALC.ENGINE_TORQUE"] = 143,
        ["SAE.LOAD_PCT"] = 35, ["SAE.SPARKADV"] = 28, ["SAE.SHRTFT1"] = 1.5, ["SAE.LONGFT1"] = -2.3, ["SAE.O2S11.O2SV"] = 0.45,
        ["CALC.FC.AVERAGE"] = 13.1, ["CALC.DTE"] = 310, ["CALC.MAP"] = 45, ["CALC.MAF"] = 25,
    };
    public double? Get(string pid) => Values.TryGetValue(pid, out var v) ? v
        : CarProfile.Const(pid) ?? TripComputer.Shared.Get(pid);

    public string? GetText(string pid) => TripComputer.Shared.GetText(pid) ?? CarProfile.ConstText(pid)
        ?? (pid.Equals("CALC.TTE", StringComparison.OrdinalIgnoreCase) ? "4:35" : null);
}

/// <summary>
/// The unit names a skin asks for (DashCommand's "Volume", "Distance", "Speed"… values). The skin picks
/// which label to show ("l" or "gal (US)") by comparing these. GTScan is metric.
/// </summary>
public static class DashUnits
{
    private static readonly Dictionary<string, string> Metric = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Volume"] = "l", ["Distance"] = "km", ["Speed"] = "km/h", ["Fuel economy/consumption"] = "l/100km",
        ["Temperature"] = "°C", ["Pressure"] = "kPa", ["Fluid pressure"] = "kPa", ["Boost pressure"] = "bar",
        ["Power"] = "kW", ["Torque"] = "N·m", ["CO2 emission"] = "g/km", ["Weight"] = "kg", ["Currency symbol"] = "$",
    };

    public static string? Text(string pid) => Metric.TryGetValue(pid, out var u) ? u : null;
}

/// <summary>printf-style formats used in skins ("%.0f", "%5.1f %%", "%d").</summary>
public static class DashFormat
{
    private static readonly Regex Spec = new(@"%(?<flags>[-+ 0#]*)(?<w>\d*)(?:\.(?<p>\d+))?(?<t>[fdisgx%])", RegexOptions.Compiled);

    public static string Apply(string fmt, double? value, string? text = null)
    {
        if (fmt.IndexOf('%') < 0) return fmt;
        return Spec.Replace(fmt, m =>
        {
            char t = m.Groups["t"].Value[0];
            if (t == '%') return "%";
            if (t == 's') return text ?? (value is null ? "--" : value.Value.ToString("0.##", CultureInfo.InvariantCulture));
            if (value is null) return "--";
            double v = value.Value;
            int prec = m.Groups["p"].Success ? int.Parse(m.Groups["p"].Value, CultureInfo.InvariantCulture) : (t == 'f' ? 6 : 0);
            string s = t switch
            {
                'd' or 'i' => Math.Round(v).ToString("0", CultureInfo.InvariantCulture),
                'x' => ((long)Math.Round(v)).ToString("X", CultureInfo.InvariantCulture),
                _ => v.ToString("F" + prec, CultureInfo.InvariantCulture),
            };
            if (m.Groups["flags"].Value.Contains('+') && v >= 0) s = "+" + s;
            if (int.TryParse(m.Groups["w"].Value, out int w) && s.Length < w)
                s = m.Groups["flags"].Value.Contains('-') ? s.PadRight(w) : s.PadLeft(w, m.Groups["flags"].Value.Contains('0') ? '0' : ' ');
            return s;
        });
    }
}

/// <summary>A skin condition (type 304): up to two comparisons joined by AND/OR.</summary>
public static class DashCondition
{
    // Operator codes as DashCommand stores them: 1 =, 2 ≠, 3 <, 4 >, 5 ≤, 6 ≥.
    private static bool Compare(int op, double a, double b) => op switch
    {
        1 => Math.Abs(a - b) < 1e-9,
        2 => Math.Abs(a - b) >= 1e-9,
        3 => a < b,
        4 => a > b,
        5 => a <= b,
        6 => a >= b,
        _ => false,
    };

    public static bool Evaluate(DashObject o, IDashValueSource values)
    {
        bool One(int n, out bool used)
        {
            used = false;
            var op = o.Props.Element($"condition_operator{n}")?.Value;
            var pid = o.Props.Element($"condition_obdii_value{n}")?.Element("pid")?.Value;
            if (op is null || pid is null) return false;
            used = true;
            int.TryParse(op, out int code);
            string raw = o.Props.Element($"condition_value{n}")?.Value ?? "";
            // Unit names ("l", "km/h"…), other text values and "N/A" (value missing) are compared as text.
            var v = values.Get(pid);
            if (v is null && DashText.Get(values, pid) is { } text)
            {
                if (raw == "N/A") return code == 2;
                return code == 1 ? text.Equals(raw, StringComparison.OrdinalIgnoreCase) : code == 2 && !text.Equals(raw, StringComparison.OrdinalIgnoreCase);
            }
            if (raw == "N/A") return code == 1 ? v is null : code == 2 && v is not null;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double target)) return false;
            return v is not null && Compare(code, v.Value, target);
        }
        bool a = One(1, out _);
        string logic = o.Props.Element("condition_logic_operator2")?.Value ?? "";
        bool b = One(2, out bool used2);
        if (!used2) return a;
        // 1 = AND, 2 = OR; anything else = only the first condition counts.
        return logic switch { "1" => a && b, "2" => a || b, _ => a };
    }
}

/// <summary>
/// Smooths needle movement the way DashCommand does (unless the skin disables it for that value):
/// each frame moves a fraction of the way to the new value.
/// </summary>
public sealed class DashSmoother
{
    private readonly Dictionary<string, (double Value, long Ticks)> _shown = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How far the needle moves toward the new value per 40 ms; the same feel at any frame rate.</summary>
    public double Factor { get; set; } = 0.35;

    public double? Step(string pid, double? target)
    {
        if (target is null) { _shown.Remove(pid); return null; }
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!_shown.TryGetValue(pid, out var cur)) cur = (target.Value, now);
        double dt = Math.Clamp((now - cur.Ticks) / (double)System.Diagnostics.Stopwatch.Frequency, 0, 0.5);
        double k = 1 - Math.Pow(1 - Factor, dt / 0.040);
        double v = cur.Value + (target.Value - cur.Value) * k;
        if (Math.Abs(target.Value - v) < 1e-3) v = target.Value;
        _shown[pid] = (v, now);
        return v;
    }
}
