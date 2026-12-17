using System.Diagnostics;
using GTScan.Models;
using Microsoft.Extensions.DependencyInjection;
using GTScan.Services;

namespace GTScan.Core.Diagnostics;

public sealed class DiscoveredNode
{
    public uint ResponseCanId { get; set; }
    public uint RequestCanId { get; set; }
    public string Name { get; set; } = "Unknown Module";
    public string BusType { get; set; } = "HS-CAN 500k";
    public bool IsOnline { get; set; }
}

/// <summary>
/// A real, live module scan: it pings every distinct request/response pair in the GM ECU
/// ID list (<see cref="GmModuleCatalog"/>) and reports whatever actually answers, named
/// from the list. There is no hard-coded "these are the modules" — a module that isn't one
/// of the known control suites, or a newly fitted one, shows up as long as it replies.
///
/// How it stays honest and gentle on the tool:
///  • It asks each pair by its own address with RequestModuleAsync, which sets a receive
///    filter for that one response ID before sending, so a reply means *that* module
///    answered — not just background bus traffic. (An older version broadcast with a
///    pass-all filter and counted ordinary traffic as "modules", and the protocol
///    switching it did around that wedged the tool; see the git history.)
///  • It runs in exactly two bus phases — all High-Speed first, then all Single-Wire —
///    so the OBDX flips bus once, not per module. HS first because the BCM (on both
///    buses) is preferred on HS. Before the SW phase it sends the GMLAN high-voltage
///    wakeup so sleeping single-wire modules answer.
///  • The "try both" modules from the list are pinged on HS in phase 1 and, if silent,
///    again on SW in phase 2, so they still cost only the one bus flip.
/// </summary>
public class UnifiedNetworkScanner
{
    private static readonly byte[] TesterPresent = { 0x3E }; // GMLAN 1-byte tester present; answered on both HS and SW

    // On-car logs show a present module answers in under 35 ms, while an empty address
    // just waits out the whole timeout. So the per-ping timeout is kept tight to keep the
    // scan quick, with single-wire given a little longer because those modules can be
    // slower to answer right after the high-voltage wakeup. The exact values come from
    // the "Scan speed" setting (Fast / Normal / Thorough).

    /// <summary>True while any scan is running (the Hub waits for it before reading vitals).</summary>
    public static bool IsRunning => Volatile.Read(ref _running) > 0;
    private static int _running;

    /// <summary>
    /// The latest real scan result, from whichever screen ran it (Connect, Hub rescan,
    /// Modules, Vehicle info, Find TDM). The Hub module tiles listen to this, so one scan
    /// lights them up wherever it was started.
    /// </summary>
    public static event EventHandler<IReadOnlyList<DiscoveredNode>>? ScanCompleted;

    /// <summary>Why a scan can't run right now (not connected, or the bus is held quiet), or null.</summary>
    public static string? BlockedReason(IScantoolService scantool) =>
        !scantool.IsConnected ? "Connect to the vehicle first."
        : scantool.MonitorSilent ? "Silent monitor is recording. Stop it before scanning modules."
        : scantool.BusQuiet ? "The CAN sniffer, PID capture or sleep watch is listening. Stop it before scanning modules."
        : null;

