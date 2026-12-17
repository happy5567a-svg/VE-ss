using GTScan.Models;

namespace GTScan.Core.Diagnostics;

/// <summary>The two physical buses the VE BCM is wired to.</summary>
public enum ProbeBus
{
    /// <summary>High-speed GMLAN, 500 kbps, DLC pins 6/14.</summary>
    HsCan,
    /// <summary>Low-speed single-wire GMLAN, 33.3 kbps, DLC pin 1.</summary>
    SwCan,
}

/// <summary>Which bus(es) the BCM answered diagnostic requests on.</summary>
public enum BcmBusVerdict
{
    Both,
    HsOnly,
    SwOnly,
    Neither,
}

/// <summary>One request sent during the probe and what came back.</summary>
public sealed record BcmProbeStep(ProbeBus Bus, string Label, byte[] Request, ModuleReply Reply, int Attempts);

public sealed class BcmBusProbeResult
{
    public IReadOnlyList<BcmProbeStep> Steps { get; init; } = Array.Empty<BcmProbeStep>();
    public bool HsResponded { get; init; }
    public bool SwResponded { get; init; }
    public BcmBusVerdict Verdict { get; init; }
    /// <summary>VIN read with GMLAN $1A $90, from whichever bus answered first; null if neither did.</summary>
    public string? Vin { get; init; }
    public string Summary { get; init; } = string.Empty;
}

/// <summary>
/// Read-only check of which bus the VE Commodore BCM (0x241 / 0x641) answers
/// diagnostics on. The BCM is the HS/SW gateway, so it's physically on both
/// buses, but GM may only route diagnostics to it on one of them.
///
/// Per bus it sends GMLAN TesterPresent (<c>3E</c>, no sub-function; <c>3E 00</c> is
/// UDS and the BCM refuses it with 7F 3E 12) and GMLAN ReadDataByIdentifier VIN
/// (<c>1A 90</c>). Nothing is written to the module.
///
/// Any reply counts, including a 7F refusal: a module that refuses is still
/// online and listening on that bus.
/// </summary>
public sealed class BcmBusProbe
{
    public const uint BcmRequestId = 0x241;
    public const uint BcmResponseId = 0x641;

    public static readonly byte[] GmlanTesterPresent = { 0x3E };
    public static readonly byte[] GmlanReadVin = { 0x1A, 0x90 };

    /// <summary>Sends one request to the BCM on the given bus (forcing that bus) and returns the reply.</summary>
    public delegate Task<ModuleReply> SendFunc(ProbeBus bus, byte[] payload, CancellationToken ct);

    private readonly SendFunc _send;
    private readonly Func<int, CancellationToken, Task> _delay;
    private readonly int _settleMs;

    /// <param name="send">Transport hook; must switch the scantool to the given bus before sending.</param>
    /// <param name="delay">Injected for tests; defaults to Task.Delay.</param>
    /// <param name="settleMs">
    /// Wait before retrying the first request on a bus. Log BCM.txt (00:53:44–48)
    /// shows the OBDX stalling when the bus is switched back to back, so the first
    /// request after a switch gets one retry after this pause.
    /// </param>
    public BcmBusProbe(SendFunc send, Func<int, CancellationToken, Task>? delay = null, int settleMs = 300)
    {
        _send = send ?? throw new ArgumentNullException(nameof(send));
        _delay = delay ?? ((ms, ct) => Task.Delay(ms, ct));
        _settleMs = Math.Max(0, settleMs);
    }

    public async Task<BcmBusProbeResult> RunAsync(CancellationToken ct = default)
    {
        var steps = new List<BcmProbeStep>();

        // HS first: the connection normally starts there, so it costs no bus switch.
        foreach (var bus in new[] { ProbeBus.HsCan, ProbeBus.SwCan })
        {
            ct.ThrowIfCancellationRequested();
            steps.Add(await SendWithSettleRetryAsync(bus, "TesterPresent", GmlanTesterPresent, ct));
            ct.ThrowIfCancellationRequested();
            steps.Add(await SendOnceAsync(bus, "Read VIN", GmlanReadVin, ct));
        }

        bool hs = steps.Any(s => s.Bus == ProbeBus.HsCan && s.Reply.Responded);
        bool sw = steps.Any(s => s.Bus == ProbeBus.SwCan && s.Reply.Responded);
        var verdict = (hs, sw) switch
        {
            (true, true) => BcmBusVerdict.Both,
            (true, false) => BcmBusVerdict.HsOnly,
            (false, true) => BcmBusVerdict.SwOnly,
            _ => BcmBusVerdict.Neither,
        };

        string? vin = steps
            .Where(s => s.Label == "Read VIN" && s.Reply.IsPositive)
            .Select(s => DecodeVin(s.Reply.Payload))
            .FirstOrDefault(v => v != null);

        return new BcmBusProbeResult
        {
            Steps = steps,
            HsResponded = hs,
            SwResponded = sw,
            Verdict = verdict,
            Vin = vin,
            Summary = Describe(verdict, vin),
        };
    }

    private async Task<BcmProbeStep> SendWithSettleRetryAsync(ProbeBus bus, string label, byte[] payload, CancellationToken ct)
    {
        var reply = await _send(bus, payload, ct);
        if (reply.Responded)
            return new BcmProbeStep(bus, label, payload, reply, 1);

        await _delay(_settleMs, ct);
        reply = await _send(bus, payload, ct);
        return new BcmProbeStep(bus, label, payload, reply, 2);
    }

    private async Task<BcmProbeStep> SendOnceAsync(ProbeBus bus, string label, byte[] payload, CancellationToken ct)
        => new(bus, label, payload, await _send(bus, payload, ct), 1);

    /// <summary>
    /// Pulls the VIN out of a GMLAN <c>5A 90 ...</c> reply. Keeps printable ASCII
    /// only; returns null unless at least 11 characters are left (a full VIN is 17).
    /// </summary>
    public static string? DecodeVin(byte[] payload)
    {
        if (payload == null || payload.Length < 3 || payload[0] != 0x5A || payload[1] != 0x90)
            return null;
        var chars = payload.Skip(2).Where(b => b >= 0x20 && b <= 0x7E).Select(b => (char)b).ToArray();
        var vin = new string(chars).Trim();
        return vin.Length >= 11 ? vin : null;
    }

    public static string Describe(BcmBusVerdict verdict, string? vin)
    {
        string text = verdict switch
        {
            BcmBusVerdict.Both => "BCM answers diagnostics on BOTH HS-CAN and SWCAN.",
            BcmBusVerdict.HsOnly => "BCM answers diagnostics on HS-CAN only (no reply on SWCAN).",
            BcmBusVerdict.SwOnly => "BCM answers diagnostics on SWCAN only. It still gateways HS traffic, but takes diagnostic requests on pin 1.",
            _ => "BCM did not answer on either bus. Check ignition is ON, try HV SWCAN Wakeup, then run the probe again.",
        };
        return vin != null ? $"{text} VIN: {vin}" : text;
    }

    public static string BusLabel(ProbeBus bus) => bus == ProbeBus.HsCan ? "HS-CAN 500k" : "SWCAN 33.3k";
}
