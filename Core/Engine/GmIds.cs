namespace GTScan.Core.Engine;

/// <summary>GM 11-bit diagnostic ID layout. Same ranges the existing passive decoder uses.</summary>
public static class GmIds
{
    public static bool IsFunctional(uint id) => id is 0x7DF or 0x101;

    public static bool IsTester(uint id) =>
        id is >= 0x7E0 and <= 0x7E7 || id is >= 0x240 and <= 0x27F || IsFunctional(id);

    public static bool IsReply(uint id) =>
        id is >= 0x7E8 and <= 0x7EF || id is >= 0x640 and <= 0x67F;

    public static bool IsUudt(uint id) =>
        id is >= 0x5E8 and <= 0x5EF || id is >= 0x540 and <= 0x57F;

    public static uint RequestFor(uint replyId) => replyId >= 0x7E8 ? replyId - 8 : replyId - 0x400;

    public static uint ReplyFor(uint reqId) => reqId >= 0x7E0 ? reqId + 8 : reqId + 0x400;

    public static uint ModuleForUudt(uint id) => id >= 0x5E8 ? id - 0x5E8 + 0x7E0 : id - 0x540 + 0x240;
}
