namespace GTScan.Core.Engine;

/// <summary>
/// PDF §10 capability levels: how much is actually known about a signal's definition. This is the
/// difference between a number you can trust and a guess. Only the top three are "verified" enough
/// to turn bytes into a value; the rest must be shown as unavailable, never guessed into a figure.
/// </summary>
public enum CapabilityLevel
{
    /// <summary>Seen decoding correctly on this vehicle's own bus traffic.</summary>
    Observed,
    /// <summary>Verified against this module's exact software/calibration part.</summary>
    ExactVerified,
    /// <summary>Verified against the module family, not this exact software.</summary>
    FamilyVerified,
    /// <summary>Guessed from similar definitions. Not trusted to produce a value.</summary>
    Inferred,
    /// <summary>No reliable evidence.</summary>
    Unknown,
    /// <summary>Known not to apply to this module.</summary>
    Unsupported,
}

public static class CapabilityLevelExtensions
{
    /// <summary>
    /// Verified enough to emit a value from. PDF §5.1: never guess a formula — an Inferred,
    /// Unknown or Unsupported definition yields "unavailable", not a number.
    /// </summary>
    public static bool IsUsable(this CapabilityLevel c) =>
        c is CapabilityLevel.Observed or CapabilityLevel.ExactVerified or CapabilityLevel.FamilyVerified;
}
