using System.Globalization;
using GTScan.Helpers;
using GTScan.Models;
using GTScan.Services;

namespace GTScan.Core.Diagnostics;

public enum TranscriptKind { Ok, Refused, NoReply, Stream, Marker }

/// <summary>
/// One entry of the silent monitor's readable transcript: a request and its answer together
/// (two lines), an unanswered request, the first frame of a DPID stream, or a bus-block marker.
/// </summary>
public sealed record TranscriptEntry(double Ms, string Bus, TranscriptKind Kind, string Text)
{
    // livedecode: what the Monitor's filter bar narrows on (0 when the entry has none).
    public uint RequestId { get; init; }
    public uint ResponseId { get; init; }
    /// <summary>Service byte of the request, or -1 when there is none (markers).</summary>
    public int Service { get; init; } = -1;
    /// <summary>PID/DID/DPID numbers the entry is about, in hex, for the PID filter.</summary>
    public string Ids { get; init; } = "";
}

/// <summary>
/// Turns a snooped request/answer pair into readable text, using only the name tables the app
/// already has: GmlanServices (service names), DidCatalog (e38_dids.json, ECM $22 IDs),
/// VessPidCatalog (vess_pids.csv, ECM $22 PIDs), ControllerInfoDecoder ($1A identifiers, $A2),
/// ObdDecoder (Mode 01/09), DtcDecoder and UdsResponse (NRC text). A DID that none of them
/// names is shown by number only; nothing is guessed. The ECM tables are only used for the
/// ECM (7E0/7E8, or a 7DF functional request), since other modules number their DIDs differently.
/// <para>scale1 (5 Dec 2026): DidCatalog now carries the OBDXplorer gap-fill (names, formulas and flag lists for
/// this car's ECM), so ECM values decode wider. $2F identifiers are named from GTScan's own actuator list (not
/// from the $22 data-ID tables, whose numbers mean something else), and $AE CPIDs say whether a GM tool used
/// them on this car (ReferenceLibrary.LoadControlsAsync, called by DidCatalog.LoadAsync).</para>
/// </summary>
public static class DiagTranscript
{
    public static string Module(uint reqId, uint replyId)
    {
        if (reqId == 0x7DF) return "OBD functional";
        if (reqId == 0x101) return "GMLAN functional";
        if (VehicleModuleMap.FindByRequestId(reqId)?.ShortName is { Length: > 0 } s) return s;
        return replyId != 0 ? GmModuleCatalog.DescribeResponder(replyId) : $"0x{reqId:X3}";
    }

    /// <summary>"ECM 7E0→ $22 Read data by ID $131E · name" + "     7E8← 62 13 1E 04 85 = 289 rpm (12 ms)".</summary>
    public static TranscriptEntry Exchange(ObservedExchange x)
    {
        bool ecm = x.RequestId is 0x7E0 or 0x7DF || x.ResponseId == 0x7E8;
        string module = Module(x.RequestId, x.ResponseId);
        string head = $"{x.ReplyMs / 1000.0,9:0.000} {x.Bus} ";
        string pad = new(' ', head.Length);
        byte svc = x.Negative ? x.Reply[1] : x.Request.Length > 0 ? x.Request[0] : (byte)(x.Reply[0] - 0x40);

        string req = x.Request.Length > 0
            ? $"{module} {x.RequestId:X3}→ {DescribeRequest(x.Request, ecm, x.RequestId)}"
            : $"{module} (request sent before capture) → ${svc:X2} {GmlanServices.Name(svc)}";
        if (x.Functional) req += $"  [functional, answered by {GmModuleCatalog.DescribeResponder(x.ResponseId)}]";

        string latency = x.RequestMs is { } t ? $"  ({x.ReplyMs - t:0} ms)" : "";
        string ans = x.Negative
            ? $"refused 7F {x.Reply[1]:X2} {x.Nrc:X2}: {UdsResponse.DescribeNrc(x.Nrc)}"
            : DescribeReply(x.Request, x.Reply, ecm, x.RequestId);
        return new TranscriptEntry(x.ReplyMs, x.Bus, x.Negative ? TranscriptKind.Refused : TranscriptKind.Ok,
            $"{head}{req}\n{pad}{new string(' ', module.Length)} {x.ResponseId:X3}← {ans}{latency}")
        { RequestId = x.RequestId, ResponseId = x.ResponseId, Service = svc, Ids = IdsOf(x.Request.Length > 0 ? x.Request : x.Reply) };
    }

