using System.Collections.Concurrent;
using GTScan.Models;
using GTScan.Services;

namespace GTScan.Core.DashSkin;

/// <summary>
/// Fixed numbers the skin's calculated gauges need (DashCommand's CONST.* values), saved in settings.
/// Defaults are a Holden VE SS 6.0 auto.
/// </summary>
public static class CarProfile
{
    private static double Get(string k, double d) => Preferences.Default.Get("car." + k, d);
    private static void Set(string k, double v) => Preferences.Default.Set("car." + k, v);

    public static double TankLitres { get => Get("tank", 73); set => Set("tank", value); }
    public static double DisplacementLitres { get => Get("disp", 6.0); set => Set("disp", value); }
    public static double Stoich { get => Get("stoich", 14.68); set => Set("stoich", value); }
    public static double FuelDensityGPerL { get => Get("density", 745); set => Set("density", value); }
    public static double FuelPricePerL { get => Get("price", 2.10); set => Set("price", value); }
    public static double FinalDrive { get => Get("final", 3.27); set => Set("final", value); }
    public static double TyreCircumferenceM { get => Get("tyre", 2.05); set => Set("tyre", value); }
    public static double ShiftRpm { get => Get("shift", 6000); set => Set("shift", value); }
    public static double MaxRpm { get => Get("maxrpm", 6500); set => Set("maxrpm", value); }
    /// <summary>6L80 gear ratios (saved as "4.03,2.36,…").</summary>
    public static double[] GearRatios
    {
        get
        {
            var s = Preferences.Default.Get("car.ratios", "4.03,2.36,1.53,1.15,0.85,0.67");
            var r = s.Split(',').Select(x => double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0).Where(d => d > 0).ToArray();
            return r.Length > 0 ? r : new[] { 4.03, 2.36, 1.53, 1.15, 0.85, 0.67 };
        }
        set => Preferences.Default.Set("car.ratios", string.Join(",", value.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))));
    }

    /// <summary>Road speed (km/h) at <paramref name="rpm"/> in gear <paramref name="gear"/> (1-based).</summary>
    public static double SpeedAt(double rpm, int gear)
    {
        var r = GearRatios;
        if (gear < 1 || gear > r.Length) return 0;
        return rpm * TyreCircumferenceM * 0.06 / (r[gear - 1] * FinalDrive);
    }

    /// <summary>The CONST.* names a skin asks for.</summary>
    public static double? Const(string pid) => pid.ToUpperInvariant() switch
    {
        "CONST.FUEL_TANK_CAPACITY" => TankLitres,
        "CONST.ENGINE_DISPLACEMENT" => DisplacementLitres,
        "CONST.STOICHIOMETRIC_AIR_FUEL_RATIO" => Stoich,
        "CONST.SHIFT_RPM" => ShiftRpm,
        "CONST.MAX_RPM" => MaxRpm,
        "CONST.MIN_RPM" => 600,
        "CONST.WHEEL_CIRCUMFERENCE" => TyreCircumferenceM,
        "CONST.FINAL_DRIVE_RATIOS" => FinalDrive,
        "CALC.GEAR.NUM_GEARS" => GearRatios.Length,
        "CONST.FUEL_PRICE" => FuelPricePerL,
        "INTERNAL.IS_CONNECTED" => DashLiveSource.Running ? 1 : 0,
        var p when p.StartsWith("CONST.SPEED_ZONES.") => SpeedZone(p),
        _ => null,
    };

    // CONST.SPEED_ZONES.<gear>.MIN_SPEED / MAX_SPEED / SHIFT_SPEED: the speed band each gear covers.
    private static double? SpeedZone(string p)
    {
        var parts = p.Split('.');
        if (parts.Length != 4 || !int.TryParse(parts[2], out int g) || g < 1 || g > GearRatios.Length) return null;
        return parts[3] switch
        {
            "MIN_SPEED" => SpeedAt(1200, g),
            "MAX_SPEED" => SpeedAt(MaxRpm, g),
            "SHIFT_SPEED" => SpeedAt(ShiftRpm, g),
            _ => null,
        };
    }

    /// <summary>Text constants: which sensor the skin's calculations use (the VE has a MAF and a MAP sensor).</summary>
    public static string? ConstText(string pid) => pid.ToUpperInvariant() switch
    {
        "CONST.MAF_PID" => "SAE.MAF",
        "CONST.MAP_PID" => "CALC.MAP",
        _ => null,
    };
}

