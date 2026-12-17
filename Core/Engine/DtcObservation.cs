namespace GTScan.Core.Engine;

public enum DtcState
{
    CodesPresent,
    NoDtcsReported,
    CapturedNotDecoded,
    NoResponse,
    Incomplete,
    Negative,
    AsyncStream,
    UnsupportedDecoder,
    RequestPrecededCapture,
}

/// <summary>
/// DTC outcome. Bytes that were captured but not decoded are never reported as "no codes".
/// </summary>
public static class DtcObservation
{
    public static bool IsDtcService(byte service) => service is 0x03 or 0x07 or 0x0A or 0x19;

    public static DtcState FromExchange(byte service, byte[]? reply, TxState state)
    {
        if (!IsDtcService(service) && state != TxState.Orphan) return DtcState.UnsupportedDecoder;
        return state switch
        {
            TxState.Timeout => DtcState.NoResponse,
            TxState.Negative => DtcState.Negative,
            TxState.Orphan => DtcState.RequestPrecededCapture,
            TxState.ReassemblyError => DtcState.Incomplete,
            TxState.Open or TxState.Pending => DtcState.Incomplete,
            TxState.Stream => DtcState.AsyncStream,
            TxState.Success or TxState.Late => Parse(reply),
            _ => reply is { Length: > 0 } ? DtcState.CapturedNotDecoded : DtcState.Incomplete,
        };
    }

    public static DtcState Parse(byte[]? reply)
    {
        if (reply is not { Length: > 0 }) return DtcState.CapturedNotDecoded;
        byte sid = reply[0];
        if (sid is 0x43 or 0x47 or 0x4A)
        {
            // CAN (ISO 15765-4): the byte after the SID is the DTC count, then 2 bytes per code.
            // Added 10 Dec 2026: the real E38 "43 00" and the TCM's "4A 01 C1 00" (U0100) both came out
            // Incomplete under the old parity rule, which only fits the older layout with no count byte.
            if (reply.Length >= 2 && reply.Length == 2 + 2 * reply[1])
                return reply[1] == 0 ? DtcState.NoDtcsReported : DtcState.CodesPresent;
            int data = reply.Length - 1;
            if (data == 0) return DtcState.NoDtcsReported;
            if ((data % 2) != 0) return DtcState.Incomplete;
            return DtcState.CodesPresent;
        }
        if (sid == 0x59)
        {
            if (reply.Length < 3) return DtcState.Incomplete;
            int records = reply.Length - 3;
            if (records == 0) return DtcState.NoDtcsReported;
            if (records % 4 != 0) return DtcState.CapturedNotDecoded;
            return DtcState.CodesPresent;
        }
        return DtcState.UnsupportedDecoder;
    }
}
