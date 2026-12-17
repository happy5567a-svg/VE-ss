using System;
using System.Text;
using System.Threading.Tasks;
using GTScan.Services;
using GTScan.Helpers;

namespace GTScan.Core.Diagnostics;

public enum GmlanOperatingState
{
    Unknown,
    NormalOperatingState,
    ReprogrammingState,
    BootloaderRecovery
}

public sealed class GmlanModuleIdentity
{
    public uint ModuleId { get; set; }
    public string Vin { get; set; } = "--";
    public string HardwarePartNumber { get; set; } = "--";
    public string SoftwarePartNumber { get; set; } = "--";
    public string CalibrationPartNumber { get; set; } = "--";
    public string BroadcastCode { get; set; } = "--";
    public string SystemSupplierIdentifier { get; set; } = "--";
    public GmlanOperatingState OperatingState { get; set; } = GmlanOperatingState.Unknown;
    public bool IsFlashSafe => OperatingState == GmlanOperatingState.NormalOperatingState;
}

public class GmlanIdentityService
{
    private const byte Mode1A_Request = 0x1A;
    private const byte Did_HardwarePartNumber = 0x80;
    private const byte Did_OperatingState = 0x81;
    private const byte Did_CalibrationPartNumber = 0x82;
    private const byte Did_SoftwarePartNumber = 0x84;
    private const byte Did_BroadcastCode = 0x87;
    private const byte Did_Vin = 0x90;

    // GM DPS Extended DIDs verified on Holden VE
    private const byte Did_SupplierId = 0x92;
    private const byte Did_BaseModelNumber = 0xCC;
    private const byte Did_EndModelNumber = 0xCB;
    private const byte Did_SoftwareModuleC1 = 0xC1;
    private const byte Did_BroadcastCodeB5 = 0xB5;

    public async Task<GmlanModuleIdentity> QueryModuleIdentityAsync(
        IScantoolService scantool, 
        uint txId, 
        uint rxId)
    {
        var identity = new GmlanModuleIdentity { ModuleId = txId };

        // 1. Query Operating / Flash State (Brick Prevention)
        byte[]? stateRaw = await QueryDidAsync(scantool, txId, rxId, Did_OperatingState);
        if (stateRaw != null && stateRaw.Length >= 1)
        {
            identity.OperatingState = stateRaw[0] switch
            {
                0x01 => GmlanOperatingState.NormalOperatingState,
                0x02 => GmlanOperatingState.ReprogrammingState,
                0x03 => GmlanOperatingState.BootloaderRecovery,
                _ => GmlanOperatingState.Unknown
            };
        }

        // 2. Query VIN (DID 0x90 - 17 ASCII characters)
        byte[]? vinRaw = await QueryDidAsync(scantool, txId, rxId, Did_Vin);
        if (vinRaw != null && vinRaw.Length >= 17)
        {
            identity.Vin = Encoding.ASCII.GetString(vinRaw, 0, 17).Trim('\0', ' ');
        }

        // 3. Query Hardware Part Number (DID 0x80 - 4 bytes, fallback to DID 0xCC / 0xCB Base/End Model P/N)
        byte[]? hwRaw = await QueryDidAsync(scantool, txId, rxId, Did_HardwarePartNumber);
        if (hwRaw != null && hwRaw.Length >= 4)
        {
            identity.HardwarePartNumber = BitConverter.ToString(hwRaw).Replace("-", "");
        }
        else
        {
            byte[]? basePnRaw = await QueryDidAsync(scantool, txId, rxId, Did_BaseModelNumber);
            if (basePnRaw != null && basePnRaw.Length >= 4)
            {
                string ascii = Encoding.ASCII.GetString(basePnRaw).Trim('\0', ' ');
                identity.HardwarePartNumber = ascii.Length >= 4 ? ascii : BitConverter.ToString(basePnRaw).Replace("-", "");
            }
        }

        // 4. Query Software Part Number (DID 0x84 - 4 bytes, fallback to DID 0xC1 Software Module 1)
        byte[]? swRaw = await QueryDidAsync(scantool, txId, rxId, Did_SoftwarePartNumber);
        if (swRaw != null && swRaw.Length >= 4)
        {
            identity.SoftwarePartNumber = BitConverter.ToString(swRaw).Replace("-", "");
        }
        else
        {
            byte[]? modC1 = await QueryDidAsync(scantool, txId, rxId, Did_SoftwareModuleC1);
            if (modC1 != null && modC1.Length >= 4)
            {
                string ascii = Encoding.ASCII.GetString(modC1).Trim('\0', ' ');
                identity.SoftwarePartNumber = ascii.Length >= 4 ? ascii : BitConverter.ToString(modC1).Replace("-", "");
            }
        }

        // 5. Query Calibration Part Number (DID 0x82 - 4 bytes)
        byte[]? calRaw = await QueryDidAsync(scantool, txId, rxId, Did_CalibrationPartNumber);
        if (calRaw != null && calRaw.Length >= 4)
        {
            identity.CalibrationPartNumber = BitConverter.ToString(calRaw).Replace("-", "");
        }

        // 6. Query Broadcast Code (DID 0x87 - 4 ASCII characters, fallback to DID 0xB5)
        byte[]? bcRaw = await QueryDidAsync(scantool, txId, rxId, Did_BroadcastCode);
        if (bcRaw != null && bcRaw.Length >= 4)
        {
            identity.BroadcastCode = Encoding.ASCII.GetString(bcRaw, 0, 4).Trim('\0', ' ');
        }
        else
        {
            byte[]? bcB5 = await QueryDidAsync(scantool, txId, rxId, Did_BroadcastCodeB5);
            if (bcB5 != null && bcB5.Length >= 2)
            {
                identity.BroadcastCode = Encoding.ASCII.GetString(bcB5).Trim('\0', ' ');
            }
        }

        // 7. Query System Supplier Identifier (DID 0x92 - e.g. "BOSCH0400", "OMRON0400")
        byte[]? suppRaw = await QueryDidAsync(scantool, txId, rxId, Did_SupplierId);
        if (suppRaw != null && suppRaw.Length >= 4)
        {
            identity.SystemSupplierIdentifier = Encoding.ASCII.GetString(suppRaw).Trim('\0', ' ');
        }

        return identity;
    }

    private async Task<byte[]?> QueryDidAsync(
        IScantoolService scantool, 
        uint txId, 
        uint rxId, 
        byte did)
    {
        byte[] payload = new byte[] { Mode1A_Request, did };
        var result = await scantool.SendRawFrameAsync(txId, payload, rxId, 1500);

        if (!result.Item1 || string.IsNullOrWhiteSpace(result.Item2))
            return null;

        byte[] rawBytes = ParseHex(result.Item2);

        // Positive Response check: 0x5A [DID] [Data...]
        if (rawBytes.Length >= 2 && rawBytes[0] == 0x5A && rawBytes[1] == did)
        {
            byte[] data = new byte[rawBytes.Length - 2];
            Array.Copy(rawBytes, 2, data, 0, data.Length);
            return data;
        }

        for (int i = 0; i <= rawBytes.Length - 2; i++)
        {
            if (rawBytes[i] == 0x5A && rawBytes[i + 1] == did)
            {
                byte[] data = new byte[rawBytes.Length - i - 2];
                Array.Copy(rawBytes, i + 2, data, 0, data.Length);
                return data;
            }
        }

        return null;
    }

    private static byte[] ParseHex(string hex) => Hex.ParseLoose(hex);
}
