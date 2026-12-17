namespace GTScan.Core.Engine;

/// <summary>One $2C definition. A later definition of the same DPID is another generation, not a replacement.</summary>
public sealed class DpidGeneration
{
    public int Generation { get; init; }
    public string Bus { get; init; } = "";
    public uint Module { get; init; }
    public byte Dpid { get; init; }
    public ushort[] Dids { get; init; } = Array.Empty<ushort>();
    public double DefinedAtMs { get; init; }
    public byte[] Raw { get; init; } = Array.Empty<byte>();
}

public sealed class DpidStreamHit
{
    public string Bus { get; init; } = "";
    public uint Module { get; init; }
    public byte Dpid { get; init; }
    public double Ms { get; init; }
    public int? Generation { get; init; }
    public string PayloadHex { get; init; } = "";
}

/// <summary>
/// Append-only DPID definitions. F0–FE are never overwritten.
/// A stream frame uses the generation whose start time is at or before the frame.
/// </summary>
public sealed class DpidGenerationStore
{
    private readonly List<DpidGeneration> _all = new();
    private readonly List<DpidStreamHit> _hits = new();
    private int _next = 1;

    public IReadOnlyList<DpidGeneration> All => _all;
    public IReadOnlyList<DpidStreamHit> Hits => _hits;

    public void Clear()
    {
        _all.Clear();
        _hits.Clear();
        _next = 1;
    }

    public DpidGeneration Define(string bus, uint module, byte[] request, double ms)
    {
        byte dpid = request.Length > 1 ? request[1] : (byte)0;
        var dids = new List<ushort>();
        for (int i = 2; i + 1 < request.Length; i += 2)
            dids.Add((ushort)((request[i] << 8) | request[i + 1]));
        var raw = new byte[request.Length];
        Buffer.BlockCopy(request, 0, raw, 0, request.Length);
        var generation = new DpidGeneration
        {
            Generation = _next++,
            Bus = bus,
            Module = module,
            Dpid = dpid,
            Dids = dids.ToArray(),
            DefinedAtMs = ms,
            Raw = raw,
        };
        _all.Add(generation);
        return generation;
    }

    public DpidGeneration? ActiveAt(string bus, uint module, byte dpid, double ms)
    {
        DpidGeneration? best = null;
        foreach (var generation in _all)
        {
            if (generation.Bus != bus || generation.Module != module || generation.Dpid != dpid) continue;
            if (generation.DefinedAtMs > ms) continue;
            if (best is null || generation.DefinedAtMs >= best.DefinedAtMs)
                best = generation;
        }
        return best;
    }

    public DpidStreamHit NoteStream(string bus, uint module, byte dpid, byte[] payload, double ms)
    {
        var active = ActiveAt(bus, module, dpid, ms);
        var hit = new DpidStreamHit
        {
            Bus = bus,
            Module = module,
            Dpid = dpid,
            Ms = ms,
            Generation = active?.Generation,
            PayloadHex = Convert.ToHexString(payload),
        };
        _hits.Add(hit);
        return hit;
    }
}
