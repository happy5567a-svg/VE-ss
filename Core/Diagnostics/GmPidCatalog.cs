using GTScan.Models;

namespace GTScan.Core.Diagnostics;

/// <summary>
/// Starter set of DPID-streamable PIDs for the E38 and T43. The 0x00xx PIDs use the
/// standard OBD scaling (GM reports them through $22/$2C with the same bytes as Mode $01);
/// knock retard and trans temp use the scaling GmEnhancedDecoder already applies to their
/// $22 replies. Each one names the Dashboard gauge it feeds, so the dashboard can stream
/// whatever gauges are on screen.
/// </summary>
public static class GmPidCatalog
{
    private static double U8(ReadOnlySpan<byte> b) => b[0];
    private static double U16(ReadOnlySpan<byte> b) => (b[0] << 8) | b[1];
    private static double Trim(ReadOnlySpan<byte> b) => (b[0] - 128) * 100.0 / 128.0;

    public static readonly PidDefinition Rpm = new(0x000C, "Engine RPM", 2, DpidStreamRate.Fast, b => U16(b) / 4.0, "RPM")
        { DashboardKey = LiveKeys.Rpm, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition Map = new(0x000B, "Manifold Pressure", 1, DpidStreamRate.Fast, U8, "kPa")
        { DashboardKey = LiveKeys.Map, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition Tps = new(0x0011, "Throttle Position", 1, DpidStreamRate.Fast, b => b[0] * 100.0 / 255.0, "%")
        { DashboardKey = LiveKeys.Tps, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition SparkAdvance = new(0x000E, "Spark Advance", 1, DpidStreamRate.Fast, b => b[0] / 2.0 - 64.0, "°")
        { DashboardKey = LiveKeys.Timing, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition KnockRetard = new(0x11A6, "Knock Retard", 1, DpidStreamRate.Fast, b => b[0] * 22.5 / 256.0, "°")
        { DashboardKey = LiveKeys.Knock, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition Maf = new(0x0010, "Mass Air Flow", 2, DpidStreamRate.Fast, b => U16(b) / 100.0, "g/s")
        { DashboardKey = LiveKeys.Maf, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition VehicleSpeed = new(0x000D, "Vehicle Speed", 1, DpidStreamRate.Medium, U8, "km/h")
        { DashboardKey = LiveKeys.Speed, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition Stft1 = new(0x0006, "Short Term Fuel Trim B1", 1, DpidStreamRate.Medium, Trim, "%")
        { DashboardKey = LiveKeys.Stft1, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition Stft2 = new(0x0008, "Short Term Fuel Trim B2", 1, DpidStreamRate.Medium, Trim, "%")
        { DashboardKey = LiveKeys.Stft2, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition Ltft1 = new(0x0007, "Long Term Fuel Trim B1", 1, DpidStreamRate.Slow, Trim, "%")
        { DashboardKey = LiveKeys.Ltft1, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition Ltft2 = new(0x0009, "Long Term Fuel Trim B2", 1, DpidStreamRate.Slow, Trim, "%")
        { DashboardKey = LiveKeys.Ltft2, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition Coolant = new(0x0005, "Coolant Temp", 1, DpidStreamRate.Slow, b => b[0] - 40.0, "°C")
        { DashboardKey = LiveKeys.Coolant, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition IntakeAir = new(0x000F, "Intake Air Temp", 1, DpidStreamRate.Slow, b => b[0] - 40.0, "°C")
        { DashboardKey = LiveKeys.Iat, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition ModuleVoltage = new(0x0042, "Control Module Voltage", 2, DpidStreamRate.Slow, b => U16(b) / 1000.0, "V")
        { DashboardKey = LiveKeys.Volts, Module = GmlanModuleTarget.Ecm };

    public static readonly PidDefinition TransFluidTemp = new(0x1940, "Trans Fluid Temp", 1, DpidStreamRate.Slow, b => b[0] - 40.0, "°C")
        { DashboardKey = LiveKeys.TransTemp, Module = GmlanModuleTarget.Tcm };

    public static IReadOnlyList<PidDefinition> All { get; } = new[]
    {
        Rpm, Map, Tps, SparkAdvance, KnockRetard, Maf,
        VehicleSpeed, Stft1, Stft2,
        Ltft1, Ltft2, Coolant, IntakeAir, ModuleVoltage,
        TransFluidTemp,
    };

    private static readonly Dictionary<string, PidDefinition> ByDashboardKeyMap =
        All.Where(p => p.DashboardKey != null)
           .ToDictionary(p => p.DashboardKey!, StringComparer.OrdinalIgnoreCase);

    /// <summary>The streamable PID behind a Dashboard gauge key, or null if that gauge can't be streamed.</summary>
    public static PidDefinition? ForDashboardKey(string key) =>
        ByDashboardKeyMap.TryGetValue(key, out var p) ? p : null;

    public static IEnumerable<PidDefinition> ForModule(GmlanModuleTarget module) =>
        All.Where(p => p.Module == module);
}
