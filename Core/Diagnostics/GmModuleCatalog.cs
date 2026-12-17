using GTScan.Models;

namespace GTScan.Core.Diagnostics;

/// <summary>
/// Which bus the GM ECU-ID list expects a module on. "Either" is the document's
/// "DPS Diagnostic Pin Not Known. Try both" group, probed on both buses.
/// </summary>
public enum CatalogBus
{
    Hs,     // High-Speed CAN-BUS, DPS pin 6-14 (500k)
    Sw,     // Low-Speed / Single-Wire GMLAN, DPS pin 1 (33.3k)
    Either, // Unknown bus — try both
}

/// <summary>
/// One row of the GM ECU Identification list: the diagnostic ECU-ID byte, the request
/// and response CAN IDs, the UUDT report ID and a description. The live scan pings the
/// request/response pairs and names whatever answers from this table.
/// </summary>
public sealed record GmModule(
    string ShortName,
    byte EcuId,
    uint RequestId,
    uint ResponseId,
    uint UudtId,
    CatalogBus Bus,
    string Description);

/// <summary>
/// The full GM module ID list (ECM..FireWall2) transcribed from the "GM ECU
/// Identification and ID List" reference. This replaces the ten hard-coded Holden VE
/// addresses as the lookup the live scan matches against: the scan pings every distinct
/// request/response pair here and names each responder from this table, so a module that
/// isn't one of the ten known suites (or a newly fitted one) still shows up named.
///
/// Many modules share a request/response pair across the GM range (for example five use
/// 252/652). On one car only a handful are actually fitted, so a responder is usually
/// unambiguous; where a CAN ID is shared, <see cref="NamesFor"/> lists every candidate.
/// </summary>
public static class GmModuleCatalog
{
    public static IReadOnlyList<GmModule> All { get; } = new[]
    {
        // --- High-Speed CAN-BUS. DPS pin 6-14 (500k) ---
        new GmModule("ECM",   0x11, 0x7E0, 0x7E8, 0x5E8, CatalogBus.Hs, "Engine Control Module"),
        new GmModule("HMI",   0x8F, 0x252, 0x652, 0x000, CatalogBus.Hs, "Human Machine Interface"),
        new GmModule("TCM",   0x18, 0x7E2, 0x7EA, 0x5EA, CatalogBus.Hs, "Transmission Control Module (MTA/MTIO)"),
        new GmModule("EPB",   0x2B, 0x254, 0x654, 0x554, CatalogBus.Hs, "Electronic Park Brake"),
        new GmModule("EBCM",  0x28, 0x243, 0x643, 0x543, CatalogBus.Hs, "Electronic Brake Control Module"),
        new GmModule("AFL/AHL",0x72, 0x249, 0x649, 0x549, CatalogBus.Hs, "Adaptive Forward Lighting / Auto Headlamp Leveling"),
        new GmModule("EPS/VES",0x31, 0x242, 0x642, 0x542, CatalogBus.Hs, "Electronic Power Steering / Vehicle Effort Steering"),
        new GmModule("BCM",   0x40, 0x241, 0x641, 0x541, CatalogBus.Hs, "Body Control Module (also on SW-CAN)"),

        // --- Low-Speed CAN-BUS. DPS pin 1 (GMLAN 33.3k) ---
        new GmModule("IPC",   0x60, 0x24C, 0x64C, 0x54C, CatalogBus.Sw, "Instrument Panel Cluster"),
        new GmModule("Radio Controls",0x66, 0x246, 0x646, 0x546, CatalogBus.Sw, "A22 Radio Controls, Info Faceplate"),
        new GmModule("PEPS/PBSM",0xAF, 0x242, 0x642, 0x542, CatalogBus.Sw, "Passive Entry Passive Start / Push-Button Start Module"),
        new GmModule("Radio", 0x80, 0x244, 0x644, 0x544, CatalogBus.Sw, "Radio Head (Silverbox)"),
        new GmModule("SDM",   0x58, 0x247, 0x647, 0x547, CatalogBus.Sw, "Sensing Diagnostic Module (Airbag)"),
        new GmModule("HVAC",  0x68, 0x248, 0x648, 0x000, CatalogBus.Sw, "A26 HVAC Controls"),
        new GmModule("PTM",   0xA4, 0x24F, 0x64F, 0x54F, CatalogBus.Sw, "K39 Power Tailgate Module"),
        new GmModule("ECC",   0x99, 0x251, 0x651, 0x551, CatalogBus.Sw, "Electronic Climate Control"),
        new GmModule("CGM",   0x8D, 0x252, 0x652, 0x000, CatalogBus.Sw, "Gateway / Central module"),
        new GmModule("TIM",   0x75, 0x253, 0x653, 0x553, CatalogBus.Sw, "K101 Trailer Interface Module"),
        new GmModule("APA/UPA",0xBB, 0x259, 0x659, 0x559, CatalogBus.Sw, "K182 Advanced Parking Aid / Parking Assist"),
        new GmModule("ESCL",  0xC2, 0x25C, 0x65C, 0x55C, CatalogBus.Sw, "K60 Steering Column Lock Control Module"),
        new GmModule("MSM",   0xA8, 0x25D, 0x65D, 0x55D, CatalogBus.Sw, "Memory Seat Module (front seat heat/vent/cool/memory)"),
        new GmModule("HBSM",  0x73, 0x25F, 0x65F, 0x55F, CatalogBus.Sw, "K82 High Beam Select Module"),
        new GmModule("SAS",   0x34, 0x24A, 0x64A, 0x54A, CatalogBus.Sw, "Steering Angle Sensor"),
        new GmModule("SAM",   0x9B, 0x25A, 0x65A, 0x55A, CatalogBus.Sw, "Situation Awareness Module, Obstacle Avoidance"),

        // --- Others. DPS pin not known. Try both pin 1 and pin 6-14 ---
        new GmModule("FSCM",  0x13, 0x7E3, 0x7EB, 0x5EB, CatalogBus.Either, "Fuel Sensor Control Module"),
        new GmModule("FPPM",  0x15, 0x7E3, 0x7EB, 0x5EB, CatalogBus.Either, "Fuel Pump Power Module"),
        new GmModule("BCP/HCP_T",0x17, 0x7E1, 0x7E9, 0x5E9, CatalogBus.Either, "Hybrid Control Processor (BAS Power Inverter BPIM)"),
        new GmModule("PTO",   0x19, 0x247, 0x647, 0x547, CatalogBus.Either, "Power Takeoff System"),
        new GmModule("RDCM",  0x1A, 0x24F, 0x64F, 0x54F, CatalogBus.Either, "Rear Drive Control Module"),
        new GmModule("TCCM",  0x1A, 0x7E4, 0x7EC, 0x5EC, CatalogBus.Either, "Transfer Case Control Module"),
        new GmModule("ETRS",  0x1B, 0x252, 0x652, 0x552, CatalogBus.Either, "Electronic Transmission Range Select"),
        new GmModule("TRCM",  0x1C, 0x255, 0x655, 0x555, CatalogBus.Either, "Transfer Case / traction module"),
        new GmModule("MCPA",  0x1D, 0x257, 0x657, 0x557, CatalogBus.Either, "Motor Control Processor A"),
        new GmModule("MCPB",  0x1E, 0x258, 0x658, 0x558, CatalogBus.Either, "Motor Control Processor B"),
        new GmModule("SCM",   0x20, 0x250, 0x650, 0x550, CatalogBus.Either, "Supervisory Control Module"),
        new GmModule("ACC",   0x21, 0x24B, 0x64B, 0x54B, CatalogBus.Either, "Adaptive Cruise Control"),
        new GmModule("LRR",   0x21, 0x25B, 0x65B, 0x55B, CatalogBus.Either, "Long Range Radar"),
        new GmModule("ICCM",  0x22, 0x7E3, 0x7EB, 0x5EB, CatalogBus.Either, "Instrument/Chassis control module"),
        new GmModule("IMU",   0x2C, 0x244, 0x644, 0x544, CatalogBus.Either, "Inertial Measurement Unit"),
        new GmModule("ITBC",  0x2D, 0x244, 0x644, 0x544, CatalogBus.Either, "Integrated Trailer Brake Control"),
        new GmModule("VBM",   0x2E, 0x259, 0x659, 0x559, CatalogBus.Either, "Virtual Bumper Module"),
        new GmModule("RWS",   0x32, 0x246, 0x646, 0x546, CatalogBus.Either, "Rear Wheel Steer Module"),
        new GmModule("AFS",   0x33, 0x255, 0x655, 0x555, CatalogBus.Either, "Active Front Steering"),
        new GmModule("PAS",   0x35, 0x256, 0x656, 0x556, CatalogBus.Either, "Pinion Angle Sensor"),
        new GmModule("ELSD",  0x36, 0x251, 0x651, 0x551, CatalogBus.Either, "Electronic Limited Slip Differential"),
        new GmModule("SADS",  0x38, 0x24E, 0x64E, 0x54E, CatalogBus.Either, "Semi Active Damping System"),
        new GmModule("ALC",   0x3A, 0x245, 0x645, 0x545, CatalogBus.Either, "Automatic Level Control"),
        new GmModule("ARC",   0x3C, 0x253, 0x653, 0x553, CatalogBus.Either, "Active Roll Control"),
        new GmModule("CGM",   0x45, 0x252, 0x652, 0x552, CatalogBus.Either, "Gateway Module"),
        new GmModule("AOS",   0x59, 0x245, 0x645, 0x545, CatalogBus.Either, "Automatic Occupant Sensing Module"),
        new GmModule("PVOS",  0x5B, 0x257, 0x657, 0x557, CatalogBus.Either, "Parked Vehicle Occupant Sensing"),
        new GmModule("SBCAR", 0x5B, 0x25F, 0x65F, 0x55F, CatalogBus.Either, "Seat belt / occupant restraint"),
        new GmModule("MSB",   0x5C, 0x24C, 0x64C, 0x54C, CatalogBus.Either, "Motorized Seat Belt"),
        new GmModule("GID/TID",0x61, 0x246, 0x646, 0x546, CatalogBus.Either, "Graphics / Text Information Display"),
        new GmModule("HUD",   0x62, 0x259, 0x659, 0x550, CatalogBus.Either, "Head-up Display"),
        new GmModule("AuxIPC",0x67, 0x243, 0x643, 0x543, CatalogBus.Either, "Auxiliary Instrument Panel Cluster"),
        new GmModule("IPB",   0x6C, 0x24B, 0x64B, 0x54B, CatalogBus.Either, "Image Processing Bundle"),
        new GmModule("CHM",   0x6F, 0x244, 0x644, 0x544, CatalogBus.Either, "Chime Module"),
        new GmModule("Gateway",0x45, 0x25F, 0x65F, 0x55F, CatalogBus.Either, "Gateway Module (CGM)"),
        new GmModule("AFL",   0x74, 0x249, 0x649, 0x549, CatalogBus.Either, "Adaptive Forward Lighting"),
        new GmModule("AMP",   0x81, 0x254, 0x654, 0x554, CatalogBus.Either, "Audio Amplifier"),
        new GmModule("RSA/RSE",0x85, 0x256, 0x656, 0x556, CatalogBus.Either, "Rear Seat Audio / Entertainment"),
        new GmModule("DVB-T", 0x87, 0x252, 0x652, 0x552, CatalogBus.Either, "Digital / Video Broadcasting TV"),
        new GmModule("DAB",   0x88, 0x253, 0x653, 0x553, CatalogBus.Either, "Digital Audio Broadcast"),
        new GmModule("PDIM",  0x8E, 0x248, 0x648, 0x548, CatalogBus.Either, "Preferred Device Interface Module"),
        new GmModule("OTIM",  0x96, 0x249, 0x649, 0x549, CatalogBus.Either, "OnStar TTY Interface Module"),
        new GmModule("T-Box/ICM",0x97, 0x24D, 0x64D, 0x54D, CatalogBus.Either, "Telematics (TCICM/FCP/UHP)"),
        new GmModule("AHS/PHS",0x98, 0x25E, 0x65E, 0x55E, CatalogBus.Either, "Auxiliary / Parking Heater System"),
        new GmModule("HVSM-F",0xA9, 0x25D, 0x65D, 0x55D, CatalogBus.Either, "Heated / Vented Seat Module, Front"),
        new GmModule("HVSM-R",0xAA, 0x258, 0x658, 0x558, CatalogBus.Either, "Heated / Vented Seat Module, Rear"),
        new GmModule("PSD-L", 0xAB, 0x24A, 0x64A, 0x54A, CatalogBus.Either, "Power Sliding Door, Left"),
        new GmModule("PSD-R", 0xAC, 0x24E, 0x64E, 0x54E, CatalogBus.Either, "Power Sliding Door, Right"),
        new GmModule("STC",   0xAD, 0x24F, 0x64F, 0x54F, CatalogBus.Either, "Soft Top Control Module"),
        new GmModule("Firewall#2",0xAE, 0x240, 0x640, 0x540, CatalogBus.Either, "Firewall gateway"),
        new GmModule("SBCAL", 0x9B, 0x25A, 0x65A, 0x55A, CatalogBus.Either, "Seat belt calibration"),
        new GmModule("FCM",   0xBC, 0x24B, 0x64B, 0x54B, CatalogBus.Either, "Front Camera Module"),
        new GmModule("LDW",   0xBC, 0x24B, 0x64B, 0x54B, CatalogBus.Either, "Lane Departure Warning"),
        new GmModule("FCM",   0xBC, 0x255, 0x655, 0x555, CatalogBus.Either, "Front Camera Module"),
        new GmModule("BSM",   0xCB, 0x7E4, 0x7EC, 0x5EC, CatalogBus.Either, "Blind Spot Module"),
        new GmModule("VICM",  0xCB, 0x7E4, 0x7EC, 0x5EC, CatalogBus.Either, "Vehicle Intelligence / comms module"),
        new GmModule("DCDC",  0xCC, 0x244, 0x644, 0x544, CatalogBus.Either, "DC-DC converter"),
        new GmModule("VITM",  0xCD, 0x256, 0x656, 0x556, CatalogBus.Either, "Voltage, Current, Temperature Module"),
        new GmModule("VITM",  0xCD, 0x7E7, 0x7EF, 0x5EF, CatalogBus.Either, "Voltage, Current, Temperature Module"),
        new GmModule("MCP",   0xCE, 0x257, 0x657, 0x557, CatalogBus.Either, "Motor Control Processor (BAS Power Inverter)"),
        new GmModule("FireWall2",0xE2, 0x25A, 0x65A, 0x55A, CatalogBus.Either, "Firewall gateway 2"),
    };

