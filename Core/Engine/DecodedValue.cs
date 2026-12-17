namespace GTScan.Core.Engine;

/// <summary>Where a decoded value came from, in the PDF §5.1 preference order.</summary>
public enum ValueSource
{
    /// <summary>A module-initiated broadcast frame (highest trust: no request needed).</summary>
    Broadcast,
    /// <summary>A verified DPID stream slot.</summary>
    VerifiedDpid,
    /// <summary>A verified single PID/DID read.</summary>
    VerifiedPidDid,
    /// <summary>No verified source: the value is not available (never guessed).</summary>
    Unavailable,
}

/// <summary>
/// An L4 decoded value with its provenance (PDF §16 L4/L7). Satisfies the §12.1 gate "no decoded
/// value without source and definition version": an available value always names its source, its
/// capability level and the definition version it was decoded with, and links back to the L3
/// exchange it came from. An unavailable value carries the reason, never a stand-in number.
/// </summary>
public sealed record DecodedValue
{
    public required string Signal { get; init; }
    public double? Value { get; init; }
    public string Unit { get; init; } = "";
    public ValueSource Source { get; init; } = ValueSource.Unavailable;
    public CapabilityLevel Capability { get; init; } = CapabilityLevel.Unknown;
    public string DefinitionVersion { get; init; } = "";
    /// <summary>Id of the L3 exchange this value was decoded from, or 0 for a pure broadcast.</summary>
    public long ExchangeId { get; init; }
    public string Note { get; init; } = "";

    public bool Available => Source != ValueSource.Unavailable && Value is not null;

    public static DecodedValue Unavailable(string signal, string reason) => new()
    {
        Signal = signal,
        Source = ValueSource.Unavailable,
        Capability = CapabilityLevel.Unknown,
        Note = reason,
    };
}
