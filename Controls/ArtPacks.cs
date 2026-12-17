namespace GTScan.Controls;

/// <summary>
/// The picture sets under Resources/Raw/badges: "illustrated" (the original full-colour art) and the
/// "pixel" and "neon" packs. Settings → Icon style picks one; a name the chosen pack has no picture for
/// uses its stand-in from the same pack, then the illustrated picture, so a tile never shows a blank.
/// </summary>
public static class ArtPacks
{
    private static readonly HashSet<string> Illustrated = new()
    {
        "bcm", "bin_folders", "climate_panel", "cluster_v8_red", "data_logger", "dtc_rpm", "ebcm", "ecm", "engine_308",
        "engine_twinturbo", "fueling_tables", "head_unit", "hvac", "ipc", "log_analysis", "obd_tech2", "performance_maps",
        "pid_data", "radio_classic", "rfa", "tcm", "tdm", "timing_maps",
    };

    private static readonly HashSet<string> Pixel = new() { "battery", "bin_file", "bin_tools", "calculator", "canbus", "diagnostics", "disassembler", "dpids", "ecu_flash", "engine", "flashing", "hex_editor", "maintenance", "maps", "network", "network_map", "power", "programming", "security", "seed_key", "services", "shield", "toolbox", "transmission", "workshop" };

    private static readonly HashSet<string> Neon = new() { "actuator", "battery", "bcm", "bin_tools", "calculator", "canbus", "chip", "cluster", "diagnostics", "dpids", "dtc", "ebcm", "ecm", "eeprom", "flash_chip", "flashing", "hex_editor", "hvac", "immo_key", "immobilizer", "ipc", "j2534", "kernel", "live_data", "logger", "maintenance", "maps", "monitor", "network", "programming", "rfa", "scan_tool", "sdm", "security", "seed_key", "services", "settings", "srs", "tcm", "tdm", "terminal", "toolbox", "transmission", "workshop" };

    // Original names → the closest picture in each pack.
    private static readonly Dictionary<string, string> PixelAlias = new()
    {
        ["obd_tech2"] = "diagnostics", ["ecm"] = "programming", ["dtc_rpm"] = "diagnostics", ["pid_data"] = "dpids",
        ["engine_308"] = "engine", ["engine_twinturbo"] = "battery", ["log_analysis"] = "maps", ["data_logger"] = "canbus",
        ["bin_folders"] = "bin_tools", ["performance_maps"] = "maps", ["fueling_tables"] = "maps", ["timing_maps"] = "calculator",
        ["tdm"] = "security", ["rfa"] = "seed_key", ["bcm"] = "network_map", ["ebcm"] = "services", ["tcm"] = "transmission",
        ["ipc"] = "network", ["cluster_v8_red"] = "power", ["actuator"] = "services", ["terminal"] = "canbus",
        ["chip"] = "disassembler", ["kernel"] = "disassembler", ["immobilizer"] = "seed_key", ["live_data"] = "dpids",
        ["monitor"] = "canbus", ["scan_tool"] = "diagnostics", ["settings"] = "toolbox", ["dtc"] = "diagnostics",
        ["eeprom"] = "bin_file", ["j2534"] = "flashing",
    };

    private static readonly Dictionary<string, string> NeonAlias = new()
    {
        ["obd_tech2"] = "scan_tool", ["dtc_rpm"] = "dtc", ["pid_data"] = "live_data", ["engine_308"] = "diagnostics",
        ["engine_twinturbo"] = "battery", ["cluster_v8_red"] = "cluster", ["log_analysis"] = "monitor", ["data_logger"] = "logger",
        ["bin_folders"] = "bin_tools", ["performance_maps"] = "maps", ["fueling_tables"] = "maps", ["timing_maps"] = "calculator",
        ["climate_panel"] = "hvac", ["disassembler"] = "chip", ["engine"] = "diagnostics", ["power"] = "battery",
        ["bin_file"] = "eeprom", ["network_map"] = "network", ["shield"] = "security", ["ecu_flash"] = "flashing",
        ["head_unit"] = "hvac", ["radio_classic"] = "hvac",
    };

    // New names → an original picture, for the Illustrated style.
    private static readonly Dictionary<string, string> IllustratedAlias = new()
    {
        ["hex_editor"] = "performance_maps", ["disassembler"] = "ecm", ["programming"] = "ecm", ["seed_key"] = "tdm",
        ["services"] = "ecm", ["battery"] = "engine_twinturbo", ["network"] = "ipc", ["bin_tools"] = "bin_folders",
        ["actuator"] = "ebcm", ["terminal"] = "obd_tech2", ["transmission"] = "tcm", ["maps"] = "performance_maps",
        // home2: launcher tools
        ["canbus"] = "data_logger", ["settings"] = "obd_tech2", ["toolbox"] = "bin_folders", ["monitor"] = "log_analysis",
    };

    /// <summary>"pixel", "neon" or "illustrated", from Settings → Icon style.</summary>
    public static string Current => GTScan.Services.AppSettings.IconStyle switch
    {
        "Pixel art" => "pixel",
        "Neon" => "neon",
        _ => "illustrated",
    };

    /// <summary>The picture for <paramref name="name"/> in the chosen pack, as a path under badges/ ("neon/ecm.png").</summary>
    public static string Resolve(string name) => Resolve(name, Current);

    /// <summary>home3: every picture in every pack, as "pack:name" (the launcher's picture chooser).</summary>
    public static IReadOnlyList<(string Pack, string Title, IReadOnlyList<string> Names)> AllPictures => new List<(string, string, IReadOnlyList<string>)>
    {
        ("illustrated", "Illustrated", Illustrated.OrderBy(x => x).Select(x => "illustrated:" + x).ToList()),
        ("pixel", "Pixel art", Pixel.OrderBy(x => x).Select(x => "pixel:" + x).ToList()),
        ("neon", "Neon", Neon.OrderBy(x => x).Select(x => "neon:" + x).ToList()),
    };

    public static string Resolve(string name, string pack)
    {
        // home3: "pack:name" is that pack's picture whatever Icon style is chosen.
        int colon = name.IndexOf(':');
        if (colon > 0)
        {
            pack = name[..colon].Trim();
            name = name[(colon + 1)..];
        }
        string bare = Path.GetFileNameWithoutExtension(name.Trim());
        var (set, alias) = pack switch
        {
            "pixel" => (Pixel, PixelAlias),
            "neon" => (Neon, NeonAlias),
            _ => ((HashSet<string>?)null, (Dictionary<string, string>?)null),
        };
        if (set is not null)
        {
            if (set.Contains(bare)) return $"{pack}/{bare}.png";
            if (alias!.TryGetValue(bare, out var a) && set.Contains(a)) return $"{pack}/{a}.png";
        }
        if (Illustrated.Contains(bare)) return $"illustrated/{bare}.png";
        // icons1: Illustrated (and Icon pack / Automotive / Drawn, which have no home-screen art of their own):
        // a name the illustrated set lacks uses the pixel picture of that name (programming, services = the OBD
        // connector, hex editor, disassembler, network, battery, key) instead of repeating ecm / performance_maps.
        if (Pixel.Contains(bare)) return $"pixel/{bare}.png";
        if (IllustratedAlias.TryGetValue(bare, out var i)) return $"illustrated/{i}.png";
        return $"illustrated/{bare}.png";
    }
}