/// <summary>One value read from a module with $22: request/reply IDs, the DID and how to scale the bytes.</summary>
public sealed record DashBinding(uint Tx, uint Rx, ushort Did, Func<byte[], double> Scale, string Label);

/// <summary>
/// Live values for a skin from the car: reads only the values on the current screen ($22, read-only),
/// works out the calculated ones (fuel flow, economy, gear, fuel %), and keeps the last value of each.
/// Holden VE E38 bindings; the 6L80 gear comes from RPM and speed until the TCM's gear ID is confirmed.
/// </summary>
public sealed class DashLiveSource : IDashValueSource, IDashTextSource, IDisposable
{
    /// <summary>True while a dashboard is reading the car.</summary>
    public static bool Running { get; private set; }

    // Read every pass (needles that move fast, and what the trip computer needs); the rest every 6th pass.
    private static readonly HashSet<ushort> Fast = new() { 0x000C, 0x000D, 0x0010, 0x0044, 0x000B, 0x0004, 0x000E, 0x0006, 0x0007, 0x0014 };
    private int _pass;
    private static uint U(byte[] d) { uint v = 0; foreach (var b in d) v = v << 8 | b; return v; }
    private static DashBinding E(ushort did, Func<byte[], double> f, string label) => new(0x7E0, 0x7E8, did, f, label);

