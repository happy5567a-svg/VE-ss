namespace GTScan.Core.Diagnostics;

/// <summary>
/// The one set of names every live value goes by. The dashboard catalog
/// (LiveParameterCatalog), the DPID stream catalog (GmPidCatalog), the $01/$22 poll in
/// ScantoolService and the Live page sections all use these, so a gauge, a streamed PID
/// and a polled PID for the same reading can't drift apart. The values are what saved
/// dashboard layouts store, so they must never change.
///
/// A poll is handed a set of these keys and reads only the PIDs behind them, which is
/// what keeps a dashboard with six gauges from waiting on forty-odd round trips.
/// </summary>
public static class LiveKeys
{
    // --- SAE Mode $01 (ECM) ---
    public const string Rpm = "rpm";
    public const string Speed = "speed";
    public const string Coolant = "coolant";
    public const string Iat = "iat";
    public const string Tps = "tps";
    public const string Map = "map";
    public const string Volts = "volts";
    public const string Maf = "maf";
    public const string Timing = "timing";
    public const string Stft1 = "stft1";
    public const string Ltft1 = "ltft1";
    public const string Stft2 = "stft2";
    public const string Ltft2 = "ltft2";
    public const string FuelLevel = "fuellvl";
    public const string Baro = "baro";
    public const string O2B1 = "o2b1";
    public const string O2B2 = "o2b2";
    public const string RelThrottle = "relthr";
    public const string AbsThrottleB = "absthrb";

    // --- GM enhanced $22: engine (ECM) ---
    public const string OilPressure = "oilp";
    public const string OilTemp = "oilt";
    public const string OilLife = "oillife";
    public const string Knock = "knock";
    public const string Ethanol = "ethanol";
    public const string CmpRetard = "cmpret";
    public const string RailPressure = "railp";
    public const string InjectorPw = "injpw";
    /// <summary>All eight per-cylinder misfire counters ($22 1201..1208), read as one group.</summary>
    public const string Misfires = "misfires";

    // --- GM enhanced $22: transmission (TCM) ---
    public const string TransTemp = "tft";
    public const string Gear = "gear";
    public const string TccSlip = "tccslip";

    // --- Chassis / climate ---
    public const string WheelFl = "wsfl";
    public const string WheelFr = "wsfr";
    public const string WheelRl = "wsrl";
    public const string WheelRr = "wsrr";
    public const string AcPressure = "acp";
    public const string EvapTemp = "evap";
    public const string Cabin = "cabin";
    public const string Ambient = "ambient";

    // --- Pedal & demand ---
    public const string App = "app";
    public const string App1V = "app1v";
    public const string App2V = "app2v";
    public const string Demand = "demand";
    public const string DesiredThrottle = "desthr";

    // --- Derived on the phone, not read from the car ---
    public const string EstHp = "esthp";
    public const string EstTorque = "esttq";

    public static readonly IReadOnlySet<string> WheelSpeeds = Of(WheelFl, WheelFr, WheelRl, WheelRr);
    public static readonly IReadOnlySet<string> Pedal = Of(App, App1V, App2V);

    /// <summary>Keys answered by the enhanced $22 read (everything else comes from Mode $01).</summary>
    public static readonly IReadOnlySet<string> Enhanced = Of(
        OilPressure, OilTemp, OilLife, Knock, Ethanol, CmpRetard, RailPressure, InjectorPw, Misfires,
        TransTemp, Gear, TccSlip,
        WheelFl, WheelFr, WheelRl, WheelRr, AcPressure, EvapTemp, Cabin, Ambient,
        App, App1V, App2V, Demand, DesiredThrottle);

    /// <summary>
    /// The keys to actually read for <paramref name="shown"/>: derived values pull in the
    /// readings they're worked out from.
    /// </summary>
    public static HashSet<string> ToRead(IEnumerable<string> shown)
    {
        var set = new HashSet<string>(shown, StringComparer.OrdinalIgnoreCase);
        if (set.Contains(EstHp) || set.Contains(EstTorque))
        {
            set.Add(Maf);
            set.Add(Rpm);
        }
        return set;
    }

    /// <summary>True when <paramref name="want"/> is null (read everything) or asks for any of <paramref name="keys"/>.</summary>
    public static bool Wants(IReadOnlySet<string>? want, params string[] keys)
    {
        if (want == null) return true;
        foreach (var k in keys)
            if (want.Contains(k)) return true;
        return false;
    }

    public static bool WantsAny(IReadOnlySet<string>? want, IReadOnlySet<string> keys) =>
        want == null || keys.Overlaps(want);

    public static HashSet<string> Of(params string[] keys) => new(keys, StringComparer.OrdinalIgnoreCase);
}
