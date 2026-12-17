using System.Globalization;

namespace GTScan.Controls;

/// <summary>
/// ui2: the one PID search used wherever a PID is picked or a PID list is filtered (Unknown PIDs
/// logger, ECM data list / PID browser). A query matches a PID typed as "1140", "$1140" or "0x1140"
/// (or the start of one, "11"), or any part of the name or group, ignoring case.
/// </summary>
public static class PidSearch
{
    /// <summary>The query as hex digits when it looks like a PID ("$11", "0x1140"), else null.</summary>
    public static string? HexPart(string query)
    {
        string q = query.Trim();
        if (q.StartsWith('$')) q = q[1..];
        else if (q.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) q = q[2..];
        return q.Length is > 0 and <= 4 && q.All(Uri.IsHexDigit) ? q.ToUpperInvariant() : null;
    }

    public static bool Matches(string query, ushort pid, string name, string? group = null) =>
        Matches(query, pid.ToString("X4", CultureInfo.InvariantCulture), name, group);

    /// <summary><paramref name="pidText"/> may carry a "$" or a "M01 " prefix; only its hex digits are compared.</summary>
    public static bool Matches(string query, string pidText, string name, string? group = null)
    {
        string q = query.Trim();
        if (q.Length == 0) return true;
        if (HexPart(q) is { } hex)
        {
            string digits = new(pidText.Where(Uri.IsHexDigit).ToArray());
            if (digits.Contains(hex, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return name.Contains(q, StringComparison.OrdinalIgnoreCase)
            || (group?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
    }
}
