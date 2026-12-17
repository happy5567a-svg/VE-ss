using GTScan.Models;

namespace GTScan.Core.Diagnostics;

/// <summary>
/// A module the app knows how to address, with the bus it is expected on.
/// ShortName and Description are init-only display metadata for the per-module view;
/// the positional constructor is unchanged so every existing call site still compiles.
/// </summary>
public sealed record VehicleModule(string Name, uint RequestId, uint ResponseId, ObdProtocol DefaultBus)
{
    /// <summary>Short badge name for the UI, e.g. "ECM".</summary>
    public string ShortName { get; init; } = "";

    /// <summary>One-line plain description for the per-module view.</summary>
    public string Description { get; init; } = "";

    /// <summary>GM diagnostic address (the byte a module returns to $1A B0), e.g. 0x11 for the ECM.</summary>
    public byte DiagAddress { get; init; }
}

/// <summary>
/// Holden VE module addresses, confirmed from GM DPS 4.56 logs on this car (VIN
/// 6G1EK5EY9AL457610, Nov 2023 and Feb 2024). DPS sends a functional $1A B0 on 0x101
/// (extended address FE) and builds its "Base Mapping Matrix" from the replies: each
/// module answers on its own response ID with its GM diagnostic address. That is the
/// list below, bus included.
///
///   HS-CAN 500k : ECM $11 7E0/7E8, TCM $18 7E2/7EA, EBCM $28 243/643, BCM $40 241/641
///   SW-CAN 33.3k: BCM $40 241/641, SDM $58 247/647, IPC $60 24C/64C, display $61 246/646,
///                 radio $80 244/644, HVAC $99 251/651, RFA $B0 258/658, TDM $C0 242/642
///
/// Earlier versions listed "EPS" on 0x242 (HS) and "SAS" on 0x24A. Neither exists on this
/// car: 0x242 is the theft deterrent module on single-wire CAN, and DPS's own requests to
/// 0x24A (a different GM platform's mapping it tried) all timed out.
/// </summary>
public static class VehicleModuleMap
{
    public static IReadOnlyList<VehicleModule> All { get; } = new[]
    {
        // ---- High-speed CAN (pins 6/14) ----
        new VehicleModule("Engine Control Module (E38 ECM)", 0x7E0, 0x7E8, ObdProtocol.HSCAN)
            { ShortName = "ECM", DiagAddress = 0x11, Description = "Engine: fuel, spark, throttle and AFM. GM address $11, security algorithm $92." },
        new VehicleModule("Transmission Control Module (T43 TCM)", 0x7E2, 0x7EA, ObdProtocol.HSCAN)
            { ShortName = "TCM", DiagAddress = 0x18, Description = "Controls the 6L80 automatic (T43). GM address $18." },
        new VehicleModule("Electronic Brake Control (EBCM / ABS)", 0x243, 0x643, ObdProtocol.HSCAN)
            { ShortName = "EBCM", DiagAddress = 0x28, Description = "ABS, traction and stability control; automated brake bleed. GM address $28. Security algorithm unknown: $A4 and $A5 keys are both wrong on this car (2 Nov 2026), so GT Scan does not unlock it." },
        new VehicleModule("Body Control Module (BCM)", 0x241, 0x641, ObdProtocol.HSCAN)
            { ShortName = "BCM", DiagAddress = 0x40, Description = "Gateway on both buses: lights, locks, security and immobiliser. GM address $40, security algorithm $7C." },

        // ---- Single-wire CAN / GMLAN (pin 1) ----
        new VehicleModule("Sensing Diagnostic Module (SDM / Airbag)", 0x247, 0x647, ObdProtocol.GMLAN)
            { ShortName = "SDM", DiagAddress = 0x58, Description = "Airbags and restraints (Bosch). GM address $58." },
        new VehicleModule("Instrument Panel Cluster (IPC)", 0x24C, 0x64C, ObdProtocol.GMLAN)
            { ShortName = "IPC", DiagAddress = 0x60, Description = "Dash cluster and gauges. GM address $60." },
        new VehicleModule("Centre Stack Display", 0x246, 0x646, ObdProtocol.GMLAN)
            { ShortName = "Display", DiagAddress = 0x61, Description = "Centre stack information display (Bosch). GM address $61. No security access." },
        new VehicleModule("Radio / Silverbox Head Unit", 0x244, 0x644, ObdProtocol.GMLAN)
            { ShortName = "Radio", DiagAddress = 0x80, Description = "Head unit / Silverbox (Bosch). GM address $80, security algorithm $B7." },
        new VehicleModule("Electronic Climate Control (HVAC)", 0x251, 0x651, ObdProtocol.GMLAN)
            { ShortName = "ECC", DiagAddress = 0x99, Description = "Climate control (Air International). GM address $99. No security access." },
        new VehicleModule("Remote Function Actuator (RFA)", 0x258, 0x658, ObdProtocol.GMLAN)
            { ShortName = "RFA", DiagAddress = 0xB0, Description = "Keyless entry receiver (Omron). GM address $B0. No security access." },
        new VehicleModule("Theft Deterrent Module (TDM)", 0x242, 0x642, ObdProtocol.GMLAN)
            { ShortName = "TDM", DiagAddress = 0xC0, Description = "Immobiliser / theft deterrent (Bosch). GM address $C0, security algorithm $71." },
    };

    public static VehicleModule? FindByRequestId(uint requestId) =>
        All.FirstOrDefault(m => m.RequestId == requestId);

    public static VehicleModule? FindByResponseId(uint responseId) =>
        All.FirstOrDefault(m => m.ResponseId == responseId);

    public static string BusLabel(ObdProtocol bus) => bus == ObdProtocol.GMLAN ? "SWCAN 33.3k" : "HS-CAN 500k";
}
