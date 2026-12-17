namespace GTScan.Controls;

/// <summary>
/// Colour scales for map heat grids, 3D surfaces and the hex editor's heat colours.
/// The picked scheme is remembered (one choice for every map). Diverging is for B−A
/// compares: blue below zero, near-black at zero, red above.
/// </summary>
public static class HeatSchemes
{
    private const string PrefKey = "maps.heatScheme";

    private static readonly (string Name, (double R, double G, double B)[] Stops)[] All =
    {
        ("Classic", P((20.0, 40.0, 130.0), (0, 200, 230), (40, 200, 90), (255, 179, 0), (220, 38, 38))),
        ("Thermal", P((0.0, 0.0, 4.0), (87, 16, 110), (188, 55, 84), (249, 142, 9), (252, 255, 164))),
        ("Green-amber-red", P((0.0, 160.0, 70.0), (140, 210, 60), (255, 200, 0), (255, 120, 0), (220, 30, 30))),
        ("Viridis", P((68.0, 1.0, 84.0), (59, 82, 139), (33, 145, 140), (94, 201, 98), (253, 231, 37))),
        ("Ocean", P((5.0, 20.0, 60.0), (10, 80, 150), (20, 160, 200), (120, 220, 230), (230, 250, 255))),
        ("Greyscale", P((25.0, 25.0, 25.0), (235.0, 235.0, 235.0))),
    };

    private static readonly (double R, double G, double B)[] DivergingStops =
        P((40, 110, 255), (30, 60, 140), (28, 28, 32), (150, 40, 40), (255, 60, 60));

    private static (double R, double G, double B)[] P(params (double R, double G, double B)[] stops) => stops;

    public static string[] Names { get; } = All.Select(s => s.Name).ToArray();

    /// <summary>The remembered scheme (Classic until one is picked).</summary>
    public static string Current
    {
        get
        {
            try
            {
                string s = Preferences.Default.Get(PrefKey, Names[0]);
                return Names.Contains(s) ? s : Names[0];
            }
            catch { return Names[0]; }
        }
        set { try { Preferences.Default.Set(PrefKey, value); } catch { /* a convenience */ } }
    }

    /// <summary>Colour at <paramref name="t"/> (0 = lowest, 1 = highest) on the named scheme.</summary>
    public static Color At(string scheme, double t)
    {
        var stops = All.FirstOrDefault(s => s.Name == scheme).Stops ?? All[0].Stops;
        return Lerp(stops, t);
    }

    /// <summary>Diverging colour for <paramref name="t"/> from −1 (most below) through 0 to +1.</summary>
    public static Color Diverging(double t) => Lerp(DivergingStops, (Math.Clamp(t, -1, 1) + 1) / 2);

    /// <summary>A mapper from value to colour over [min, max] on the named scheme.</summary>
    public static Func<double, Color> Mapper(string scheme, double min, double max)
    {
        double range = Math.Max(1e-9, max - min);
        return v => At(scheme, (v - min) / range);
    }

    /// <summary>A diverging mapper symmetric about zero (the largest |value| is full colour).</summary>
    public static Func<double, Color> DivergingMapper(IEnumerable<double> values)
    {
        double m = Math.Max(1e-9, values.Select(Math.Abs).DefaultIfEmpty(0).Max());
        return v => Diverging(v / m);
    }

    /// <summary>Black text on light fills, white on dark ones.</summary>
    public static Color TextOn(Color fill) =>
        0.299 * fill.Red + 0.587 * fill.Green + 0.114 * fill.Blue > 0.55 ? Colors.Black : Colors.White;

    private static Color Lerp((double R, double G, double B)[] stops, double t)
    {
        if (double.IsNaN(t)) t = 0;
        t = Math.Clamp(t, 0, 1) * (stops.Length - 1);
        int i = Math.Min((int)t, stops.Length - 2);
        double f = t - i;
        var (a, z) = (stops[i], stops[i + 1]);
        return Color.FromRgb((int)(a.R + (z.R - a.R) * f), (int)(a.G + (z.G - a.G) * f), (int)(a.B + (z.B - a.B) * f));
    }
}
