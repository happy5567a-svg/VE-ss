using System.Globalization;
using System.Text;
using System.Xml.Linq;
using GTScan.Core.Engine;
using GTScan.Models;
using GTScan.Services;

namespace GTScan.Core.Diagnostics;

/// <summary>One module found during a vehicle capture, with everything read from it.</summary>
public sealed class CapturedModule
{
    public byte? Address { get; set; }                  // $1A B0 (GM diagnostic address), when answered
    public uint RequestId { get; set; }
    public uint ResponseId { get; set; }
    public string Bus { get; set; } = "hs";             // "hs" or "ls" (vcap subnet names)
    public List<(byte Id, byte[] Data)> Identifiers { get; } = new();
    public List<(ushort Id, byte[] Data)> DataIds { get; } = new();     // $22
    public List<byte[]> Dtcs { get; } = new();          // [hi, lo, failure type, status]

    public string Name => Address is byte a ? GmDidNames.ModuleName(a)
        : RequestId switch { 0x7E0 => "Engine control module (ECM)", 0x7E2 => "Transmission control module (TCM)", _ => $"Module 0x{RequestId:X3}" };

    public byte[]? Get(byte id) => Identifiers.FirstOrDefault(x => x.Id == id).Data;

    public string? Text(byte id) => Get(id) is { } d ? GmDidNames.Format(id, d) : null;

    /// <summary>"HS-CAN", "SW-CAN", or the vcap subnet name (e.g. "CE") for other buses.</summary>
    public string BusLabel => Bus switch { "hs" => "HS-CAN", "ls" => "SW-CAN", _ => Bus.ToUpperInvariant() };
}

/// <summary>A whole-car capture: every module's identity, software, extra data and fault codes.</summary>
public sealed class VehicleCaptureResult
{
    public DateTime Taken { get; set; } = DateTime.Now;
    public List<CapturedModule> Modules { get; } = new();
    public string? Vin => Modules.Select(m => m.Text(0x90)).FirstOrDefault(v => v is { Length: 17 });
    public TimeSpan Elapsed { get; set; }
}

/// <summary>
/// Whole-vehicle capture in the style of GM's VCAP (Vehicle-wide Capture of module identification).
/// Finds every module on HS-CAN and SW-CAN by asking each GM diagnostic ID for its diagnostic
/// address ($1A B0), then reads GM's capture list of $1A identifiers, the extra $22 data IDs GM's
/// recipe asks of certain modules, and the GMLAN fault codes ($A9). Read-only: only $1A, $22 and
/// $A9 requests are sent; nothing is written, no security access, no routines.
/// Saves and opens .vcap files in GM's XML layout, so they open in the VCAP Interpreter too.
/// </summary>
public static class VehicleCapture
{
    /// <summary>Extra $22 data IDs GM's capture recipe reads, by diagnostic address.</summary>
    public static readonly IReadOnlyDictionary<byte, ushort[]> Extra22 = new Dictionary<byte, ushort[]>
    {
        [0x11] = new ushort[] { 0x002F, 0x1130, 0x132A, 0x1559, 0x155A, 0x155B, 0x155E, 0x2049, 0x247D, 0x90D1, 0x90D2, 0x90D6 },  // ECM
        [0x17] = new ushort[] { 0x002F, 0x1130, 0x132A, 0x1559, 0x155A, 0x155B, 0x155E, 0x2049, 0x247D, 0x90D1, 0x90D2, 0x90D6 },  // PIM
        [0x28] = new ushort[] { 0x9005, 0x90D0, 0x90D4 },                                                                         // EBCM
        [0x31] = new ushort[] { 0x43AD },                                                                                         // EPS
        [0x40] = new ushort[] { 0x4434, 0x8004, 0x8040, 0x8045, 0x900C, 0x900D, 0x9010, 0x9012, 0x90A1, 0x90B0, 0x90C9, 0x90D0, 0x90D4, 0xC063, 0xCC09 }, // BCM
        [0x58] = new ushort[] { 0x9005, 0x90D0, 0x90D4, 0xC000 },                                                                 // SDM
        [0x60] = new ushort[] { 0x815D, 0x824B, 0x9005, 0x90D0, 0x90D1, 0x90D2, 0x90D4, 0xC00B, 0xC00F },                         // IPC
        [0x72] = new ushort[] { 0x8245, 0x8246, 0xC000, 0xC001, 0xC00A },                                                         // Headlamps
        [0x99] = new ushort[] { 0x82D5, 0x9005, 0x90D0, 0x90D4 },                                                                 // HVAC
        [0xC2] = new ushort[] { 0x9005, 0x90D0, 0x90D4 },                                                                         // Column lock
    };