    public static TranscriptEntry NoReply(string bus, uint reqId, byte[] request, double ms)
    {
        bool ecm = reqId == 0x7E0;
        string head = $"{ms / 1000.0,9:0.000} {bus} ";
        return new TranscriptEntry(ms, bus, TranscriptKind.NoReply,
            $"{head}{Module(reqId, 0)} {reqId:X3}→ {DescribeRequest(request, ecm)}\n{new string(' ', head.Length)}  no answer seen before the next request")
        { RequestId = reqId, Service = request.Length > 0 ? request[0] : -1, Ids = IdsOf(request) };
    }

    public static TranscriptEntry StreamStart(string bus, uint module, uint uudtId, byte[] frame, List<string>? dids, double ms)
    {
        string head = $"{ms / 1000.0,9:0.000} {bus} ";
        bool ecm = module == 0x7E0;
        string def = dids is null ? "  (no $2C definition seen this session)"
            : "  = $2C " + string.Join(", ", dids.Select(d => ushort.TryParse(d, NumberStyles.HexNumber, null, out var v) && DidName(v, ecm) is { } n ? $"{d} {n}" : d));
        return new TranscriptEntry(ms, bus, TranscriptKind.Stream,
            $"{head}{Module(module, 0)} {uudtId:X3}⇐ $AA DPID ${frame[0]:X2} stream, first frame: {Hex(frame.AsSpan(1))}{def}")
        { RequestId = module, ResponseId = uudtId, Service = 0xAA, Ids = $"{frame[0]:X2} " + string.Join(" ", dids ?? new List<string>()) };
    }

    public static TranscriptEntry Marker(string bus, double ms, string text) =>
        new(ms, bus, TranscriptKind.Marker, $"──── {ms / 1000.0:0.000} s · {text} ────");

    // ---- request side ----

    public static string DescribeRequest(byte[] r, bool ecm, uint reqId = 0)
    {
        if (r.Length == 0) return "(empty)";
        byte svc = r[0];
        string name = $"${svc:X2} {GmlanServices.Name(svc)}";
        switch (svc)
        {
            case 0x22 when r.Length >= 3:
            {
                var parts = new List<string>();
                for (int i = 1; i + 1 < r.Length; i += 2)
                {
                    ushort did = (ushort)(r[i] << 8 | r[i + 1]);
                    parts.Add(DidName(did, ecm) is { } n ? $"${did:X4} · {n}" : $"${did:X4}");
                }
                return $"{name} {string.Join(", ", parts)}";
            }
            case 0x1A when r.Length >= 2:
                return $"{name} ${r[1]:X2}" + (IdentifierInfo(r[1]) is { } info ? $" · {info.Name}" : "");
            case 0x01 when r.Length >= 2:
                return $"{name} PID {r[1]:X2}" + (ObdDecoder.StandardName(r[1]) is { } sn ? $" · {sn.Name}" : "");
            case 0x09 when r.Length >= 2:
            case 0x10 when r.Length >= 2:
            case 0x28 or 0xA5 or 0x11 or 0x19 or 0xA9 or 0x85 when r.Length >= 2:
                return $"{name} ${r[1]:X2}{More(r, 2)}";
            case 0x27 when r.Length >= 2:
                return r[1] % 2 == 1 ? $"{name} level ${r[1]:X2}: request seed" : $"{name} level ${r[1]:X2}: send key {Hex(r.AsSpan(2))}";
            case 0x2C when r.Length >= 2:
            {
                var dids = new List<string>();
                for (int i = 2; i + 1 < r.Length; i += 2)
                {
                    ushort did = (ushort)(r[i] << 8 | r[i + 1]);
                    dids.Add(DidName(did, ecm) is { } n ? $"{did:X4} {n}" : $"{did:X4}");
                }
                return $"{name} DPID ${r[1]:X2} = {(dids.Count > 0 ? string.Join(", ", dids) : "(no IDs)")}";
            }
            case 0xAA when r.Length >= 2:
                return $"{name} rate ${r[1]:X2}" + (r.Length > 2 ? $", DPIDs {Hex(r.AsSpan(2))}" : "");
            case 0xAE when r.Length >= 2:
                return $"{name} CPID ${r[1]:X2}" + (r.Length > 2 ? $", control bytes {Hex(r.AsSpan(2))}" : "")
                    + (reqId != 0 && DeviceControlMap.Describe(reqId, r[1], r.AsSpan(2)) is { } does ? $" = {does}" : "") + CpidNote(reqId, r[1]);
            case 0x2F when r.Length >= 3:
            {
                ushort did = (ushort)(r[1] << 8 | r[2]);
                // $2F numbers are actuator identifiers, not $22 data IDs: name them from GTScan's own actuator list.
                var names = reqId != 0 ? ReferenceLibrary.ControlNamesFor(reqId, did, r.Length > 4 ? r[4].ToString("X2") : null) : new List<string>();
                return $"{name} ${did:X4}" + (names.Count > 0 ? " · " + string.Join(" / ", names) : "") + (r.Length > 3 ? $", option {Hex(r.AsSpan(3))}" : "");
            }
            case 0x2E or 0x31 when r.Length >= 3:
                return $"{name} ${r[1]:X2}{r[2]:X2}{More(r, 3)}";
            case 0x3B when r.Length >= 2:
                return $"{name} ${r[1]:X2}" + (IdentifierInfo(r[1]) is { } wi ? $" · {wi.Name}" : "") + More(r, 2);
            default:
                return name + More(r, 1);
        }
    }

