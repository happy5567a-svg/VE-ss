using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using GTScan.Services;
using GTScan.Helpers;

namespace GTScan.Core.Diagnostics;

public sealed class GmlanDtcRecord
{
    public string FormattedDtc { get; set; } = string.Empty; // e.g., "B0408-00"
    public string BaseCode { get; set; } = string.Empty;     // e.g., "B0408"
    public string Description { get; set; } = string.Empty;
    public byte FailureTypeByte { get; set; }               // e.g., 0x00
    public string FailureTypeDescription { get; set; } = string.Empty;
    public byte StatusMask { get; set; }
    public bool IsCurrentFault => (StatusMask & 0x01) != 0;
    public bool IsHistoryFault => (StatusMask & 0x04) != 0;
    public bool IsMilRequested => (StatusMask & 0x80) != 0;
    public string StatusSummary =>
        $"{(IsCurrentFault ? "Current " : "")}{(IsHistoryFault ? "History " : "")}{(IsMilRequested ? "[Warning Active]" : "")}".Trim();
}

public class GmlanDtcService
{
    private const byte Service_ReadDtc = 0x19;
    private const byte SubFunction_ReportByStatusMask = 0x02;
    private const byte Service_ClearDtc = 0x14;

    private static readonly Dictionary<byte, string> FtbSymptomMap = new()
    {
        { 0x00, "No Sub-type Information" },
        { 0x01, "General Electrical Failure" },
        { 0x02, "General Signal Failure" },
        { 0x04, "System Internal Failure" },
        { 0x08, "Signal Invalid / Bus Failure" },
        { 0x11, "Circuit Short to Ground" },
        { 0x12, "Circuit Short to Battery" },
        { 0x13, "Circuit Open" },
        { 0x14, "Circuit Resistance Below Threshold" },
        { 0x21, "Signal Amplitude Below Minimum" },
        { 0x22, "Signal Amplitude Above Maximum" },
        { 0x39, "Electronic Control Unit Internal Malfunction" },
        { 0x42, "Calibration Data Not Programmed" },
        { 0x48, "Supervision Software Failure" },
        { 0x51, "Component Not Programmed" },
        { 0x71, "Invalid Data Received From Node" }
    };