    /// <summary>Extra $1A identifiers per module, from the same recipe.</summary>
    public static readonly IReadOnlyDictionary<byte, byte[]> Extra1A = new Dictionary<byte, byte[]>
    {
        [0x11] = new byte[] { 0x33, 0x51, 0x52, 0x53, 0x54 },
        [0x17] = new byte[] { 0x33, 0x51, 0x52, 0x53, 0x54 },
        [0x18] = new byte[] { 0x19, 0x2C, 0x76, 0x77, 0x78 },
        [0x21] = new byte[] { 0x01, 0x03, 0x06, 0x07, 0x08, 0x22 },
        [0x40] = new byte[] { 0x12, 0x50, 0x57, 0x64 },
        [0x58] = new byte[] { 0x70 },
        [0x60] = new byte[] { 0x03 },
        [0x80] = new byte[] { 0x2F, 0x02, 0x73 },
        [0x8F] = new byte[] { 0x2F },
        [0x97] = new byte[] { 0xB7 },
        [0xC1] = new byte[] { 0x32 },
    };

    /// <summary>IDs a module is known to answer badly; skipped (from GM's recipe).</summary>
    public static readonly IReadOnlyDictionary<byte, byte[]> Exclude1A = new Dictionary<byte, byte[]>
    {
        [0x66] = new byte[] { 0x45 },
        [0x80] = new byte[] { 0x29 },
    };

    /// <summary>GM physical request IDs probed on each bus.</summary>
    private static IEnumerable<uint> Candidates(ObdProtocol bus)
    {
        if (bus == ObdProtocol.HSCAN)
            for (uint id = 0x7E0; id <= 0x7E7; id++) yield return id;
        for (uint id = 0x241; id <= 0x25F; id++) yield return id;
    }

    /// <param name="full">GM's full identifier list; false = identity only (VIN, part numbers, software modules).</param>
    /// <param name="includeSwCan">Also sweep SW-CAN (body modules on a VE: BCM, SDM, cluster, HVAC…).</param>
    public static async Task<VehicleCaptureResult> RunAsync(IScantoolService scantool, bool full, bool includeSwCan,
        IProgress<string>? progress, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = new VehicleCaptureResult();
        var buses = includeSwCan ? new[] { ObdProtocol.HSCAN, ObdProtocol.GMLAN } : new[] { ObdProtocol.HSCAN };

        foreach (var bus in buses)
        {
            string busName = bus == ObdProtocol.HSCAN ? "hs" : "ls";
            progress?.Report($"Looking for modules on {(busName == "hs" ? "HS-CAN" : "SW-CAN")}…");
            foreach (uint req in Candidates(bus))
            {
                ct.ThrowIfCancellationRequested();
                if (result.Modules.Any(m => m.RequestId == req)) continue;      // already found on HS
                uint rsp = GmIds.ReplyFor(req);
                var probe = await scantool.RequestModuleAsync(req, rsp, new byte[] { 0x1A, 0xB0 }, 150, bus, forceBus: true);
                if (!probe.IsPositive && !probe.IsNegative) continue;

                var m = new CapturedModule { RequestId = req, ResponseId = rsp, Bus = busName };
                if (probe.IsPositive && probe.Payload.Length >= 3) m.Address = probe.Payload[2];
                result.Modules.Add(m);
                progress?.Report($"Found {m.Name} on 0x{req:X3}");
            }

            foreach (var m in result.Modules.Where(x => x.Bus == busName).ToList())
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report($"Reading {m.Name}…");
                await ReadModuleAsync(scantool, m, bus, full, ct);
            }
        }

