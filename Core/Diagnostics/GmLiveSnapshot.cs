using System.Collections.Generic;
using System.Linq;
using GTScan.Core.Engine;
using GTScan.Models;

namespace GTScan.Core.Diagnostics;

/// <summary>
/// Builds a typed live snapshot from the engine, using the GM PID catalog for widths and formulas.
/// This is the app-side glue that keeps the catalog out of the engine core (and its unit tests)
/// while giving a page one call for live values that each carry a source, capability and unit.
/// A DID the catalog does not define comes back Unavailable, never guessed.
/// </summary>
public static class GmLiveSnapshot
{
    private static readonly Dictionary<ushort, PidDefinition> ById =
        GmPidCatalog.All.GroupBy(p => p.PidCode).ToDictionary(g => g.Key, g => g.First());

    public static IReadOnlyList<DecodedValue> From(DiagnosticEngine engine) =>
        LiveSnapshotBuilder.Build(engine.DpidSlots(), WidthOf, Decode);

    private static int WidthOf(ushort did) => ById.TryGetValue(did, out var def) ? def.ByteLength : 0;

    private static (double value, string unit, string name)? Decode(ushort did, byte[] bytes)
    {
        if (!ById.TryGetValue(did, out var def)) return null;
        try { return (def.Formula(bytes), def.Unit, def.Name); }
        catch { return null; }
    }
}