    private static readonly Dictionary<string, string> VeDtcDictionary = new()
    {
        // HVAC / Climate Control (Module 0x251)
        { "B0238", "Defogger / Demist Door Motor Circuit" },
        { "B0249", "Heater / Defrost Mode Door Actuator Circuit" },
        { "B0408", "Left / Driver Air Temperature Blend Door Actuator Circuit" },
        { "B0409", "Air Mix Door Out of Range (Actuator 1)" },
        { "B0418", "Right / Passenger Air Temperature Blend Door Actuator Circuit" },
        { "B0419", "Air Mix Door Out of Range (Actuator 2)" },
        { "B0423", "Air Flow Control / Mode Door Actuator Circuit" },
        { "B0428", "Air Flow Control Circuit / Recirculation Actuator" },
        { "B0433", "Recirculation Door Actuator Circuit" },
        { "B3531", "A/C Refrigerant Pressure Sensor Circuit" },

        // Body Control Module (BCM 0x241) & Security
        { "B1000", "Electronic Control Unit Internal Malfunction" },
        { "B1001", "Option Configuration Error / VIN Mismatch" },
        { "B1325", "Device Power Circuit Voltage Below Threshold" },
        { "B1370", "Ignition 1 Run / Crank Circuit Malfunction" },
        { "B1380", "Ignition Accessory Circuit Malfunction" },
        { "B1440", "Power Mode Master Circuit Malfunction" },
        { "B2530", "Front Fog Lamps Control Circuit" },
        { "B2580", "Headlamp High Beam Control Circuit" },
        { "B3055", "No Key Transponder Modulation / Key Read Failed" },
        { "B3935", "Transponder Authentication Error / Immobilizer Lock" },

        // Instrument Panel Cluster (IPC 0x24C)
        { "B0000", "Vehicle Speed Information Circuit" },
        { "B1327", "System Voltage Low" },
        { "B1328", "System Voltage High" },
        { "B1428", "Safety Belt Indicator Circuit" },

        // Electronic Brake Control (ABS / ESP 0x243)
        { "C0035", "Left Front Wheel Speed Sensor Circuit" },
        { "C0040", "Right Front Wheel Speed Sensor Circuit" },
        { "C0045", "Left Rear Wheel Speed Sensor Circuit" },
        { "C0050", "Right Rear Wheel Speed Sensor Circuit" },
        { "C0110", "Pump Motor Circuit Malfunction" },
        { "C0131", "ABS / ESP Pressure Sensor Circuit" },
        { "C0244", "Pulse Width Modulated Delivered Torque Circuit" },

        // Powertrain Core (E38 ECM 0x7E0 & T43 TCM 0x7E2)
        { "P0101", "Mass Air Flow (MAF) Sensor Performance" },
        { "P0106", "Manifold Absolute Pressure (MAP) Sensor Performance" },
        { "P0113", "Intake Air Temperature (IAT) Sensor Circuit High" },
        { "P0118", "Engine Coolant Temperature (ECT) Sensor Circuit High" },
        { "P0171", "Fuel Trim System Lean (Bank 1)" },
        { "P0174", "Fuel Trim System Lean (Bank 2)" },
        { "P0300", "Engine Random / Multiple Cylinder Misfire Detected" },
        { "P0315", "Crankshaft Position System Variation Not Learned (CASE)" },
        { "P0335", "Crankshaft Position (CKP) Sensor Circuit" },
        { "P0420", "Catalyst System Efficiency Below Threshold (Bank 1)" },
        { "P0430", "Catalyst System Efficiency Below Threshold (Bank 2)" },
        { "P0500", "Vehicle Speed Sensor (VSS) Circuit" },
        { "P0700", "Transmission Control System Malfunction (MIL Request)" },
        { "P2135", "Throttle Position (TP) Sensor 1-2 Correlation" },

        // GMLAN Network Communication (High-Speed & Single-Wire)
        { "U0073", "Control Module Communication Bus A Off" },
        { "U0100", "Lost Communication with Engine Control Module (ECM)" },
        { "U0101", "Lost Communication with Transmission Control Module (TCM)" },
        { "U0121", "Lost Communication with Electronic Brake Control Module (ABS)" },
        { "U0140", "Lost Communication with Body Control Module (BCM)" },
        { "U0155", "Lost Communication with Instrument Panel Cluster (IPC)" },
        { "U0164", "Lost Communication with HVAC Control Module" }
    };

    public async Task<List<GmlanDtcRecord>> ReadModuleDtcsAsync(
        IScantoolService scantool,
        uint txId,
        uint rxId,
        byte statusMask = 0xFF)
    {
        var dtcList = new List<GmlanDtcRecord>();
        byte[] payload = new byte[] { Service_ReadDtc, SubFunction_ReportByStatusMask, statusMask };
        var result = await scantool.SendRawFrameAsync(txId, payload, rxId, 2500);

        if (!result.Item1 || string.IsNullOrWhiteSpace(result.Item2))
            return await ReadViaGmlanAsync(scantool, txId, rxId);

        byte[] raw = ParseHex(result.Item2);

        // Find 0x59, SubFunction_ReportByStatusMask in response (accounting for possible PCI byte)
        int pciOffset = -1;
        for (int i = 0; i <= raw.Length - 3; i++)
        {
            if (raw[i] == 0x59 && raw[i + 1] == SubFunction_ReportByStatusMask)
            {
                pciOffset = i;
                break;
            }
        }

        if (pciOffset >= 0)
        {
            int index = pciOffset + 3; // skip 0x59, SubFunction, statusAvailabilityMask
            while (index + 4 <= raw.Length)
            {
                byte dtcHi = raw[index];
                byte dtcMid = raw[index + 1];
                byte ftb = raw[index + 2];
                byte status = raw[index + 3];

                string baseCode = DecodeSaeDtcCode(dtcHi, dtcMid);
                string formattedDtc = $"{baseCode}-{ftb:X2}";
                string desc = VeDtcDictionary.TryGetValue(baseCode, out var text) ? text : "Vehicle Diagnostic Trouble Code";
                string ftbDesc = FtbSymptomMap.TryGetValue(ftb, out var symptom) ? symptom : $"Symptom {ftb:X2}";

                dtcList.Add(new GmlanDtcRecord
                {
                    BaseCode = baseCode,
                    FormattedDtc = formattedDtc,
                    Description = desc,
                    FailureTypeByte = ftb,
                    FailureTypeDescription = ftbDesc,
                    StatusMask = status
                });

                index += 4;
            }
        }
        else
        {
            // Not a UDS answer (e.g. a refusal): the module may only speak GM's own $A9.
            return await ReadViaGmlanAsync(scantool, txId, rxId);
        }

        return dtcList;
    }

