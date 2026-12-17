using GTScan.Core.Diagnostics;
using GTScan.Models;

namespace GTScan.Controls;

/// <summary>How a dial or bar is coloured: one accent colour, amber/red zones from the limits, or a scheme gradient.</summary>
public enum GaugeColorMode
{
    Zones,    // default: accent colour, amber and red zones from the limits (the step 2 look)
    Solid,    // accent colour only
    Gradient, // a three-colour scheme across the scale
}

/// <summary>
/// The named colour schemes for gauges, as stops along the scale (0 = min, 1 = max).
/// The same stops paint the gradient and give the needle/bar its colour at the current value.
/// </summary>
public static class GaugeSchemes
{
    private static readonly (double F, Color C)[] Throttle =
    {
        (0.00, Color.FromArgb("#B9F6CA")), (0.70, Color.FromArgb("#0B7A2B")), (0.95, Color.FromArgb("#FF1744")), (1.00, Color.FromArgb("#FF1744")),
    };
    private static readonly (double F, Color C)[] Heat =
    {
        (0.00, Color.FromArgb("#2F6BFF")), (0.50, Color.FromArgb("#00E676")), (1.00, Color.FromArgb("#FF1744")),
    };
    private static readonly (double F, Color C)[] Boost =
    {
        (0.00, Color.FromArgb("#2F6BFF")), (0.60, Color.FromArgb("#00E676")), (1.00, Color.FromArgb("#FF1744")),
    };
    private static readonly (double F, Color C)[] Voltage =
    {
        (0.00, Color.FromArgb("#FF1744")), (0.50, Color.FromArgb("#00E676")), (1.00, Color.FromArgb("#FF1744")),
    };

    /// <summary>The stops for a scheme; Mono/Zones/Auto have none (single accent colour).</summary>
    public static IReadOnlyList<(double F, Color C)> Stops(GaugeScheme scheme, Color accent) => scheme switch
    {
        GaugeScheme.Throttle => Throttle,
        GaugeScheme.Heat => Heat,
        GaugeScheme.Boost => Boost,
        GaugeScheme.Voltage => Voltage,
        _ => new[] { (0.0, accent), (1.0, accent) },
    };

    /// <summary>The scheme's colour at <paramref name="f"/> (0..1 of the scale).</summary>
    public static Color At(GaugeScheme scheme, double f, Color accent)
    {
        var stops = Stops(scheme, accent);
        f = Math.Clamp(f, 0, 1);
        for (int i = 1; i < stops.Count; i++)
        {
            if (f > stops[i].F) continue;
            var (f0, c0) = stops[i - 1];
            var (f1, c1) = stops[i];
            double t = f1 > f0 ? (f - f0) / (f1 - f0) : 0;
            return Color.FromRgba(
                c0.Red + (c1.Red - c0.Red) * t, c0.Green + (c1.Green - c0.Green) * t,
                c0.Blue + (c1.Blue - c0.Blue) * t, 1.0);
        }
        return stops[^1].C;
    }

    /// <summary>Sensible scheme for a sensor: throttle/pedal, temperatures, boost/MAP, voltage; else Zones.</summary>
    public static GaugeScheme AutoFor(string key) => key switch
    {
        LiveKeys.Tps or LiveKeys.RelThrottle or LiveKeys.AbsThrottleB or LiveKeys.DesiredThrottle or LiveKeys.App => GaugeScheme.Throttle,
        LiveKeys.Coolant or LiveKeys.TransTemp or LiveKeys.OilTemp or LiveKeys.Iat => GaugeScheme.Heat,
        LiveKeys.Map => GaugeScheme.Boost,
        LiveKeys.Volts => GaugeScheme.Voltage,
        _ => GaugeScheme.Zones,
    };

    /// <summary>The colour mode a scheme uses.</summary>
    public static GaugeColorMode ModeOf(GaugeScheme scheme) => scheme switch
    {
        GaugeScheme.Auto or GaugeScheme.Zones => GaugeColorMode.Zones,
        GaugeScheme.Mono => GaugeColorMode.Solid,
        _ => GaugeColorMode.Gradient,
    };
}
