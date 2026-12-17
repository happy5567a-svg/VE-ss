using System.Globalization;
using System.Text.Json;

namespace GTScan.Core.DashSkin;

/// <summary>
/// The skin's trip computer (DashCommand's CALC.TRIP.* values) for five trips:
/// A and B (you reset them), F (since the last fill-up), P (this drive: starts again after 20 min parked)
/// and T (total, never reset). Fed from the live values about ten times a second while the dashboard
/// reads the car; saved to the phone every 30 s and when the dashboard closes.
/// Also keeps the fuel-consumption page's averages and history bars, and the fill-up screen's numbers.
/// </summary>
public sealed class TripComputer
{
    // Keys first: static fields initialise in order, and Load() needs them.
    public static readonly string[] Keys = { "A", "B", "F", "P", "T" };

    public static TripComputer Shared { get; } = Load();

    public sealed class Trip
    {
        public DateTime Start { get; set; } = DateTime.Now;
        public double ElapsedS { get; set; }      // engine running
        public double DriveS { get; set; }        // moving
        public double IdleS { get; set; }         // running, stopped
        public double Km { get; set; }
        public double FuelL { get; set; }
        public double SpeedMax { get; set; }
        public double RpmMax { get; set; }
        public double RpmSum { get; set; }        // rpm × s
        public double FlowMax { get; set; }
        public double PowerMax { get; set; }
        public double TorqueMax { get; set; }
        public double? BoostMax { get; set; }     // bar (negative = vacuum)
        public double BoostSum { get; set; }      // bar × s
        public double BoostS { get; set; }
        public double AccelMax { get; set; }      // g
        public double BrakeMax { get; set; }      // g
        public int Stops { get; set; }
        public int Fillups { get; set; }
        public double[] GearS { get; set; } = new double[8];    // 0 = neutral, 1–6, 7 = wrong gear
        public double[] GearKm { get; set; } = new double[8];
    }

    public Dictionary<string, Trip> Trips { get; set; } = Keys.ToDictionary(k => k, _ => new Trip());
    public DateTime LastUpdate { get; set; }

    // Fuel consumption page: average since its reset, and 17 history bars (one a minute, newest first).
    public double FcKm { get; set; }
    public double FcFuelL { get; set; }
    public double FcSeconds { get; set; }
    public double IfcSum { get; set; }
    public double IfcS { get; set; }
    public List<double> AfcHistory { get; set; } = new();
    private double _barKm, _barFuel, _barS;

    // Fill-up screen (DashCommand's ppe_fuel_adjustment / ppe_fuel_price_adjust, as fractions and $).
    public double FuelAdjust { get; set; }
    public double PriceAdjust { get; set; }
    public int FillupStatus { get; set; }

    /// <summary>Fuel-flow calibration from fill-ups: 1.0 until a fill-up says the estimate reads high or low.</summary>
    public double FuelCorrection { get; set; } = 1.0;

    private bool _moving;
    private double? _lastVss;
    private DateTime _lastSave;
    private readonly object _lock = new();

    private static string FilePath => Path.Combine(FileSystem.AppDataDirectory, "skin_trips.json");