    /// <summary>Skin value name → E38 $22 DID (scalings from the E38's own ID table).</summary>
    public static readonly Dictionary<string, DashBinding> Bindings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SAE.RPM"] = E(0x000C, d => U(d) * 0.25, "Engine speed"),
        ["SAE.VSS"] = E(0x000D, d => U(d), "Vehicle speed"),
        ["SAE.ECT"] = E(0x0005, d => U(d) - 40.0, "Coolant temp"),
        ["SAE.IAT"] = E(0x000F, d => U(d) - 40.0, "Intake air temp"),
        ["SAE_IAT"] = E(0x000F, d => U(d) - 40.0, "Intake air temp"),
        ["SAE.AAT"] = E(0x0046, d => U(d) - 40.0, "Ambient air temp"),
        ["SAE_AAT"] = E(0x0046, d => U(d) - 40.0, "Ambient air temp"),
        ["SAE.MAF"] = E(0x0010, d => U(d) / 100.0, "Mass air flow"),
        ["CALC.MAF"] = E(0x0010, d => U(d) / 100.0, "Mass air flow"),
        ["SAE.LOAD_PCT"] = E(0x0004, d => U(d) / 2.55, "Engine load"),
        ["SAE.SHRTFT1"] = E(0x0006, d => (U(d) - 128) / 1.28, "Short term trim B1"),
        ["SAE.LONGFT1"] = E(0x0007, d => (U(d) - 128) / 1.28, "Long term trim B1"),
        ["SAE.SPARKADV"] = E(0x000E, d => U(d) / 2.0 - 64, "Spark advance"),
        ["SAE.O2S11.O2SV"] = E(0x0014, d => (d.Length > 0 ? d[0] : 0) * 0.005, "O2 B1S1"),
        ["CALC.LAMBDA_COMMANDED"] = E(0x0044, d => U(d) / 32768.0, "Commanded lambda"),
        ["GM.ENGINE.EOP"] = E(0x1470, d => U(d) * 4.0, "Oil pressure (kPa)"),        // scaling to confirm on the car
        ["CALC.FUEL_LEVEL"] = E(0x132A, d => U(d) / 64.0, "Fuel level (L)"),
        ["CALC.MAP"] = E(0x000B, d => U(d), "Manifold pressure"),
        // Fixed 10 Dec 2026: the E38 does have an oil-temp ID, $22 1154 "Estimated Engine Oil Temperature"
        // (x-40 °C, checked against the car's catalog and logs). This dial used to show $1940 (trans temp),
        // whose ECM copy reads a default 0 °C, not the TCM's value.
        ["SAE.EOT"] = E(0x1154, d => (d.Length > 0 ? d[0] : 0) - 40.0, "Oil temp"),
        // No fuel-rail pressure sensor on the VE: that dial shows ignition (battery) voltage, $1141 = V × 10.
        [DashSkinPatch.BatteryPid] = E(0x1141, d => U(d) / 10.0, "Battery volts"),
    };

    private readonly IScantoolService _scantool;
    private readonly ConcurrentDictionary<string, double> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<ushort, double> _raw = new();
    private CancellationTokenSource? _cts;
    private Func<IReadOnlyCollection<string>>? _wanted;

    public DashLiveSource(IScantoolService scantool) => _scantool = scantool;

    public int Reads { get; private set; }
    public string Status { get; private set; } = "";

    public void Start(Func<IReadOnlyCollection<string>> wantedPids)
    {
        Stop();
        _wanted = wantedPids;
        _cts = new CancellationTokenSource();
        Running = true;
        var ct = _cts.Token;
        _ = Task.Run(() => LoopAsync(ct), ct);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        Running = false;
        TripComputer.Shared.Save();
    }

    public void Dispose() => Stop();

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var want = _wanted?.Invoke() ?? Array.Empty<string>();
                // Everything the screen needs, plus what the calculated values are built from, plus what the
                // trip computer needs on every page (speed, rpm, airflow, lambda).
                var dids = new HashSet<DashBinding>();
                foreach (var p in want.Concat(TripPids)) foreach (var b in SourcesFor(p)) dids.Add(b);
                if (want.Any(p => p.StartsWith("CALC.TRIP.BOOST", StringComparison.OrdinalIgnoreCase))) dids.Add(Bindings["CALC.MAP"]);
                bool all = _pass++ % 6 == 0;

                foreach (var b in dids.GroupBy(x => x.Did).Select(g => g.First()).Where(b => all || Fast.Contains(b.Did)))
                {
                    if (ct.IsCancellationRequested) break;
                    var r = await _scantool.RequestModuleAsync(b.Tx, b.Rx, new byte[] { 0x22, (byte)(b.Did >> 8), (byte)b.Did }, 250, ObdProtocol.HSCAN, forceBus: true);
                    if (r.IsPositive && r.Payload.Length > 3 && (r.Payload[1] << 8 | r.Payload[2]) == b.Did)
                    {
                        _raw[b.Did] = b.Scale(r.Payload[3..]);
                        Reads++;
                    }
                }
                foreach (var kv in Bindings)
                    if (_raw.TryGetValue(kv.Value.Did, out var v)) _values[kv.Key] = v;
                Calculate();
                Status = $"{Reads} reads";
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Status = ex.Message; await Task.Delay(500, ct).ContinueWith(_ => { }); }
        }
    }

    private static readonly string[] TripPids = { "SAE.RPM", "SAE.VSS", "SAE.MAF", "CALC.LAMBDA_COMMANDED" };

    private static IEnumerable<DashBinding> SourcesFor(string pid)
    {
        if (Bindings.TryGetValue(pid, out var b)) { yield return b; yield break; }
        string p = pid.ToUpperInvariant();
        if (p.StartsWith("CALC.FUEL_FLOW") || p.StartsWith("SAE.FUEL_FLOW") || p.StartsWith("CALC.FC") || p.StartsWith("CALC.DTE") || p.StartsWith("CALC.TTE"))
        {
            yield return Bindings["SAE.MAF"];
            yield return Bindings["SAE.VSS"];
            yield return Bindings["CALC.LAMBDA_COMMANDED"];
            yield return Bindings["CALC.FUEL_LEVEL"];
        }
        if (p is "CALC.ENGINE_POWER" or "CALC.ENGINE_TORQUE")
        {
            yield return Bindings["SAE.MAF"];
            yield return Bindings["SAE.RPM"];
            yield return Bindings["CALC.LAMBDA_COMMANDED"];
        }
        if (p.StartsWith("CALC.GEAR") || p == "CALC.VSS_C")
        {
            yield return Bindings["SAE.RPM"];
            yield return Bindings["SAE.VSS"];
        }
        if (p == "SAE.FLI") yield return Bindings["CALC.FUEL_LEVEL"];
        if (p is "CALC.AFR_COMMANDED") yield return Bindings["CALC.LAMBDA_COMMANDED"];
    }

    /// <summary>The calculated values (DashCommand's CALC.*), from the raw readings.</summary>
    private void Calculate()
    {
        double? V(string k) => _values.TryGetValue(k, out var v) ? v : null;
        var maf = V("SAE.MAF"); var vss = V("SAE.VSS"); var lam = V("CALC.LAMBDA_COMMANDED"); var rpm = V("SAE.RPM"); var litres = V("CALC.FUEL_LEVEL");

        if (litres is not null) _values["SAE.FLI"] = Math.Clamp(litres.Value / CarProfile.TankLitres * 100, 0, 100);
        if (lam is not null) _values["CALC.AFR_COMMANDED"] = lam.Value * CarProfile.Stoich;

        if (maf is not null)
        {
            double afr = (lam is > 0.5 and < 2 ? lam.Value : 1.0) * CarProfile.Stoich;
            // litres per hour, times what fill-ups have shown the estimate needs (1.0 until then)
            double lph = maf.Value / afr / CarProfile.FuelDensityGPerL * 3600 * TripComputer.Shared.FuelCorrection;
            _values["CALC.FUEL_FLOW"] = lph;
            // Engine power/torque estimate from fuel burned (≈30 % of 43 MJ/kg). An estimate, not a dyno figure.
            double kw = maf.Value / afr * 43.0 * 0.30;
            _values["CALC.ENGINE_POWER"] = kw;
            if (rpm is > 400) _values["CALC.ENGINE_TORQUE"] = kw * 9549 / rpm.Value;
            _values["SAE.FUEL_FLOW"] = lph;
            if (vss is > 3) _values["CALC.FC.IFC"] = lph / vss.Value * 100;           // L/100 km
            if (litres is not null && lph > 0.1)
            {
                _values["CALC.TTE"] = litres.Value / lph * 60;                        // minutes to empty
                if (V("CALC.FC.IFC") is { } ifc and > 0) _values["CALC.DTE"] = litres.Value / ifc * 100;   // km to empty
            }
        }

        // 6L80 gear from engine/road speed (converter slip makes this approximate at light load).
        if (rpm is > 400 && vss is > 5)
        {
            double wheelRpm = vss.Value / 3.6 / CarProfile.TyreCircumferenceM * 60;
            double ratio = rpm.Value / (wheelRpm * CarProfile.FinalDrive);
            int best = 0; double err = double.MaxValue;
            for (int i = 0; i < CarProfile.GearRatios.Length; i++)
            {
                double e = Math.Abs(CarProfile.GearRatios[i] - ratio) / CarProfile.GearRatios[i];
                if (e < err) { err = e; best = i + 1; }
            }
            if (err < 0.15) _values["CALC.GEAR.CURRENT"] = best; else _values.TryRemove("CALC.GEAR.CURRENT", out _);

            // Suggested gear: the highest gear that keeps the engine above 1500 rpm at this speed.
            int sug = 1;
            for (int g = CarProfile.GearRatios.Length; g >= 1; g--)
                if (vss.Value >= CarProfile.SpeedAt(1500, g)) { sug = g; break; }
            _values["CALC.GEAR.SUGGESTED"] = sug;

            // Shift light: up near the shift point, down when lugging (1 / −1 / 0).
            int cur = err < 0.15 ? best : 0;
            _values["CALC.GEAR.SHIFT_INDICATOR"] = rpm.Value >= CarProfile.ShiftRpm && cur < CarProfile.GearRatios.Length ? 1
                : rpm.Value < 1200 && cur > 1 && vss.Value > 10 ? -1 : 0;
        }
        else if (vss is not null && vss < 2)
        {
            _values["CALC.GEAR.CURRENT"] = 0;
            _values["CALC.GEAR.SUGGESTED"] = 1;
            _values["CALC.GEAR.SHIFT_INDICATOR"] = 0;
        }
        if (vss is not null) _values["CALC.VSS_C"] = vss.Value;

        TripComputer.Shared.Update(DateTime.Now, vss, rpm, V("CALC.FUEL_FLOW"), V("CALC.ENGINE_POWER"), V("CALC.ENGINE_TORQUE"),
            V("CALC.MAP"), V("CALC.GEAR.CURRENT") is { } gc ? (int)gc : null, V("CALC.GEAR.SUGGESTED") is { } gs ? (int)gs : null);
    }

    public string? GetText(string pid)
    {
        if (pid.Equals("CALC.TTE", StringComparison.OrdinalIgnoreCase))
            return _values.TryGetValue("CALC.TTE", out var m) ? TripComputer.Hm(m * 60) : null;
        return TripComputer.Shared.GetText(pid) ?? CarProfile.ConstText(pid);
    }

    public double? Get(string pid)
    {
        if (CarProfile.Const(pid) is { } c) return c;
        if (_values.TryGetValue(pid, out var v)) return v;
        return TripComputer.Shared.Get(pid);
    }
}