    // ---- answer side ----

    public static string DescribeReply(byte[] req, byte[] a, bool ecm, uint reqId = 0)
    {
        if (a.Length == 0) return "(empty)";
        byte svc = (byte)(a[0] - 0x40);
        string ok = $"{a[0]:X2} OK";
        switch (svc)
        {
            case 0x22 when a.Length >= 3:
            {
                ushort did = (ushort)(a[1] << 8 | a[2]);
                var data = a.AsSpan(3);
                return $"{ok} ${did:X4}: {Hex(data)}" + (ecm && DidValue(did, data) is { } v ? $" = {v}" : "");
            }
            case 0x1A when a.Length >= 2:
            {
                var data = a.AsSpan(2);
                if (a[1] == 0xB0 && data.Length >= 1)
                    return $"{ok} ${a[1]:X2}: diag address ${data[0]:X2} = {GmModuleCatalog.DescribeByDiagAddress(data[0])}";
                return $"{ok} ${a[1]:X2}: {Hex(data)}" + (IdentifierInfo(a[1]) is { } info ? $" = {ControllerInfoDecoder.Decode(info.Kind, data)}" : "");
            }
            case 0xA2 when a.Length >= 2:
                return $"{ok}: programmed state {ControllerInfoDecoder.ProgrammedState(a[1])}";
            case 0x01 when a.Length >= 2:
            {
                var (_, text) = ObdDecoder.DecodeStandard(a[1], a.AsSpan(2));
                return $"{ok} PID {a[1]:X2}: {Hex(a.AsSpan(2))}" + (text is not null ? $" = {text}" : "");
            }
            case 0x09 when a.Length >= 2:
            {
                // Fixed 10 Dec 2026: only VIN (02), calibration IDs (04) and ECU name (0A) are text. CVN (06) and the
                // in-use counters (08/0B) are binary and were shown as junk ASCII ("fr[U", "$4llq5Rn%z").
                string? text = a[1] switch
                {
                    0x04 => ScantoolService.DecodeCalIds(a) ?? ObdDecoder.DecodeAsciiMode09(a, a[1]),
                    0x02 or 0x0A => ObdDecoder.DecodeAsciiMode09(a, a[1]),
                    0x06 => ScantoolService.FormatCvn(a) is { } cvn ? "CVN " + cvn : null,
                    _ => null,
                };
                return $"{ok} ${a[1]:X2}: {Hex(a.AsSpan(2))}" + (text is { Length: > 0 } txt9 ? (a[1] == 0x06 ? $" = {txt9}" : $" = \"{txt9}\"") : "");
            }
            case 0x03 or 0x07 or 0x0A:
            {
                var codes = new List<string>();
                int start = a.Length % 2 == 0 ? 2 : 1; // CAN replies carry a count byte first
                for (int i = start; i + 1 < a.Length; i += 2)
                    if (a[i] != 0 || a[i + 1] != 0) codes.Add(DtcDecoder.Format(a[i], a[i + 1]));
                return $"{ok}: " + (codes.Count > 0 ? string.Join(", ", codes) : "no codes");
            }
            case 0x27 when a.Length >= 2:
                return a[1] % 2 == 1 ? $"{ok} level ${a[1]:X2}: seed {Hex(a.AsSpan(2))}" : $"{ok} level ${a[1]:X2}: key accepted";
            case 0x2C when a.Length >= 2:
                return $"{ok}: DPID ${a[1]:X2} defined";
            case 0xAE when a.Length >= 2:
                return $"{ok} CPID ${a[1]:X2}" + More(a, 2) + CpidNote(reqId, a[1]);
            case 0x2F when a.Length >= 3:
                return $"{ok} ${a[1]:X2}{a[2]:X2}" + More(a, 3);
            case 0x10 or 0x28 or 0xA5 or 0x11 or 0x31 or 0x2E or 0x3B or 0x85 when a.Length >= 2:
                return $"{ok} ${a[1]:X2}" + More(a, 2);
            default:
                return ok + More(a, 1);
        }
    }