    private static TripComputer Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var t = JsonSerializer.Deserialize<TripComputer>(File.ReadAllText(FilePath));
                if (t is not null)
                {
                    foreach (var k in Keys) if (!t.Trips.ContainsKey(k)) t.Trips[k] = new Trip();
                    return t;
                }
            }
        }
        catch { /* start fresh */ }
        return new TripComputer();
    }

    public void Save()
    {
        lock (_lock)
        {
            try
            {
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
                _lastSave = DateTime.Now;
            }
            catch { }
        }
    }

    /// <summary>One step of live data. Speeds km/h, flow L/h (already corrected), power kW, torque N·m, MAP kPa.</summary>
    public void Update(DateTime now, double? vss, double? rpm, double? flowLph, double? kw, double? nm, double? mapKpa,
                       int? gear, int? suggested)
    {
        lock (_lock)
        {
            double dt = LastUpdate == default ? 0 : (now - LastUpdate).TotalSeconds;
            // A gap (app closed, car off): the drive trip starts again after 20 minutes away.
            if (dt > 20 * 60) Reset("P");
            if (dt <= 0 || dt > 5) { LastUpdate = now; _lastVss = vss; return; }
            LastUpdate = now;
            bool running = rpm is > 300;
            if (!running) { _lastVss = vss; return; }

            double v = vss ?? 0;
            double km = v * dt / 3600.0;
            double fuel = (flowLph ?? 0) * dt / 3600.0;
            bool moving = v > 2;
            double? boost = mapKpa is null ? null : (mapKpa.Value - 101.3) / 100.0;
            double accelG = _lastVss is null ? 0 : (v - _lastVss.Value) / 3.6 / dt / 9.81;
            _lastVss = vss;
            int gi = gear is > 0 and < 7 ? gear.Value : 0;
            bool wrong = moving && gear is > 0 && suggested is > 0 && Math.Abs(gear.Value - suggested.Value) >= 2;

            foreach (var t in Trips.Values)
            {
                t.ElapsedS += dt;
                if (moving) t.DriveS += dt; else t.IdleS += dt;
                t.Km += km;
                t.FuelL += fuel;
                t.SpeedMax = Math.Max(t.SpeedMax, v);
                t.RpmMax = Math.Max(t.RpmMax, rpm!.Value);
                t.RpmSum += rpm.Value * dt;
                if (flowLph is { } f) t.FlowMax = Math.Max(t.FlowMax, f);
                if (kw is { } p) t.PowerMax = Math.Max(t.PowerMax, p);
                if (nm is { } q) t.TorqueMax = Math.Max(t.TorqueMax, q);
                if (boost is { } b)
                {
                    t.BoostMax = t.BoostMax is null ? b : Math.Max(t.BoostMax.Value, b);
                    t.BoostSum += b * dt;
                    t.BoostS += dt;
                }
                if (Math.Abs(accelG) < 1.5)    // ignore glitches
                {
                    if (accelG > 0) t.AccelMax = Math.Max(t.AccelMax, accelG);
                    else t.BrakeMax = Math.Max(t.BrakeMax, -accelG);
                }
                if (_moving && !moving) t.Stops++;
                if (moving)
                {
                    t.GearS[gi] += dt;
                    t.GearKm[gi] += km;
                    if (wrong) { t.GearS[7] += dt; t.GearKm[7] += km; }
                }
            }
            _moving = moving;

            FcKm += km; FcFuelL += fuel; FcSeconds += dt;
            if (moving && flowLph is { } fl) { IfcSum += fl / v * 100 * dt; IfcS += dt; }
            _barKm += km; _barFuel += fuel; _barS += dt;
            if (_barS >= 60)
            {
                AfcHistory.Insert(0, _barKm > 0.05 ? _barFuel / _barKm * 100 : 0);
                if (AfcHistory.Count > 17) AfcHistory.RemoveAt(17);
                _barKm = _barFuel = _barS = 0;
            }
        }
        if ((now - _lastSave).TotalSeconds > 30) Save();
    }

    public void Reset(string key)
    {
        lock (_lock) Trips[key] = new Trip();
    }

    /// <summary>"Reset all": trips A and B and this drive (the total and fill-up trips stay).</summary>
    public void ResetAll()
    {
        Reset("A"); Reset("B"); Reset("P");
    }

    public void ResetFuelConsumption()
    {
        lock (_lock) { FcKm = FcFuelL = FcSeconds = IfcSum = IfcS = 0; AfcHistory.Clear(); }
    }

    /// <summary>Fill-up saved: learn the correction (what was pumped vs what was estimated) and the price.</summary>
    public void CommitFillup()
    {
        lock (_lock)
        {
            FuelCorrection = Math.Clamp(FuelCorrection * (1 + FuelAdjust), 0.5, 2.0);
            CarProfile.FuelPricePerL = Math.Max(0, CarProfile.FuelPricePerL + PriceAdjust);
            FuelAdjust = PriceAdjust = 0;
        }
        Save();
    }

    public void CountFillup()
    {
        lock (_lock) foreach (var t in Trips.Values) t.Fillups++;
    }

    // ---- values the skin asks for ---------------------------------------------------------------

    public double? Get(string pid)
    {
        string p = pid.ToUpperInvariant();
        if (p == "CALC.FILLUP.FUEL_USED") return Trips["F"].FuelL * (1 + FuelAdjust);
        if (p == "CALC.FILLUP.FUEL_PRICE") return CarProfile.FuelPricePerL + PriceAdjust;
        if (p == "CALC.FILLUP.CORRECTION") return FuelAdjust * 100;
        if (p == "CALC.FC.AVERAGE" || p == "CALC.FC.AVERAGE_FUEL_CONSUMPTION") return FcKm > 0.1 ? FcFuelL / FcKm * 100 : null;
        if (p == "CALC.FUEL_FLOW_AVG") return FcSeconds > 5 ? FcFuelL / FcSeconds * 3600 : null;
        if (p == "CALC.FC.IFC_AVG") return IfcS > 5 ? IfcSum / IfcS : null;
        if (p.StartsWith("CALC.FC.AFC.") && int.TryParse(p[12..], out int bar))
            return bar - 1 < AfcHistory.Count ? AfcHistory[bar - 1] : null;
        if (!p.StartsWith("CALC.TRIP.")) return null;

        int dot = p.LastIndexOf('.');
        string key = p[(dot + 1)..];
        if (!Trips.TryGetValue(key, out var t)) return null;
        string m = p[10..dot];
        return m switch
        {
            "DISTANCE" => t.Km,
            "FUEL_USED" => t.FuelL,
            "FUEL_COST" => t.FuelL * CarProfile.FuelPricePerL,
            "AFC" => t.Km > 0.1 ? t.FuelL / t.Km * 100 : null,
            "SPEED.MAX" => t.SpeedMax,
            "SPEED.AVG_WI" => t.ElapsedS > 1 ? t.Km / (t.ElapsedS / 3600) : null,
            "SPEED.AVG_NI" => t.DriveS > 1 ? t.Km / (t.DriveS / 3600) : null,
            "RPM.MAX" => t.RpmMax,
            "RPM.AVG" => t.ElapsedS > 1 ? t.RpmSum / t.ElapsedS : null,
            "FUEL_FLOW.MAX" => t.FlowMax,
            "FUEL_FLOW.AVG" => t.ElapsedS > 1 ? t.FuelL / t.ElapsedS * 3600 : null,
            "POWER.MAX" => t.PowerMax,
            "TORQUE.MAX" => t.TorqueMax,
            "BOOST.MAX_BOOST" => t.BoostMax,
            "BOOST.AVG" => t.BoostS > 1 ? t.BoostSum / t.BoostS : null,
            "ACCEL.FORWARD.MAX" => t.AccelMax,
            "ACCEL.BRAKING.MAX" => t.BrakeMax,
            "STOPS" => t.Stops,
            "FILLUPS" => t.Fillups,
            "CO2.TOTAL" => t.FuelL * 2.31,                                   // kg (2.31 kg CO2 per litre of petrol)
            "CO2.RATE" => t.Km > 0.1 ? t.FuelL * 2310 / t.Km : null,         // g/km
            _ when m.StartsWith("GEAR.") => GearPct(t, m),
            _ => null,
        };
    }

    private static double? GearPct(Trip t, string m)
    {
        // GEAR.<1-6|N|WG>.<TIME_PCT|DISTANCE_PCT>
        var parts = m.Split('.');
        if (parts.Length != 3) return null;
        int i = parts[1] switch { "N" => 0, "WG" => 7, var g => int.TryParse(g, out int n) ? n : -1 };
        if (i < 0 || i > 7) return null;
        if (parts[2] == "TIME_PCT") { double all = t.DriveS; return all > 1 ? t.GearS[i] / all * 100 : 0; }
        if (parts[2] == "DISTANCE_PCT") { double all = t.Km; return all > 0.01 ? t.GearKm[i] / all * 100 : 0; }
        return null;
    }

    /// <summary>Text values: trip times ("h:mm") and start times.</summary>
    public string? GetText(string pid)
    {
        string p = pid.ToUpperInvariant();
        if (!p.StartsWith("CALC.TRIP.TIME.")) return null;
        int dot = p.LastIndexOf('.');
        if (!Trips.TryGetValue(p[(dot + 1)..], out var t)) return null;
        return p[15..dot] switch
        {
            "ELAPSED" => Hm(t.ElapsedS),
            "DRIVE" => Hm(t.DriveS),
            "IDLE" => Hm(t.IdleS),
            "START" => t.Start.Date == DateTime.Today ? t.Start.ToString("HH:mm", CultureInfo.InvariantCulture)
                       : t.Start.ToString("d MMM", CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    public static string Hm(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)ts.TotalHours}:{ts.Minutes:00}";
    }
}
