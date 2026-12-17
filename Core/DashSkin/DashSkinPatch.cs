using System.Globalization;

namespace GTScan.Core.DashSkin;

/// <summary>
/// Fits a DashCommand skin to the VE (E38 + 6L80) as it loads. The VE SS pack's lower Main dials were
/// "Oil Temp / Oil Pressure" and "Fuel Pressure / Fuel Flow Rate"; the E38 reports no oil temp and the
/// VE has no fuel-rail pressure sensor. So:
///   Oil Temp      → Trans Temp (6L80 fluid, °C, outer 0–160 scale)
///   Oil Pressure  → kept, inner scale relabelled 600–0 kPa
///   Fuel Pressure → Battery Volts (inner scale relabelled 18–6 V)
///   Fuel Flow     → kept (L/h, calculated from MAF)
/// Each needle's range is set to exactly its scale's labels, so it follows the right arc.
/// Only screens that have those labels are touched; other skins load unchanged.
/// </summary>
public static class DashSkinPatch
{
    public const string BatteryPid = "GM.VOLTS";

    public static void Apply(DashObject root)
    {
        var texts = new List<DashObject>();
        Walk(root, texts);
        bool oil = RenamePair(texts, "Oil", "Temp", "Trans", "Temp");
        bool fuel = RenamePair(texts, "Fuel", "Pressure", "Battery", "Volts");
        if (!oil && !fuel) return;

        Visit(root, o =>
        {
            if (o.Type == 301)
            {
                float v0 = o.F("label_start_range"), v1 = o.F("label_end_range");
                if (fuel && v0 == 600 && v1 == 0) SetRange(o, "label_start_range", "label_end_range", 18, 6);
                else if (oil && v0 == 160 && v1 == 0) SetRange(o, "label_start_range", "label_end_range", 600, 0);
            }
            foreach (var p in o.Props.Descendants("pid").ToList())
            {
                if (fuel && p.Value == "SAE.FRP")
                {
                    p.Value = BatteryPid;
                    if (o.Type == 302 && o.Props.Element("text_string") is { } ts && ts.Value == "%.0f") ts.Value = "%.1f";
                }
            }
            if (o.Type == 303 && o.Text("needle_type") != "1")
            {
                switch (o.Pid)
                {
                    case "SAE.EOT" when oil: SetRange(o, "circular_range_start", "circular_range_end", 0, 160); break;
                    case "GM.ENGINE.EOP" when oil: SetRange(o, "circular_range_start", "circular_range_end", 600, 0); break;
                    case BatteryPid: SetRange(o, "circular_range_start", "circular_range_end", 18, 6); break;
                }
            }
        });
    }

    private static void Walk(DashObject o, List<DashObject> texts)
    {
        if (o.Type == 302) texts.Add(o);
        foreach (var c in o.Children) Walk(c, texts);
    }

    private static void Visit(DashObject o, Action<DashObject> f)
    {
        f(o);
        foreach (var c in o.Children) Visit(c, f);
    }

    // The skin writes two-line labels as two text objects one after the other ("Oil" then "Temp").
    private static bool RenamePair(List<DashObject> texts, string a, string b, string na, string nb)
    {
        for (int i = 0; i + 1 < texts.Count; i++)
        {
            var ta = texts[i].Props.Element("text_string");
            var tb = texts[i + 1].Props.Element("text_string");
            if (ta?.Value.Trim() == a && tb?.Value.Trim() == b)
            {
                ta.Value = na;
                tb.Value = nb;
                return true;
            }
        }
        return false;
    }

    private static void SetRange(DashObject o, string k0, string k1, float v0, float v1)
    {
        o.Props.SetElementValue(k0, v0.ToString("0.000000", CultureInfo.InvariantCulture));
        o.Props.SetElementValue(k1, v1.ToString("0.000000", CultureInfo.InvariantCulture));
    }
}
