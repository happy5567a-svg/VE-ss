using GTScan.Models;
using GTScan.Services;

namespace GTScan.Core.Diagnostics;

/// <summary>Identity read-out for one GMLAN module.</summary>
public sealed class GmIdentity
{
    public string Vin { get; set; } = "--";
    public string BaseModel { get; set; } = "--";
    public string EndModel { get; set; } = "--";
    public string OperatingSoftware { get; set; } = "--";
    public string Supplier { get; set; } = "--";
    public string BroadcastCode { get; set; } = "--";
    public string ProgrammingDate { get; set; } = "--";
    public string EnableCounter { get; set; } = "--";

    /// <summary>How many fields actually came back, so the UI can say "read nothing" honestly.</summary>
    public int FieldsRead { get; set; }
}

/// <summary>
/// Reads GMLAN identity over the $1A DIDs the VE modules actually answer, confirmed against
/// this car's DPS programming logs:
///   $90 VIN · $CC base model · $CB end model · $C1 operating software ·
///   $92 supplier · $B5 broadcast · $99 programming date · $A0 manufacturer enable counter.
/// Bus-aware: it goes through RequestModuleAsync, so single-wire modules (BCM, IPC, SDM, …)
/// answer too. The earlier $80/$84/$82/$87/$81 DIDs the E38 never answered are gone — those
/// are why the old reader said "Read OK" but left every field but VIN blank.
///
/// Enable counter and programming date are the "is this module programmed / linked" signals:
/// a VE module reads enable counter 0 when fully programmed and secured.
/// </summary>
public sealed class GmIdentityReader
{
    private const byte ReadDataByIdentifier = 0x1A;
    private const byte PositiveResponse = 0x5A;

    public async Task<GmIdentity> ReadAsync(IScantoolService scantool, uint txId, uint rxId, ObdProtocol? bus)
    {
        var id = new GmIdentity();
        _quick = false;
        return await ReadFieldsAsync(scantool, txId, rxId, bus, id);
    }

    /// <summary>
    /// vin3: background read for modules a scan couldn't name. Shorter timeouts, a pause between
    /// fields so other requests get the bus, and it stops at the first field the module doesn't answer
    /// at all (on 7 Nov a silent module held the bus for up to 1.2 s per field, 8 fields per module).
    /// </summary>
    public async Task<GmIdentity> ReadQuickAsync(IScantoolService scantool, uint txId, uint rxId, ObdProtocol? bus)
    {
        var id = new GmIdentity();
        _quick = true;
        _silent = false;
        try { return await ReadFieldsAsync(scantool, txId, rxId, bus, id); }
        finally { _quick = false; }
    }

    private bool _quick, _silent;

    private async Task<GmIdentity> ReadFieldsAsync(IScantoolService scantool, uint txId, uint rxId, ObdProtocol? bus, GmIdentity id)
    {

        // 7 Nov 2026, this car's IPC (0x24C / 0x64C): $1A 90 answered 7F 1A 31, DID out of range.
        // The cluster does not store a VIN there. Skipping it keeps the negative response out of the log.
        bool askVin = txId != 0x24C && rxId != 0x64C;
        var vin = askVin ? Ascii(await DidAsync(scantool, txId, rxId, bus, 0x90), 17) : null;
        if (vin is not null) { id.Vin = vin; id.FieldsRead++; }

        if (PartNumber(await DidAsync(scantool, txId, rxId, bus, 0xCC)) is { } baseModel)
        { id.BaseModel = baseModel; id.FieldsRead++; }

        if (PartNumber(await DidAsync(scantool, txId, rxId, bus, 0xCB)) is { } endModel)
        { id.EndModel = endModel; id.FieldsRead++; }

        if (PartNumber(await DidAsync(scantool, txId, rxId, bus, 0xC1)) is { } os)
        { id.OperatingSoftware = os; id.FieldsRead++; }

        if (Ascii(await DidAsync(scantool, txId, rxId, bus, 0x92), 0) is { } supplier)
        { id.Supplier = supplier; id.FieldsRead++; }

        if (Ascii(await DidAsync(scantool, txId, rxId, bus, 0xB5), 0) is { } broadcast)
        { id.BroadcastCode = broadcast; id.FieldsRead++; }

        if (ProgDate(await DidAsync(scantool, txId, rxId, bus, 0x99)) is { } progDate)
        { id.ProgrammingDate = progDate; id.FieldsRead++; }

        var mec = await DidAsync(scantool, txId, rxId, bus, 0xA0);
        if (mec is { Length: >= 1 }) { id.EnableCounter = mec[0].ToString(); id.FieldsRead++; }

        return id;
    }

    private async Task<byte[]?> DidAsync(IScantoolService scantool, uint txId, uint rxId, ObdProtocol? bus, byte did)
    {
        if (_quick && _silent) return null;   // the module went quiet: skip its remaining fields
        try
        {
            if (_quick) await Task.Delay(120);  // let other reads in between fields
            var reply = await scantool.RequestModuleAsync(txId, rxId, new byte[] { ReadDataByIdentifier, did }, _quick ? 600 : 1200, bus);
            if (_quick && !reply.Responded) { _silent = true; return null; }
            var p = reply.Payload;
            if (reply.IsPositive && p.Length >= 2 && p[0] == PositiveResponse && p[1] == did)
                return p[2..];
        }
        catch
        {
            // best-effort: a module that doesn't support a DID just leaves that field "--"
        }
        return null;
    }

    // GM part numbers come back as a 4-byte big-endian integer (e.g. 00 C0 CE D7 -> 12635863).
    private static string? PartNumber(byte[]? b)
    {
        if (b is null || b.Length < 4) return null;
        uint v = (uint)((b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]);
        return v == 0 ? null : v.ToString();
    }

    private static string? Ascii(byte[]? b, int fixedLen)
    {
        if (b is null || b.Length == 0) return null;
        int len = fixedLen > 0 ? Math.Min(fixedLen, b.Length) : b.Length;
        var s = System.Text.Encoding.ASCII.GetString(b, 0, len).Trim('\0', ' ');
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    // Programming date: 4 BCD bytes YYYYMMDD (20 25 04 17) or 3 BCD bytes YYMMDD; else raw hex.
    private static string? ProgDate(byte[]? b)
    {
        if (b is null || b.Length == 0) return null;
        if (b.Length >= 4 && IsBcd(b[0]) && IsBcd(b[1]) && IsBcd(b[2]) && IsBcd(b[3]))
            return $"{Bcd(b[0])}{Bcd(b[1]):D2}-{Bcd(b[2]):D2}-{Bcd(b[3]):D2}";
        if (b.Length == 3 && IsBcd(b[0]) && IsBcd(b[1]) && IsBcd(b[2]))
            return $"20{Bcd(b[0]):D2}-{Bcd(b[1]):D2}-{Bcd(b[2]):D2}";
        return BitConverter.ToString(b);
    }

    private static bool IsBcd(byte x) => (x >> 4) <= 9 && (x & 0x0F) <= 9;
    private static int Bcd(byte x) => (x >> 4) * 10 + (x & 0x0F);
}
