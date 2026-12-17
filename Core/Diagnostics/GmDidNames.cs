using System.Globalization;
using System.Text;

namespace GTScan.Core.Diagnostics;

/// <summary>How a $1A identifier's bytes are shown (GM's VCAP capture types).</summary>
public enum DidValueType { Hex, Decimal, Ascii, Part, Dynamic }

/// <summary>One $1A identifier: short GM tag, readable name, and how to show its value.</summary>
public sealed record GmDid(byte Id, string Tag, string Name, DidValueType Type);

/// <summary>
/// Names and value types for GMLAN $1A identifiers (GMW3110), from the data tables in GM's
/// VCAP Interpreter and the vehicle-capture recipe. Read-only lookups; no bus traffic.
/// </summary>
public static class GmDidNames
{
    private static readonly Dictionary<byte, GmDid> Known = Build();

    private static Dictionary<byte, GmDid> Build()
    {
        var d = new Dictionary<byte, GmDid>();
        void Add(byte id, string tag, string name, DidValueType t) => d[id] = new GmDid(id, tag, name, t);

        // Names from the interpreter's DID table.
        Add(0x27, "SCI", "Software compatibility identifier", DidValueType.Hex);
        Add(0x90, "VIN", "Vehicle identification number", DidValueType.Ascii);
        Add(0x92, "SYSSUPPID", "System supplier ID", DidValueType.Ascii);
        Add(0x95, "SVN", "Software version number", DidValueType.Decimal);
        Add(0x97, "SNOET", "System name or engine type", DidValueType.Ascii);
        Add(0x98, "RSCOTSN", "Repair shop code or tester serial", DidValueType.Ascii);
        Add(0x99, "PD", "Programming date", DidValueType.Hex);
        Add(0x9A, "DDI", "Diagnostic data identifier", DidValueType.Hex);
        Add(0x9B, "CCI", "Configuration compatibility identifier", DidValueType.Decimal);
        Add(0xA0, "MEC", "Manufacturer's enable counter", DidValueType.Hex);
        Add(0xB0, "ECUADDR", "ECU diagnostic address", DidValueType.Hex);
        Add(0xB2, "GMMD", "GM manufacturing data", DidValueType.Decimal);
        Add(0xB4, "MTC", "Manufacturing traceability characters", DidValueType.Ascii);
        Add(0xB5, "GMBC", "GM broadcast code", DidValueType.Ascii);
        Add(0xC0, "BSPN", "Boot software part number", DidValueType.Part);
        for (int i = 1; i <= 10; i++)
            Add((byte)(0xC0 + i), $"SWMI {i}", $"Software module {i}", DidValueType.Part);
        Add(0xCB, "EMPN", "End model part number", DidValueType.Part);
        Add(0xCC, "BMPN", "Base model part number", DidValueType.Part);
        Add(0xDD, "", "Dynamic data", DidValueType.Dynamic);

        // Value types from the capture recipe for IDs the table doesn't name.
        foreach (byte id in new byte[] { 0x08, 0x28, 0x9D, 0x9E, 0xD0, 0xD1, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA, 0xDB, 0xDC })
            d.TryAdd(id, new GmDid(id, "", $"ID ${id:X2}", DidValueType.Ascii));
        d.TryAdd(0x9C, new GmDid(0x9C, "", "ID $9C", DidValueType.Part));
        return d;
    }

    /// <summary>The $1A IDs GM's vehicle capture asks every module for, in capture order.</summary>
    public static readonly byte[] CaptureAll =
    {
        0x02, 0x08, 0x0E, 0x18, 0x24, 0x25, 0x27, 0x29, 0x2B, 0x2D, 0x2E, 0x3D, 0x3E, 0x3F, 0x40, 0x45, 0x4B,
        0x58, 0x59, 0x5F, 0x60, 0x61, 0x62, 0x63, 0x6D, 0x6F, 0x99, 0x9A, 0x9E, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4,
        0xA5, 0xA6, 0xA7, 0xA8, 0xB9, 0xBF, 0xDE, 0xDF,
        0x95, 0x9B, 0xB2,
        0x28, 0x90, 0x92, 0x97, 0x98, 0x9D, 0xB4, 0xB5, 0xD0, 0xD1, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA, 0xDB, 0xDC,
        0x9C, 0xC0, 0xC1, 0xC2, 0xC3, 0xC4, 0xC5, 0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xCB, 0xCC,
        0xB0,
    };

