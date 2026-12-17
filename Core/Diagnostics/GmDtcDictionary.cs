using System.Globalization;

namespace GTScan.Core.Diagnostics;

/// <summary>
/// GM GMLAN fault code names (about 7,650), failure types (the FTB byte) and the status-byte
/// meaning, from the data tables inside GM's VCAP Interpreter 4.5.7.2 (Resources/Raw/gm_dtc.tsv).
/// Offline, read-only. The tables are GM-wide; where the app's own DtcDatabase already has a
/// description it is kept, and this fills the gaps (body, chassis and network codes mostly).
/// </summary>
public static class GmDtcDictionary
{
    private static Dictionary<string, string>? _names;
    private static Dictionary<byte, string>? _ftb;
    private static Task? _loading;
    private static readonly object Gate = new();

    public static bool Loaded => _names is not null;
    public static int Count => _names?.Count ?? 0;

    /// <summary>Loads the table once (from the app package). Safe to call many times.</summary>
    public static Task EnsureLoadedAsync()
    {
        lock (Gate)
            return _loading ??= Task.Run(LoadAsync);
    }

    private static async Task LoadAsync()
    {
        try
        {
            using var s = await FileSystem.OpenAppPackageFileAsync("gm_dtc.tsv").ConfigureAwait(false);
            using var r = new StreamReader(s);
            Parse(await r.ReadToEndAsync().ConfigureAwait(false));
        }
        catch
        {
            // Missing asset: leave the dictionaries empty; callers fall back to the app's own text.
            _ftb ??= new Dictionary<byte, string>();
            _names ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Parses the tsv text (exposed for tests and for loading from another source).</summary>
    public static void Parse(string text)
    {
        var names = new Dictionary<string, string>(8000, StringComparer.OrdinalIgnoreCase);
        var ftb = new Dictionary<byte, string>();
        string section = "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line[0] == '#')
            {
                if (line is "#dtc" or "#ftb") section = line;
                continue;
            }
            int tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            string key = line[..tab], val = line[(tab + 1)..];
            if (section == "#dtc") names[key] = val;
            else if (section == "#ftb" && byte.TryParse(key, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b)) ftb[b] = val;
        }
        _ftb = ftb;
        _names = names;
    }

    /// <summary>GM name for a code such as "P0171" or "B1000", or null.</summary>
    public static string? Name(string code) =>
        _names is not null && _names.TryGetValue(code.Trim(), out var v) ? v : null;

    /// <summary>Failure type (FTB) text, e.g. 0x02 → "Short to Ground"; null for 00 or unknown.</summary>
    public static string? FailureType(byte ftb) =>
        ftb != 0 && _ftb is not null && _ftb.TryGetValue(ftb, out var v) ? v : null;

    /// <summary>
    /// GMLAN DTC status byte → word, the exact rule GM's interpreter uses:
    /// bit 1 → Current; bits 5-6 = 10 or bits 2-3 = 10 → Pass and Fail; bit 4 → History;
    /// bits 5-6 = 01 or bits 2-3 = 01 → Not Run.
    /// </summary>
    public static string Status(byte s)
    {
        if ((s & 0x02) != 0) return "Current";
        if ((s & 0x60) == 0x40 || (s & 0x0C) == 0x08) return "Pass and Fail";
        if ((s & 0x10) != 0) return "History";
        if ((s & 0x60) == 0x20 || (s & 0x0C) == 0x04) return "Not Run";
        return "";
    }

    /// <summary>
    /// Text for a code: keeps <paramref name="existing"/> when it is a real description,
    /// otherwise the GM name; adds the failure type when given.
    /// </summary>
    public static string Describe(string code, string? existing, byte ftb = 0)
    {
        string text = IsReal(existing) ? existing! : Name(code) ?? existing ?? "";
        var ft = FailureType(ftb);
        if (ft is not null) text = text.Length == 0 ? ft : $"{text} — {ft}";
        return text;
    }

    /// <summary>True when the app's own description says something (not "unknown"/"not found"/blank).</summary>
    public static bool IsReal(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        var t = s.Trim();
        return !(t.Contains("unknown", StringComparison.OrdinalIgnoreCase)
              || t.Contains("not found", StringComparison.OrdinalIgnoreCase)
              || t.Contains("not in database", StringComparison.OrdinalIgnoreCase)
              || t.Contains("no description", StringComparison.OrdinalIgnoreCase)
              || t.Equals("manufacturer specific", StringComparison.OrdinalIgnoreCase)
              || t.Equals("manufacturer-specific", StringComparison.OrdinalIgnoreCase)
              || t == "-" || t == "?");
    }

    /// <summary>"P0171" from the two raw DTC bytes (SAE letter from the top two bits).</summary>
    public static string Code(byte hi, byte lo)
    {
        char letter = "PCBU"[hi >> 6];
        return $"{letter}{(hi >> 4) & 3}{hi & 0x0F:X}{lo:X2}";
    }
}