        result.Elapsed = sw.Elapsed;
        progress?.Report($"Captured {result.Modules.Count} module(s) in {sw.Elapsed.TotalSeconds:0} s.");
        return result;
    }

    private static async Task ReadModuleAsync(IScantoolService s, CapturedModule m, ObdProtocol bus, bool full, CancellationToken ct)
    {
        var ids = new List<byte>(full ? GmDidNames.CaptureAll : GmDidNames.CaptureQuick);
        if (full && m.Address is byte a)
        {
            if (Extra1A.TryGetValue(a, out var more)) ids.AddRange(more);
            if (Exclude1A.TryGetValue(a, out var skip)) ids.RemoveAll(skip.Contains);
        }
        foreach (byte id in ids.Distinct())
        {
            ct.ThrowIfCancellationRequested();
            if (id == 0xB0 && m.Address is byte addr) { m.Identifiers.Add((0xB0, new[] { addr })); continue; }
            var r = await s.RequestModuleAsync(m.RequestId, m.ResponseId, new byte[] { 0x1A, id }, 300, bus, forceBus: true);
            if (r.IsPositive && r.Payload.Length > 2 && r.Payload[1] == id)
                m.Identifiers.Add((id, r.Payload[2..]));
        }

        if (full && m.Address is byte a2 && Extra22.TryGetValue(a2, out var dids))
            foreach (ushort did in dids)
            {
                ct.ThrowIfCancellationRequested();
                var r = await s.RequestModuleAsync(m.RequestId, m.ResponseId, new byte[] { 0x22, (byte)(did >> 8), (byte)did }, 300, bus, forceBus: true);
                if (r.IsPositive && r.Payload.Length > 3 && (r.Payload[1] << 8 | r.Payload[2]) == did)
                    m.DataIds.Add((did, r.Payload[3..]));
            }

        // GMLAN fault codes ($A9 81 12 on the module's UUDT ID). Read-only.
        try
        {
            var dtcs = await s.ReadGmlanDtcRecordsAsync(m.RequestId, m.ResponseId);
            if (dtcs is not null) m.Dtcs.AddRange(dtcs.Where(d => d.Length >= 2));
        }
        catch { /* a module that doesn't do $A9 just has no codes listed */ }
    }

    // ---- .vcap (GM VCAP XML) ---------------------------------------------------------------------

    public static string ToVcap(VehicleCaptureResult r)
    {
        var dlc = new XElement("Dlc", new XAttribute("Id", "1"), new XAttribute("Protocol", "gmlan"), new XAttribute("Type", "global-a"));
        foreach (var bus in new[] { "ls", "hs" })
        {
            var mods = r.Modules.Where(m => m.Bus == bus).ToList();
            if (mods.Count == 0) continue;
            var subnet = new XElement("Subnet", new XAttribute("Id", bus));
            foreach (var m in mods)
            {
                var dev = new XElement("Device",
                    new XAttribute("Id", m.Address is byte a ? a.ToString("X2") : ""),
                    new XAttribute("TxCanId", m.RequestId.ToString("X3")));
                var s1a = new XElement("Service", new XAttribute("Id", "1A"), new XAttribute("RxCanId", m.ResponseId.ToString("X3")));
                foreach (var (id, data) in m.Identifiers)
                {
                    var de = new XElement("Data", new XAttribute("Id", id.ToString("X2")));
                    var t = GmDidNames.VcapType(id);
                    if (t != "hex") de.Add(new XElement("Value", new XAttribute("Type", t), GmDidNames.Format(id, data)));
                    de.Add(new XElement("Value", new XAttribute("Type", "hex"), Convert.ToHexString(data)));
                    s1a.Add(de);
                }
                dev.Add(s1a);
                if (m.DataIds.Count > 0)
                {
                    var s22 = new XElement("Service", new XAttribute("Id", "22"), new XAttribute("RxCanId", m.ResponseId.ToString("X3")));
                    foreach (var (id, data) in m.DataIds)
                        s22.Add(new XElement("Data", new XAttribute("Id", id.ToString("X4")),
                            new XElement("Value", new XAttribute("Type", "hex"), Convert.ToHexString(data))));
                    dev.Add(s22);
                }
                var sa9 = new XElement("Service", new XAttribute("Id", "A9"), new XAttribute("RxCanId", (m.ResponseId - 0x100).ToString("X3")));
                foreach (var d in m.Dtcs)
                    sa9.Add(new XElement("Data", new XAttribute("Id", $"{d[0]:X2}{d[1]:X2}"),
                        new XElement("Value", new XAttribute("Type", "hex"), Convert.ToHexString(d))));
                dev.Add(sa9);
                subnet.Add(dev);
            }
            dlc.Add(subnet);
        }
        var cap = new XElement("Capture",
            new XAttribute("Version", "2.1"),
            new XAttribute("Id", r.Vin ?? ""),
            new XAttribute("SystemTime", r.Taken.ToString("ddd MMM dd HH:mm:ss yyyy", CultureInfo.InvariantCulture)),
            new XAttribute("Tool", "GTScan"),
            dlc);
        return new XDocument(new XDeclaration("1.0", "utf-8", null), cap).Declaration + "\r\n" + cap;
    }

    /// <summary>Opens a .vcap (GM's or GTScan's). Attachments and unknown services are ignored.</summary>
    public static VehicleCaptureResult FromVcap(string xml)
    {
        var doc = XDocument.Parse(xml);
        var r = new VehicleCaptureResult();
        var st = doc.Root?.Attribute("SystemTime")?.Value;
        if (st is not null && DateTime.TryParseExact(st, "ddd MMM dd HH:mm:ss yyyy", CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var when))
            r.Taken = when;
        foreach (var subnet in doc.Descendants("Subnet"))
        {
            string bus = subnet.Attribute("Id")?.Value ?? "hs";
            foreach (var dev in subnet.Elements("Device"))
            {
                var m = new CapturedModule { Bus = bus };
                if (byte.TryParse(dev.Attribute("Id")?.Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a)) m.Address = a;
                if (uint.TryParse(dev.Attribute("TxCanId")?.Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var tx)) m.RequestId = tx;
                m.ResponseId = m.RequestId == 0 ? 0 : GmIds.ReplyFor(m.RequestId);
                foreach (var svc in dev.Elements("Service"))
                {
                    string sid = svc.Attribute("Id")?.Value ?? "";
                    foreach (var data in svc.Elements("Data"))
                    {
                        var hex = data.Elements("Value").FirstOrDefault(v => (string?)v.Attribute("Type") == "hex")?.Value;
                        if (string.IsNullOrEmpty(hex) || hex.Length % 2 != 0) continue;
                        byte[] bytes;
                        try { bytes = Convert.FromHexString(hex); } catch { continue; }
                        string id = data.Attribute("Id")?.Value ?? "";
                        if (sid == "1A" && byte.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var did)) m.Identifiers.Add((did, bytes));
                        else if (sid == "22" && ushort.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var pid)) m.DataIds.Add((pid, bytes));
                        else if (sid == "A9" && bytes.Length >= 2) m.Dtcs.Add(bytes);
                    }
                }
                if (m.Address is null && m.Get(0xB0) is { Length: > 0 } b0) m.Address = b0[0];
                r.Modules.Add(m);
            }
        }
        return r;
    }

    // ---- text report -----------------------------------------------------------------------------

    public static string Format(VehicleCaptureResult r)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.Append(inv, $"Vehicle capture {r.Taken:yyyy-MM-dd HH:mm}\n");
        sb.Append(inv, $"VIN {r.Vin ?? "not read"} · {r.Modules.Count} module(s)\n");
        foreach (var m in r.Modules.OrderBy(x => x.Bus).ThenBy(x => x.RequestId))
        {
            sb.Append(inv, $"\n{m.Name}  ({m.BusLabel} 0x{m.RequestId:X3}{(m.Address is byte a ? $", address ${a:X2}" : "")})\n");
            foreach (var (id, data) in m.Identifiers.Where(x => x.Id != 0xB0))
                sb.Append(inv, $"  {GmDidNames.Name(id),-36} {GmDidNames.Format(id, data)}\n");
            foreach (var (id, data) in m.DataIds)
                sb.Append(inv, $"  $22 {id:X4}{"",-27} {Convert.ToHexString(data)}\n");
            if (m.Dtcs.Count == 0) sb.Append("  No fault codes\n");
            foreach (var d in m.Dtcs)
            {
                string code = GmDtcDictionary.Code(d[0], d[1]);
                byte ftb = d.Length > 2 ? d[2] : (byte)0;
                string status = d.Length > 3 ? GmDtcDictionary.Status(d[3]) : "";
                string text = GmDtcDictionary.Describe(code, null, ftb);
                sb.Append(inv, $"  {code}{(ftb != 0 ? $"-{ftb:X2}" : "")}  {text}{(status.Length > 0 ? $" · {status}" : "")}\n");
            }
        }
        return sb.ToString();
    }

    /// <summary>What changed between two captures (software, part numbers, codes) — e.g. before and after a flash.</summary>
    public static string Compare(VehicleCaptureResult before, VehicleCaptureResult after)
    {
        var sb = new StringBuilder();
        foreach (var m in after.Modules)
        {
            var old = before.Modules.FirstOrDefault(x => x.RequestId == m.RequestId && x.Bus == m.Bus);
            if (old is null) { sb.Append($"+ {m.Name}: new in this capture\n"); continue; }
            foreach (var (id, data) in m.Identifiers)
            {
                var prev = old.Get(id);
                if (prev is not null && !prev.AsSpan().SequenceEqual(data))
                    sb.Append($"{m.Name}: {GmDidNames.Name(id)} {GmDidNames.Format(id, prev)} → {GmDidNames.Format(id, data)}\n");
            }
            var oldCodes = old.Dtcs.Select(d => GmDtcDictionary.Code(d[0], d[1])).ToHashSet();
            var newCodes = m.Dtcs.Select(d => GmDtcDictionary.Code(d[0], d[1])).ToHashSet();
            foreach (var c in newCodes.Except(oldCodes)) sb.Append($"{m.Name}: new code {c}\n");
            foreach (var c in oldCodes.Except(newCodes)) sb.Append($"{m.Name}: code {c} gone\n");
        }
        foreach (var m in before.Modules.Where(o => !after.Modules.Any(x => x.RequestId == o.RequestId && x.Bus == o.Bus)))
            sb.Append($"- {m.Name}: didn't answer this time\n");
        return sb.Length == 0 ? "No differences." : sb.ToString();
    }
}