    /// <summary>
    /// One thing the scan pings: a distinct request/response pair, with the bus the
    /// document expects it on (Either = try both).
    /// </summary>
    public sealed record ProbeTarget(uint RequestId, uint ResponseId, CatalogBus Bus);

    /// <summary>
    /// The distinct request/response pairs to ping, deduplicated across the whole
    /// catalog. A pair that appears on a fixed bus keeps it; one that only ever appears
    /// in the "try both" group is Either.
    /// </summary>
    public static IReadOnlyList<ProbeTarget> ProbeTargets { get; } = BuildProbeTargets();

    private static IReadOnlyList<ProbeTarget> BuildProbeTargets()
    {
        var byPair = new Dictionary<(uint, uint), CatalogBus>();
        foreach (var m in All)
        {
            var key = (m.RequestId, m.ResponseId);
            if (!byPair.TryGetValue(key, out var bus))
                byPair[key] = m.Bus;
            else if (bus != m.Bus)
                byPair[key] = CatalogBus.Either; // listed on different buses → try both
        }
        return byPair.Select(kv => new ProbeTarget(kv.Key.Item1, kv.Key.Item2, kv.Value)).ToList();
    }

    /// <summary>
    /// Every module name the given response ID could be. Usually one; where the CAN ID
    /// is shared, all candidates (so the scan can show "Radio / DCDC / CHM").
    /// </summary>
    public static IReadOnlyList<string> NamesFor(uint responseId) =>
        All.Where(m => m.ResponseId == responseId)
           .Select(m => m.ShortName)
           .Distinct()
           .ToList();