    public async Task<List<DiscoveredNode>> ScanAllVehicleBusesAsync(IScantoolService scantool, IProgress<string>? progress = null)
    {
        // Never scan while the bus is held quiet: every ping would be refused, and an
        // "all silent" result would wipe the remembered module list.
        if (BlockedReason(scantool) is { } blocked)
        {
            progress?.Report(blocked);
            throw new InvalidOperationException(blocked);
        }

        Interlocked.Increment(ref _running);
        try
        {
            var result = await ScanCoreAsync(scantool, progress);
            try { ScanCompleted?.Invoke(null, result); } catch { /* listeners are display only */ }
            return result;
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }

    /// <summary>The request ID for a reply ID: the catalogue's pair, else 0x6xx→0x2xx, 0x7E8→0x7E0.</summary>
    private static uint RequestFor(uint responseId) =>
        GmModuleCatalog.ProbeTargets.FirstOrDefault(t => t.ResponseId == responseId)?.RequestId
        ?? (responseId >= 0x7E8 ? responseId - 8 : responseId - 0x400);

    /// <summary>
    /// Adds every module that answered the broadcast. A UUDT reply (0x5xx) is filed under
    /// its USDT reply ID (0x6xx), so one module counts once. True when anything answered.
    /// </summary>
    private static bool AddReplies(IReadOnlyList<CanBroadcastResponse>? replies, ObdProtocol bus,
        Dictionary<uint, ObdProtocol> answered, Dictionary<uint, byte> diagAddress, Dictionary<uint, string> payloadHex,
        IScantoolService scantool, IProgress<string>? progress)
    {
        if (replies is null || replies.Count == 0) return false;
        bool any = false;
        foreach (var r in replies)
        {
            uint responseId = r.ArbitrationId is >= 0x500 and <= 0x5FF ? r.ArbitrationId + 0x100 : r.ArbitrationId;
            if (!diagAddress.ContainsKey(responseId) && GmModuleCatalog.DiagAddressFromB0(r.Data) is byte ecu)
                diagAddress[responseId] = ecu;
            if (!payloadHex.ContainsKey(responseId) && r.Data.Length > 0)
                payloadHex[responseId] = Convert.ToHexString(r.Data.AsSpan(0, Math.Min(8, r.Data.Length)));
            if (answered.ContainsKey(responseId)) continue;
            answered[responseId] = bus;
            scantool.RememberModuleBus(RequestFor(responseId), bus);
            progress?.Report($"{VehicleModuleMap.BusLabel(bus)}: {NameFor(responseId, diagAddress)} answered (0x{responseId:X3}).");
            any = true;
        }
        return any;
    }

    /// <summary>
    /// Catalogue name when the CAN ID is known. When it isn't, the $1A B0 diagnostic address
    /// is used if that address is already in the VE list or the GM list. Otherwise the
    /// responder stays Unknown, with the address byte when the reply had one.
    /// </summary>
    private static string NameFor(uint responseId, Dictionary<uint, byte> diagAddress)
    {
        string byId = GmModuleCatalog.DescribeResponder(responseId);
        if (!byId.StartsWith("Unknown", StringComparison.Ordinal)) return byId;
        uint requestId = RequestFor(responseId);
        if (!diagAddress.TryGetValue(responseId, out byte ecu)) return $"Unknown 0x{requestId:X3}";
        string byAddr = GmModuleCatalog.DescribeByDiagAddress(ecu);
        if (!byAddr.StartsWith("Unknown", StringComparison.Ordinal)) return byAddr;
        return $"Unknown 0x{requestId:X3} (${ecu:X2})";
    }

    /// <summary>The modules the latest scan found (any page's scan), for the Hub's Last scan widget.</summary>
    public static IReadOnlyList<DiscoveredNode> LastResult { get; private set; } = Array.Empty<DiscoveredNode>();
    public static DateTime? LastResultAt { get; private set; }
    /// <summary>Raised (from the scan's thread) when <see cref="LastResult"/> changes.</summary>
    public static event Action? LastResultChanged;

    private static void Log(string text)
    {
        try
        {
            IPlatformApplication.Current?.Services.GetService<IDiagnosticLogger>()?
                .LogEvent("Scan", text, DiagnosticLogLevel.Info);
        }
        catch { /* logging is best effort */ }
    }

    private async Task<List<DiscoveredNode>> ScanCoreAsync(IScantoolService scantool, IProgress<string>? progress)
    {
        var targets = GmModuleCatalog.ProbeTargets;

        // Per-ping timeouts from the Scan speed setting, read once for the whole scan.
        int hsTimeoutMs = AppSettings.HsScanTimeoutMs;
        int swTimeoutMs = AppSettings.SwScanTimeoutMs;

        // Response ID -> the bus it actually answered on. Keyed by response ID so a pair
        // that answers once isn't re-pinged on the other bus.
        var answered = new Dictionary<uint, ObdProtocol>();
        var diagAddress = new Dictionary<uint, byte>();
        var payloadHex = new Dictionary<uint, string>();

        // scan1: one functional request per bus finds every module that answers; the
        // one-by-one sweep is only the fallback for a bus where nothing answered it.
        bool broadcast = AppSettings.ModuleDiscovery != "Full sweep";
        var total = Stopwatch.StartNew();
        int requests = 0;

        // -------- Phase 1: High-Speed CAN (500k) --------
        // Everything the list puts on HS, plus the "try both" pairs on their first attempt.
        var hsTargets = targets.Where(t => t.Bus is CatalogBus.Hs or CatalogBus.Either).ToList();
        progress?.Report("Scanning HS-CAN (500k)…");
        bool hsDone = false;
        if (broadcast)
        {
            var t0 = Stopwatch.StartNew();
            progress?.Report("HS-CAN: one broadcast ping to every module…");
            var replies = await scantool.GmlanFunctionalDiscoveryAsync(ObdProtocol.HSCAN);
            requests++;
            hsDone = AddReplies(replies, ObdProtocol.HSCAN, answered, diagAddress, payloadHex, scantool, progress);
            Log(hsDone
                ? $"Discovery HS-CAN: broadcast ping, 1 request, {answered.Count} module(s) answered, {t0.ElapsedMilliseconds} ms."
                : $"Discovery HS-CAN: broadcast ping got no reply ({(replies is null ? "not sent" : "0 replies")}), falling back to the full sweep.");
        }
        int done = 0;
        foreach (var t in hsDone ? new List<GmModuleCatalog.ProbeTarget>() : hsTargets)
        {
            requests++;
            done++;
            progress?.Report($"HS-CAN {done}/{hsTargets.Count}: pinging 0x{t.RequestId:X3}…");
            var reply = await scantool.RequestModuleAsync(t.RequestId, t.ResponseId, TesterPresent, hsTimeoutMs, ObdProtocol.HSCAN, forceBus: true);
            if (reply.Responded)
            {
                answered[t.ResponseId] = ObdProtocol.HSCAN;
                scantool.RememberModuleBus(t.RequestId, ObdProtocol.HSCAN);
                progress?.Report($"HS-CAN: {GmModuleCatalog.DescribeResponder(t.ResponseId)} answered (0x{t.ResponseId:X3}).");
            }
        }

        // -------- Phase 2: Single-Wire GMLAN (33.3k) --------
        // Everything on SW, plus the "try both" pairs that stayed silent on HS.
        var swTargets = targets
            .Where(t => t.Bus is CatalogBus.Sw || (t.Bus == CatalogBus.Either && !answered.ContainsKey(t.ResponseId)))
            .ToList();

        if (swTargets.Count > 0 || broadcast)
        {
            progress?.Report("Waking Single-Wire CAN (GMLAN)…");
            try { await scantool.SendGmlanHighVoltageWakeupAsync(); }
            catch (Exception ex) { Log($"Single-wire wakeup didn't go out: {ex.Message}"); }
            await Task.Delay(120); // let the bus settle after the HV pulse and the bus switch

            progress?.Report("Scanning SW-CAN (33.3k)…");
            bool swDone = false;
            if (broadcast)
            {
                var t0 = Stopwatch.StartNew();
                int before = answered.Count;
                progress?.Report("SW-CAN: one broadcast ping to every module…");
                var replies = await scantool.GmlanFunctionalDiscoveryAsync(ObdProtocol.GMLAN);
                requests++;
                swDone = AddReplies(replies, ObdProtocol.GMLAN, answered, diagAddress, payloadHex, scantool, progress);
                Log(swDone
                    ? $"Discovery SW-CAN: broadcast ping, 1 request, {answered.Count - before} module(s) answered, {t0.ElapsedMilliseconds} ms."
                    : $"Discovery SW-CAN: broadcast ping got no reply ({(replies is null ? "not sent" : "0 replies")}), falling back to the full sweep.");
            }
            done = 0;
            foreach (var t in swDone ? new List<GmModuleCatalog.ProbeTarget>() : swTargets)
            {
                requests++;
                done++;
                progress?.Report($"SW-CAN {done}/{swTargets.Count}: pinging 0x{t.RequestId:X3}…");
                var reply = await scantool.RequestModuleAsync(t.RequestId, t.ResponseId, TesterPresent, swTimeoutMs, ObdProtocol.GMLAN, forceBus: true);
                if (reply.Responded)
                {
                    answered[t.ResponseId] = ObdProtocol.GMLAN;
                    scantool.RememberModuleBus(t.RequestId, ObdProtocol.GMLAN);
                    progress?.Report($"SW-CAN: {GmModuleCatalog.DescribeResponder(t.ResponseId)} answered (0x{t.ResponseId:X3}).");
                }
            }
        }

        Log($"Discovery finished: {answered.Count} module(s), {requests} request(s), {total.ElapsedMilliseconds} ms ({(broadcast ? "broadcast ping" : "full sweep")}).");

        // -------- Results: only what actually answered, named from the list --------
        var discovered = new List<DiscoveredNode>();
        foreach (var kv in answered)
        {
            uint responseId = kv.Key;
            ObdProtocol bus = kv.Value;
            uint requestId = RequestFor(responseId);
            discovered.Add(new DiscoveredNode
            {
                RequestCanId = requestId,
                ResponseCanId = responseId,
                Name = NameFor(responseId, diagAddress),
                BusType = bus == ObdProtocol.GMLAN ? "SWCAN 33.3k" : "HS-CAN 500k",
                IsOnline = true,
            });
        }

        // Stable order: HS first, then SW, each by response ID.
        discovered = discovered
            .OrderBy(d => d.BusType.StartsWith("HS") ? 0 : 1)
            .ThenBy(d => d.ResponseCanId)
            .ToList();

        progress?.Report($"Scan complete: {discovered.Count} module(s) answered.");

        // Car test 3 Nov: the log only had counts. Name every module and its IDs.
        foreach (var d in discovered)
        {
            string bytes = d.Name.StartsWith("Unknown", StringComparison.Ordinal) && payloadHex.TryGetValue(d.ResponseCanId, out var hx)
                ? $" payload {hx}" : "";
            Log($"Found {d.Name} on {d.BusType}: request 0x{d.RequestCanId:X3}, reply 0x{d.ResponseCanId:X3}{bytes}.");
        }
        LastResult = discovered;
        LastResultAt = DateTime.Now;
        try { LastResultChanged?.Invoke(); } catch { /* a widget's problem, not the scan's */ }

        // Put the scantool back where the connected ECU expects it.
        await scantool.RestoreConnectedTargetAsync();

        return discovered;
    }
}
