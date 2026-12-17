namespace GTScan.Core.Diagnostics;

/// <summary>Reference sheet for one VE module: what it does, what it talks to, what usually goes wrong.</summary>
public sealed record ModuleInfo(
    string ShortName,
    string Role,
    IReadOnlyList<string> Controls,
    IReadOnlyList<string> Inputs,
    IReadOnlyList<string> CommonFaults,
    IReadOnlyList<string> GtScanCan,
    IReadOnlyList<string> Notes);

/// <summary>A glossary entry shown on the Definitions tab.</summary>
public sealed record Definition(string Term, string Meaning);

/// <summary>
/// Plain-language reference for the VE modules the app addresses, plus a diagnostics
/// glossary. General GM/VE service knowledge, written to help read the app's screens —
/// always confirm a repair against the factory service information for the exact car.
/// </summary>
public static class ModuleKnowledge
{
    private static readonly Dictionary<string, ModuleInfo> Info = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ECM"] = new("ECM",
            "Delco E38 engine computer. Runs fuel, spark and the electronic throttle, and decides how hard the alternator charges.",
            new[] { "Fuel injectors and fuel trims", "Ignition coils and spark timing", "Electronic throttle body (no throttle cable)", "Cooling fans", "Alternator output (regulated voltage control)", "EVAP purge, AFM on L76 engines" },
            new[] { "Crank and cam position", "MAF, MAP and intake air temp", "Coolant temp", "Oxygen sensors, both banks", "Knock sensors", "Accelerator pedal and throttle position (two of each, cross-checked)" },
            new[] { "P0171 / P0174 lean both banks: vacuum leak or MAF", "P0300–P0308 misfire: coils, plugs or injectors", "P0128 coolant below thermostat temperature", "P0420 / P0430 catalyst efficiency", "P2135 / P2138 throttle or pedal sensor disagreement", "P0562 system voltage low (charging fault or flat battery)" },
            new[] { "Identity, DTCs and freeze frames", "Live data and the high-speed DPID dashboard", "Engine functions and routines on its control page", "Security unlock with the confirmed algorithm on file" },
            new[] { "When the ECM can't see the alternator's signal, it sets a charging code and the battery light may come on.", "Fuel trims beyond about ±10% at idle are worth chasing." }),

        ["TCM"] = new("TCM",
            "T43 controller for the 6L80 six-speed automatic. It sits inside the transmission on the valve body.",
            new[] { "Shift solenoids and line pressure", "Torque converter clutch", "Shift adapts (learned shift quality)" },
            new[] { "Input and output speed sensors", "Transmission fluid temperature", "Range (PRNDL) position", "Engine torque and throttle from the ECM over CAN" },
            new[] { "Harsh or flared shifts: fluid level, adapts, then solenoids", "P0711 / P0712 fluid temperature sensor", "Speed sensor codes (P0717, P0722)", "U0100 lost comms with the ECM, usually wiring or low voltage" },
            new[] { "Identity and DTCs", "Live data such as fluid temp and gear", "TCM functions on its control page" },
            new[] { "Low battery voltage causes odd shifting and spurious U-codes, so fix charging first." }),

        ["EBCM"] = new("EBCM",
            "Electronic brake control: ABS, traction control and stability control.",
            new[] { "ABS hydraulic modulator and pump", "Traction and stability intervention", "Automated brake bleed routine" },
            new[] { "Four wheel speed sensors", "Steering angle (from the SAS)", "Yaw rate and lateral acceleration", "Brake switch and pressure" },
            new[] { "Wheel speed sensor codes: sensor, wiring or tone ring", "Stability disabled after an alignment until steering angle is recalibrated", "Faults logged when battery voltage dips while cranking" },
            new[] { "Identity and DTCs", "Brake bleed and service routines (unlock uses the confirmed algorithm)" },
            new[] { "Run a brake bleed routine only with the car on level ground, the engine off and a helper on the pedal if the procedure asks." }),

        ["EPS"] = new("EPS",
            "Electric power steering controller. Not fitted on this car: the VE SS uses hydraulic steering, so this address shouldn't answer.",
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
            new[] { "Shows as offline. That is expected." },
            Array.Empty<string>()),

        ["BCM"] = new("BCM",
            "Body computer and network gateway. It joins the high-speed CAN to the single-wire body bus and decides when the car's modules go to sleep.",
            new[] { "Exterior and interior lighting", "Central locking and alarm", "Immobiliser together with the ECM", "Power moding (tells every module off / acc / run / crank)", "Battery saver and retained accessory power" },
            new[] { "Ignition switch and key transponder", "Door, bonnet and boot switches", "Light and wiper stalks", "Remote key receiver" },
            new[] { "Battery drain when it doesn't let the network sleep: a door or boot switch stuck 'open', or an accessory waking the bus", "Lamp circuit B-codes", "Immobiliser link lost after a module is replaced", "U-codes for lost comms with modules on the body bus" },
            new[] { "Identity and DTCs on both buses", "BCM functions, and the security unlock with the confirmed algorithm", "Bus sleep watch in the charging test" },
            new[] { "If the car goes flat overnight, check here first: a switch the BCM thinks is open keeps everything awake." }),

        ["IPC"] = new("IPC",
            "Instrument cluster: gauges, warning lamps, chimes and driver messages.",
            new[] { "Speedo, tacho, fuel and temp gauges", "Warning lamps and chimes", "Trip computer messages" },
            new[] { "Almost everything arrives over CAN from the ECM, TCM, BCM and EBCM" },
            new[] { "Gauges dropping to zero while driving: lost comms or low voltage", "U-codes when another module stops talking" },
            new[] { "Identity and DTCs" },
            new[] { "Most warning lamps are commanded by another module. Read that module's codes, not just the cluster's." }),

        ["ECC"] = new("ECC",
            "Climate control: temperature, air direction, recirculation and blower.",
            new[] { "Blend, mode and recirculation door actuators", "Blower speed", "A/C request to the ECM" },
            new[] { "Cabin and ambient temperature", "Sun load", "A/C pressure (via the ECM)" },
            new[] { "Clicking behind the dash: an actuator skipping teeth", "Wrong vent or temperature: actuator needs recalibrating" },
            new[] { "Identity and DTCs", "HVAC functions on its control page" },
            new[] { "Actuators relearn their end stops after the battery is disconnected. Leave the key on for a minute afterwards." }),

        ["HVAC"] = new("HVAC",
            "Climate control panel and controller.",
            new[] { "Door actuators and blower" }, new[] { "Cabin temperature and panel buttons" },
            new[] { "Actuator faults and calibration" }, new[] { "Identity and DTCs" }, Array.Empty<string>()),

        ["SDM"] = new("SDM",
            "Airbag and restraint controller. It also records crash data.",
            new[] { "Front and side airbags", "Seat belt pretensioners", "Airbag warning lamp" },
            new[] { "Crash sensors", "Seat belt buckle switches", "Passenger presence (where fitted)" },
            new[] { "Airbag lamp on: open or high-resistance deployment loop (seat or column connectors)", "Low battery voltage sets history codes" },
            new[] { "Identity and DTCs (read only)" },
            new[] { "Never measure airbag circuits with a multimeter. Disconnect the battery and wait before working near airbag connectors." }),

        ["Radio"] = new("Radio",
            "Silverbox audio unit: tuner, amplifier and audio source switching.",
            new[] { "Audio amplifier and speakers", "Tuner", "Audio for chimes, if fitted" },
            new[] { "Faceplate and steering wheel controls", "Vehicle speed for volume compensation" },
            new[] { "No sound or a frozen display: power, ground or lost comms", "An aftermarket head unit wired to constant power can drain the battery" },
            new[] { "Identity and DTCs" },
            Array.Empty<string>()),

        ["SAS"] = new("SAS",
            "Steering angle sensor. It tells the stability control which way the driver is steering.",
            new[] { "Steering angle and rate over CAN" },
            new[] { "Steering column position" },
            new[] { "Stability light after an alignment or steering work: the angle needs recalibrating" },
            new[] { "Identity and DTCs" },
            new[] { "Calibrate it with the wheels dead straight." }),
    };

    public static ModuleInfo? For(string shortName) =>
        Info.TryGetValue(shortName, out var i) ? i : null;

    /// <summary>DIDs this car's modules are confirmed to answer (see GmIdentityReader).</summary>
    public static readonly IReadOnlyDictionary<byte, string> KnownDids = new Dictionary<byte, string>
    {
        [0x90] = "VIN",
        [0x92] = "Supplier",
        [0x99] = "Programming date",
        [0xA0] = "Manufacturer enable counter",
        [0xB5] = "Broadcast code",
        [0xC1] = "Operating software part number",
        [0xCB] = "End model part number",
        [0xCC] = "Base model part number",
    };

    public static IReadOnlyList<Definition> Glossary { get; } = new[]
    {
        new Definition("HS-CAN", "High-speed CAN at 500 kbit/s, OBD pins 6 and 14. Engine, transmission, brakes and BCM."),
        new Definition("SW-CAN / GMLAN", "Single-wire CAN at 33.3 kbit/s, OBD pin 1. Body modules: cluster, airbags, climate, radio."),
        new Definition("Gateway", "The BCM sits on both buses and passes messages between them."),
        new Definition("Request / response ID", "Each module listens on one CAN ID (e.g. 241) and answers on another (e.g. 641)."),
        new Definition("USDT / UUDT", "Two GM message types. USDT is a request and reply; UUDT is a module sending data on its own, used for fast streams."),
        new Definition("ECU ID", "A one-byte number GM gives each module type (ECM 11, BCM 40 …)."),
        new Definition("DID ($1A)", "Data identifier: a numbered fact a module can report, like its VIN ($90) or software part number ($C1)."),
        new Definition("PID ($22 / Mode $01)", "A live value such as RPM or coolant temp. Mode $01 is the standard OBD set; $22 is GM's own."),
        new Definition("DPID ($2C / $AA)", "A dynamic packet: the app asks the ECM to bundle several PIDs together and stream them fast."),
        new Definition("DTC", "Diagnostic trouble code: a letter (P, B, C or U), four digits, and a failure-type byte."),
        new Definition("Failure type byte", "The two digits after the dash, e.g. B0408-00. It says how the circuit failed: short, open, out of range…"),
        new Definition("Current / history", "Current means failing now. History means it failed earlier and is stored."),
        new Definition("Freeze frame", "A snapshot of the engine data at the moment a code set."),
        new Definition("NRC", "Negative response code: why a module refused. 11 not supported · 12 sub-function not supported · 22 conditions not correct · 31 out of range · 33 security denied · 35 invalid key · 36 too many attempts · 37 wait before retrying · 78 still working."),
        new Definition("Security access ($27)", "A seed and key handshake that unlocks protected jobs. A wrong key uses up an attempt, and too many lock the module out for a while. That's why GTScan only uses confirmed algorithms."),
        new Definition("Enable counter", "A VE module that is fully programmed and secured reads 0."),
        new Definition("Tester present ($3E)", "A keep-alive message that stops a module dropping out of a diagnostic session."),
        new Definition("Power moding", "The BCM's broadcast of off / accessory / run / crank that every module follows."),
        new Definition("Bus sleep", "After locking, modules stop talking and drop to low current. If the bus never sleeps, the battery drains."),
        new Definition("Parasitic draw", "Current the car uses when off. Under about 50 mA once asleep is normal."),
        new Definition("RVC", "Regulated voltage control: the ECM varies alternator output, so 13.0–14.7 V can all be normal while driving."),
        new Definition("Segment", "One block of an ECU's flash memory (boot, OS, calibration…). SPS downloads come as segments."),
        new Definition("SPS", "GM Service Programming System, the dealer tool that downloads calibrations to modules."),
    };
}
