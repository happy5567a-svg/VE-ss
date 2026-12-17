using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace GTScan.Core.DashSkin;

/// <summary>One object in a DashCommand dashboard (an "xdash_object").</summary>
public sealed class DashObject
{
    public int Type { get; init; }
    public XElement Props { get; init; } = new("xdash_object_properties");
    public List<DashObject> Children { get; } = new();

    /// <summary>True when this object, or anything under it, shows a live value (needles, readouts, conditions, buttons).</summary>
    public bool Dynamic { get; set; }

    public string? Text(string path) => Descend(path)?.Value;
    public float F(string path, float d = 0f) =>
        float.TryParse(Text(path), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : d;
    public bool Visible => Props.Element("visible")?.Value != "no";
    public string Pid => Props.Descendants("pid").FirstOrDefault()?.Value ?? "";

    private XElement? Descend(string path)
    {
        XElement? e = Props;
        foreach (var part in path.Split('/'))
        {
            e = e?.Element(part);
            if (e is null) return null;
        }
        return e;
    }
}

/// <summary>One screen (page) of a skin, with what its buttons do.</summary>
public sealed class DashScreen
{
    public string Id { get; init; } = "";
    public DashObject Root { get; init; } = new();
    /// <summary>Button object id → screen it switches to (from the screen's .ini).</summary>
    public Dictionary<string, string> SwitchTargets { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Every action in the screen's .ini, by object id (buttons and the named actions they run).</summary>
    public Dictionary<string, DashAction> Actions { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Every value name the screen uses (for polling only what's on screen).</summary>
    public HashSet<string> Pids { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Reads a DashCommand skin (.dxls): a zip with dashcommand.ini, one .ini + .dxl per screen.
/// A .dxl is "PPEF" + "PPEC" chunks (zlib, ≤32 KB each) that together hold one XML tree, then a "PPEZ"
/// trailer. Images are inside the XML as base64 zlib RGBA. Read-only; also writes a .dxl back
/// (<see cref="EncodeDxl"/>) so an edited skin can go back to DashCommand.
/// </summary>
public sealed class DashSkinFile
{
    public string Title { get; private set; } = "";
    public string MainScreen { get; private set; } = "";
    public float AspectX { get; private set; } = 16f;
    public float AspectY { get; private set; } = 9f;
    public List<DashScreen> Screens { get; } = new();

    public DashScreen? Screen(string id) => Screens.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static DashSkinFile Load(Stream dxls)
    {
        using var zip = new ZipArchive(dxls, ZipArchiveMode.Read, leaveOpen: true);
        string ReadText(string name)
        {
            var e = zip.Entries.FirstOrDefault(x => x.FullName.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException($"{name} is missing from the skin.");
            using var r = new StreamReader(e.Open(), Encoding.UTF8);
            return r.ReadToEnd();
        }
        byte[] ReadBytes(string name)
        {
            var e = zip.Entries.FirstOrDefault(x => x.FullName.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException($"{name} is missing from the skin.");
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }

        var skin = new DashSkinFile();
        var ini = Ini.Parse(ReadText("dashcommand.ini"));
        var main = ini.Section("DashCommand");
        skin.Title = main.Get("Title") ?? "Dashboard";
        skin.MainScreen = main.Get("MainScreen") ?? "";
        if (float.TryParse(main.Get("DesiredAspectRatioX"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ax)) skin.AspectX = ax;
        if (float.TryParse(main.Get("DesiredAspectRatioY"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ay)) skin.AspectY = ay;

        foreach (var id in main.All("Screen"))
        {
            var sec = ini.Section(id);
            string dxl = sec.Get("DashboardFile") ?? id + ".dxl";
            string sini = sec.Get("IniFile") ?? id + ".ini";
            var xml = DecodeDxl(ReadBytes(dxl));
            var root = Parse(XDocument.Parse(xml).Root!);
            var screen = new DashScreen { Id = id, Root = root };
            try
            {
                var si = Ini.Parse(ReadText(sini));
                foreach (var s in si.Sections)
                {
                    if (s.Get("ObjectAction") == "SwitchScreen" && s.Get("ObjectId") is { } oid && s.Get("ActionTarget") is { } target)
                        screen.SwitchTargets[oid] = target;
                    if (s.Get("ObjectAction") is { Length: > 0 } act)
                    {
                        string aid = s.Get("ObjectId") is { Length: > 0 } x ? x : s.Name;
                        screen.Actions[aid] = new DashAction(aid, act, s.Get("ActionTarget") ?? "", s.Get("ActionValue") ?? "");
                    }
                }
            }
            catch (InvalidDataException) { /* a screen without an .ini just has no buttons */ }
            DashSkinPatch.Apply(root);            // VE: Trans Temp / Battery Volts instead of oil temp / fuel pressure
            CollectPids(root, screen.Pids);
            skin.Screens.Add(screen);
        }
        if (skin.MainScreen.Length == 0 && skin.Screens.Count > 0) skin.MainScreen = skin.Screens[0].Id;
        return skin;
    }

    // ---- .dxl container ---------------------------------------------------------------------------

    public static string DecodeDxl(byte[] d)
    {
        if (d.Length < 0x40 || Encoding.ASCII.GetString(d, 0, 4) != "PPEF")
            throw new InvalidDataException("Not a DashCommand dashboard (.dxl).");
        var all = new MemoryStream();
        int i = 0x40;
        while (i + 0x40 <= d.Length && Encoding.ASCII.GetString(d, i, 4) == "PPEC")
        {
            int csize = BitConverter.ToInt32(d, i + 12);
            if (csize < 0 || i + 0x40 + csize > d.Length) throw new InvalidDataException("Damaged .dxl chunk.");
            using (var z = new ZLibStream(new MemoryStream(d, i + 0x40, csize), CompressionMode.Decompress))
                z.CopyTo(all);
            i += 0x40 + csize;
        }
        return Encoding.UTF8.GetString(all.ToArray());
    }

    /// <summary>XML text → .dxl bytes, in the same layout DashCommand writes (32 KB zlib chunks).</summary>
    public static byte[] EncodeDxl(string xml)
    {
        var data = Encoding.UTF8.GetBytes(xml);
        var o = new MemoryStream();
        var hdr = new byte[0x40];
        Encoding.ASCII.GetBytes("PPEF").CopyTo(hdr, 0);
        hdr[4] = 2;
        o.Write(hdr);
        int count = 0;
        for (int p = 0; p < data.Length; p += 0x8000)
        {
            int n = Math.Min(0x8000, data.Length - p);
            var cm = new MemoryStream();
            using (var z = new ZLibStream(cm, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data, p, n);
            var c = cm.ToArray();
            var ch = new byte[0x40];
            Encoding.ASCII.GetBytes("PPEC").CopyTo(ch, 0);
            BitConverter.GetBytes((ushort)0x600).CopyTo(ch, 4);
            BitConverter.GetBytes(n).CopyTo(ch, 8);
            BitConverter.GetBytes(c.Length).CopyTo(ch, 12);
            o.Write(ch);
            o.Write(c);
            count++;
        }
        var tr = new byte[0x40];
        BitConverter.GetBytes(data.Length).CopyTo(tr, 0x30);
        BitConverter.GetBytes(count).CopyTo(tr, 0x38);
        Encoding.ASCII.GetBytes("PPEZ").CopyTo(tr, 0x3C);
        o.Write(tr);
        return o.ToArray();
    }

    // ---- object tree -------------------------------------------------------------------------------

    private static DashObject Parse(XElement tree)
    {
        var top = tree.Descendants("xdash_object").First();
        return ParseObject(top);
    }

    private static DashObject ParseObject(XElement e)
    {
        int.TryParse(e.Element("xdash_object_type")?.Value, out int t);
        var o = new DashObject { Type = t, Props = e.Element("xdash_object_properties") ?? new XElement("xdash_object_properties") };
        var kids = e.Element("xdash_object_children");
        if (kids is not null)
            foreach (var k in kids.Elements("xdash_object")) o.Children.Add(ParseObject(k));
        o.Dynamic = t is 303 or 304 or 305
                    || (t == 302 && o.Props.Element("use_obdii_value")?.Value == "yes")
                    || o.Children.Any(c => c.Dynamic);
        return o;
    }

    private static void CollectPids(DashObject o, HashSet<string> pids)
    {
        foreach (var p in o.Props.Descendants("pid")) if (p.Value.Length > 0) pids.Add(p.Value);
        foreach (var c in o.Children) CollectPids(c, pids);
    }

    // ---- tiny .ini reader --------------------------------------------------------------------------

    private sealed class Ini
    {
        public sealed class Sec
        {
            public string Name = "";
            public readonly List<(string K, string V)> Items = new();
            public string? Get(string k) => Items.FirstOrDefault(i => i.K.Equals(k, StringComparison.OrdinalIgnoreCase)).V;
            public IEnumerable<string> All(string k) => Items.Where(i => i.K.Equals(k, StringComparison.OrdinalIgnoreCase)).Select(i => i.V);
        }
        public readonly List<Sec> Sections = new();
        public Sec Section(string n) => Sections.FirstOrDefault(s => s.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) ?? new Sec { Name = n };

        public static Ini Parse(string text)
        {
            var ini = new Ini();
            Sec? cur = null;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim().TrimStart('﻿');
                if (line.Length == 0 || line[0] == ';') continue;
                if (line[0] == '[' && line.EndsWith(']')) { cur = new Sec { Name = line[1..^1] }; ini.Sections.Add(cur); continue; }
                int eq = line.IndexOf('=');
                if (eq <= 0 || cur is null) continue;
                cur.Items.Add((line[..eq].Trim(), line[(eq + 1)..].Trim()));
            }
            return ini;
        }
    }
}
