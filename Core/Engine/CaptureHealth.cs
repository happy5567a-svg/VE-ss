namespace GTScan.Core.Engine;

public enum HealthLevel
{
    Healthy,
    Warning,
    Degraded,
}

public sealed class HealthInput
{
    public bool WriterFailed { get; init; }
    public long Overflows { get; init; }
    public long ReassemblyErrors { get; init; }
    public long Dropped { get; init; }
    public bool Stalled { get; init; }
    public long CaptureGaps { get; init; }

    /// <summary>True when the session was started on HS-CAN and SW-CAN was not selected.</summary>
    public bool HsOnly { get; init; }

    /// <summary>SW-CAN frames actually heard. Unused by <see cref="CaptureHealth.Evaluate"/>.</summary>
    public long SwFrames { get; init; }
}

/// <summary>
/// Health of the capture, not of the vehicle.
/// An intentional HS-CAN-only session is healthy when the HS capture itself is intact.
/// Missing SW-CAN frames are not a drop, a gap, a warning, or a degraded result.
/// </summary>
public static class CaptureHealth
{
    public static HealthLevel Evaluate(HealthInput input)
    {
        if (input.WriterFailed || input.Overflows > 0 || input.ReassemblyErrors > 0)
            return HealthLevel.Degraded;
        if (input.Dropped > 0 || input.Stalled || input.CaptureGaps > 0)
            return HealthLevel.Warning;
        return HealthLevel.Healthy;
    }

    public static string Label(HealthLevel level) => level switch
    {
        HealthLevel.Warning => "WARNING",
        HealthLevel.Degraded => "DEGRADED",
        _ => "HEALTHY",
    };
}