    /// <summary>The identity subset (quick capture): VIN, part numbers, software modules, dates.</summary>
    public static readonly byte[] CaptureQuick =
        { 0xB0, 0x90, 0x92, 0x95, 0x97, 0x98, 0x99, 0xB4, 0xC0, 0xC1, 0xC2, 0xC3, 0xC4, 0xC5, 0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xCB, 0xCC };

    public static GmDid? Get(byte id) => Known.TryGetValue(id, out var d) ? d : null;

    public static string Name(byte id) => Get(id)?.Name ?? $"ID ${id:X2}";

    public static DidValueType TypeOf(byte id) => Get(id)?.Type ?? DidValueType.Hex;

    /// <summary>
    /// Value as shown to a person: part numbers as 8-digit decimals (4 bytes big-endian), text as
    /// text, the programming date as yyyy-mm-dd, decimals as numbers, anything else as hex.
    /// </summary>
    public static string Format(byte id, ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return "(empty)";
        var t = TypeOf(id);
        if (id == 0x99 && data.Length == 4)
            return $"{data[0]:X2}{data[1]:X2}-{data[2]:X2}-{data[3]:X2}";       // BCD yyyymmdd
        switch (t)
        {
            case DidValueType.Part when data.Length >= 4:
            {
                var parts = new List<string>();
                for (int i = 0; i + 4 <= data.Length; i += 4)
                    parts.Add(((uint)(data[i] << 24 | data[i + 1] << 16 | data[i + 2] << 8 | data[i + 3])).ToString(CultureInfo.InvariantCulture));
                return string.Join(", ", parts);
            }
            case DidValueType.Ascii:
                return Ascii(data);
            case DidValueType.Decimal when data.Length <= 8:
            {
                ulong v = 0;
                foreach (var b in data) v = v << 8 | b;
                return v.ToString(CultureInfo.InvariantCulture);
            }
        }
        return Hex(data);
    }

    /// <summary>The vcap "Type" attribute for this ID (hex, decimal, ascii, part).</summary>
    public static string VcapType(byte id) => TypeOf(id) switch
    {
        DidValueType.Part => "part",
        DidValueType.Ascii => "ascii",
        DidValueType.Decimal => "decimal",
        _ => "hex",
    };

    public static string Ascii(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder(data.Length);
        foreach (var b in data) sb.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
        return sb.ToString().TrimEnd();
    }

    public static string Hex(ReadOnlySpan<byte> data) => Convert.ToHexString(data);

    /// <summary>GM diagnostic address (the $1A B0 reply) → module name. GM-wide list; Holden VE matches it.</summary>
    public static string ModuleName(byte address) => address switch
    {
        0x11 => "Engine control module (ECM)",
        0x13 => "Fuel system control module",
        0x17 => "Powertrain interface module",
        0x18 => "Transmission control module (TCM)",
        0x20 => "Tyre pressure monitor",
        0x21 => "Adaptive cruise",
        0x28 => "Brake control module (EBCM)",
        0x2B => "Electric park brake",
        0x31 => "Power steering (EPS)",
        0x38 => "Suspension control",
        0x40 => "Body control module (BCM)",
        0x58 => "Airbag module (SDM)",
        0x60 => "Instrument cluster (IPC)",
        0x61 => "Park assist",
        0x66 => "Intrusion sensor",
        0x72 => "Headlamp control",
        0x80 => "Radio",
        0x8F => "Display / HMI",
        0x97 => "Telematics",
        0x99 => "Climate control (HVAC)",
        0xC1 => "Keyless entry",
        0xC2 => "Steering column lock",
        _ => $"Module ${address:X2}",
    };
}
