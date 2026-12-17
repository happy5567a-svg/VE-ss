namespace GTScan.Core.Diagnostics;

/// <summary>
/// recs1: splits one DPID payload across the $2C DID list.
/// The width callback returns 1–7 when this module's catalogs or a $22
/// answer already gave the width, and 0 when they did not. Known DIDs keep their bytes
/// even when an earlier DID has no width. One unknown between known widths takes the
/// leftover bytes when that leftover is 1–7. Several unknowns that cannot be split stay
/// one raw span, labelled with every DID in it, so the frame is not abandoned at the first gap.
/// </summary>
public static class DpidFrameLayout
{
    public readonly record struct Piece(int Slot, ushort? Did, int Offset, int Length, bool Resolved, string Note);

    public static List<Piece> Pack(IReadOnlyList<ushort> dids, int payloadLength, Func<ushort, int> knownWidth)
    {
        var pieces = new List<Piece>();
        if (dids.Count == 0 || payloadLength <= 0) return pieces;

        int n = dids.Count;
        var w = new int[n];
        for (int index = 0; index < n; index++)
        {
            int k = knownWidth(dids[index]);
            w[index] = k is >= 1 and <= 7 ? k : 0;
        }
        for (int pass = 0; pass < n; pass++)
            if (!FillSingleGap(w, payloadLength)) break;

        int offset = 0;
        int i = 0;
        while (i < n && offset < payloadLength)
        {
            if (w[i] > 0)
            {
                if (offset + w[i] <= payloadLength)
                {
                    pieces.Add(new Piece(i, dids[i], offset, w[i], true, ""));
                    offset += w[i];
                    i++;
                    continue;
                }
                pieces.Add(Raw(dids, i, n, i, offset, payloadLength - offset));
                break;
            }

            int j = i;
            while (j < n && w[j] == 0) j++;
            bool tailKnown = j < n && AllKnown(w, j);
            int rawEnd = payloadLength;
            if (tailKnown)
            {
                int tail = 0;
                for (int k = j; k < n; k++) tail += w[k];
                if (payloadLength - tail >= offset) rawEnd = payloadLength - tail;
            }
            else if (j < n)
            {
                // A known DID sits in front of another unknown. Its offset is not determined.
                pieces.Add(Raw(dids, i, n, i, offset, payloadLength - offset));
                break;
            }

            int rawLen = rawEnd - offset;
            if (rawLen > 0)
                pieces.Add(Raw(dids, i, j, i, offset, rawLen));
            offset = rawEnd;
            i = j;
        }
        return pieces;
    }

    private static Piece Raw(IReadOnlyList<ushort> dids, int from, int to, int slot, int offset, int length)
    {
        if (to <= from) to = from + 1;
        var ids = new List<string>(to - from);
        for (int k = from; k < to && k < dids.Count; k++) ids.Add($"${dids[k]:X4}");
        string note = string.Join(" ", ids) + (ids.Count > 1
            ? ": byte widths not resolved"
            : ": byte width not in the catalog");
        return new Piece(slot, null, offset, length, false, note);
    }

    private static bool AllKnown(int[] w, int from)
    {
        for (int i = from; i < w.Length; i++)
            if (w[i] == 0) return false;
        return from < w.Length;
    }

    /// <summary>
    /// Gives the one unknown in a fully bounded gap the bytes the known DIDs did not use.
    /// A known run at the end is anchored there first, so an unknown in front of it still
    /// leaves those known DIDs their own widths.
    /// </summary>
    private static bool FillSingleGap(int[] w, int payload)
    {
        int n = w.Length;
        int suffix = n;
        int suffixBytes = 0;
        while (suffix > 0 && w[suffix - 1] > 0)
        {
            if (suffixBytes + w[suffix - 1] > payload) break;
            suffixBytes += w[suffix - 1];
            suffix--;
        }

        int unknown = 0;
        int only = -1;
        int used = 0;
        for (int i = 0; i < suffix; i++)
        {
            if (w[i] == 0) { unknown++; only = i; }
            else used += w[i];
        }
        if (unknown != 1) return false;
        int gap = payload - suffixBytes - used;
        if (gap is < 1 or > 7) return false;
        w[only] = gap;
        return true;
    }
}