    /// <summary>A readable label for a responder: its name(s) and ECU-ID candidates.</summary>
    public static string DescribeResponder(uint responseId)
    {
        // The VE's own modules are confirmed from DPS logs, so their name wins over the
        // general GM list, which has several candidates for IDs like 0x642 and 0x646.
        if (VehicleModuleMap.FindByResponseId(responseId) is { } ve) return ve.ShortName;
        var names = NamesFor(responseId);
        if (names.Count == 0) return $"Unknown (0x{responseId:X3})";
        if (names.Count == 1) return names[0];
        return string.Join(" / ", names.Take(4)) + (names.Count > 4 ? " …" : "");
    }

    /// <summary>
    /// The diagnostic address byte in a positive $1A B0 reply (5A B0 xx). Null when this
    /// payload is not that reply. Nothing else in the frame is interpreted.
    /// </summary>
    public static byte? DiagAddressFromB0(ReadOnlySpan<byte> payload)
    {
        for (int i = 0; i + 2 < payload.Length; i++)
            if (payload[i] == 0x5A && payload[i + 1] == 0xB0) return payload[i + 2];
        return null;
    }

    /// <summary>
    /// Name for a GM diagnostic address ($1A B0). The VE list wins. A CAN ID that is not in
    /// either list stays unknown — the address is reported, not a guessed module name.
    /// </summary>
    public static string DescribeByDiagAddress(byte ecuId)
    {
        if (VehicleModuleMap.All.FirstOrDefault(m => m.DiagAddress == ecuId) is { } ve) return ve.ShortName;
        var names = All.Where(m => m.EcuId == ecuId).Select(m => m.ShortName).Distinct().ToList();
        if (names.Count == 0) return $"Unknown ${ecuId:X2}";
        if (names.Count == 1) return names[0];
        return string.Join(" / ", names.Take(4)) + (names.Count > 4 ? " …" : "");
    }
}