    // ---- name tables (existing ones only) ----

    /// <summary>"  [a GM tool used CPID $18 on this car, 2022-04-17]" when the OBDX logs saw it, else "".</summary>
    private static string CpidNote(uint reqId, byte cpid) =>
        reqId != 0 && ReferenceLibrary.CpidFor(reqId, cpid) is { } seen
            ? $"  [a GM tool used CPID ${cpid:X2} on this car, {string.Join(", ", seen.Dates)}]" : "";

    /// <summary>ECM data ID name: e38_dids.json first (needs DidCatalog.LoadAsync once), then vess_pids.csv.</summary>
    public static string? DidName(ushort did, bool ecm)
    {
        if (!ecm) return null;
        if (DidCatalog.Find(did) is { Named: true } d) return d.Name;
        return VessPidCatalog.Lookup(did)?.Name;
    }

    // Hex numbers in a message after the service byte (DIDs as 4 digits for $22/$2C), for the PID filter.
    private static string IdsOf(byte[] m)
    {
        if (m.Length < 2) return "";
        if (m[0] == 0x22 && m.Length >= 3)
        {
            var parts = new List<string>();
            for (int i = 1; i + 1 < m.Length; i += 2) parts.Add($"{m[i]:X2}{m[i + 1]:X2}");
            return string.Join(" ", parts);
        }
        if (m[0] == 0x62 && m.Length >= 3) return $"{m[1]:X2}{m[2]:X2}";
        if (m[0] == 0x2C)
        {
            var parts = new List<string> { m[1].ToString("X2") };
            for (int i = 2; i + 1 < m.Length; i += 2) parts.Add($"{m[i]:X2}{m[i + 1]:X2}");
            return string.Join(" ", parts);
        }
        return m[1].ToString("X2");
    }

    /// <summary>Scaled ECM value text ("289 rpm") from the catalogs, or null when there is no usable scaling.</summary>
    public static string? DidValue(ushort did, ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return null;
        if (DidCatalog.Find(did) is { Named: true } d)
        {
            if (d.StdText(data) is { } st) return st;
            if (d.FlagsText(data) is { } ft) return ft;
            double v = d.Scaled(data);
            if (!double.IsNaN(v)) return $"{v.ToString("0.##", CultureInfo.InvariantCulture)} {d.Unit}".TrimEnd();
        }
        if (VessPidCatalog.Lookup(did) is { IsDecodable: true } p)
        {
            long raw = 0;
            for (int i = 0; i < Math.Min(data.Length, 4); i++) raw = (raw << 8) | data[i];
            if (p.Decode(raw) is { } v) return $"{v.ToString("0.##", CultureInfo.InvariantCulture)} {p.Unit}".TrimEnd();
        }
        return null;
    }

    private static ControllerInfoDecoder.DidInfo? IdentifierInfo(byte did)
    {
        foreach (var block in new[] { ControllerInfoDecoder.FirstBlock, ControllerInfoDecoder.AfterModules, ControllerInfoDecoder.LastBlock })
            foreach (var d in block)
                if (d.Did == did) return d;
        if (did is >= 0xC0 and <= 0xCA) return ControllerInfoDecoder.ModuleIdInfo(did);
        if (did is >= 0xD0 and <= 0xDA) return ControllerInfoDecoder.AlphaInfo(did);
        if (did == 0xB0) return new(did, "Diagnostic address", ControllerInfoDecoder.Kind.Hex);
        return null;
    }

    private static string More(byte[] b, int from) => b.Length > from ? " " + Hex(b.AsSpan(from)) : "";
    private static string Hex(ReadOnlySpan<byte> b)
    {
        if (b.Length == 0) return "—";
        var parts = new string[b.Length];
        for (int i = 0; i < b.Length; i++) parts[i] = b[i].ToString("X2");
        return string.Join(" ", parts);
    }
}