    private async Task<List<GmlanDtcRecord>> ReadViaGmlanAsync(IScantoolService scantool, uint txId, uint rxId)
    {
        var dtcList = new List<GmlanDtcRecord>();
        var records = await scantool.ReadGmlanDtcRecordsAsync(txId, rxId);
        if (records == null) return dtcList;

        foreach (var r in records)
        {
            string baseCode = DecodeSaeDtcCode(r[0], r[1]);
            byte ftb = r[2];
            dtcList.Add(new GmlanDtcRecord
            {
                BaseCode = baseCode,
                FormattedDtc = $"{baseCode}-{ftb:X2}",
                Description = VeDtcDictionary.TryGetValue(baseCode, out var text) ? text : "Vehicle Diagnostic Trouble Code",
                FailureTypeByte = ftb,
                FailureTypeDescription = FtbSymptomMap.TryGetValue(ftb, out var symptom) ? symptom : $"Symptom {ftb:X2}",
                StatusMask = r[3],
            });
        }
        return dtcList;
    }

    public async Task<bool> ClearModuleDtcsAsync(IScantoolService scantool, uint txId, uint rxId)
    {
        byte[] payload = new byte[] { Service_ClearDtc, 0xFF, 0xFF, 0xFF };
        var result = await scantool.SendRawFrameAsync(txId, payload, rxId, 2000);
        if (IsPositive(result, Service_ClearDtc))
            return true;

        // GM's own clear is $04 (positive reply $44), used by modules that refuse $14.
        var gm = await scantool.SendRawFrameAsync(txId, new byte[] { 0x04 }, rxId, 3000);
        return IsPositive(gm, 0x04);
    }

    // The reply text is the whole RawMsg, 4-byte CAN ID first, so it is parsed at the payload's
    // real offset. (Checking bytes 0/1 hit the ID, so every clear was reported as failed and
    // the $04 fallback was always sent as well.)
    private static bool IsPositive(Tuple<bool, string, long> result, byte requestSid)
    {
        if (!result.Item1 || string.IsNullOrWhiteSpace(result.Item2))
            return false;
        return UdsResponse.Parse(ParseHex(result.Item2), requestSid).IsPositive;
    }

    private static string DecodeSaeDtcCode(byte hi, byte mid)
    {
        char category = ((hi >> 6) & 0x03) switch
        {
            0 => 'P',
            1 => 'C',
            2 => 'B',
            3 => 'U',
            _ => 'P'
        };

        int digit1 = (hi >> 4) & 0x03;
        int digit2 = hi & 0x0F;
        int digit3 = (mid >> 4) & 0x0F;
        int digit4 = mid & 0x0F;

        return $"{category}{digit1}{digit2:X}{digit3:X}{digit4:X}";
    }

    private static byte[] ParseHex(string hex) => Hex.ParseLoose(hex);
}
