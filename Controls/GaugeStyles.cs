using GTScan.Core.Diagnostics;
using GTScan.Models;

namespace GTScan.Controls;

/// <summary>
/// The gauge styles in one place: which are offered, how a retired style maps to a kept one, and
/// what each dial style turns on in <see cref="SfDialGauge"/> and <see cref="FaceGauge"/>. Used by
/// the Dashboard tiles, the Dashboard cluster and the Hub live gauge widget, so they can't drift apart.
/// </summary>
public static class GaugeStyles
{
    /// <summary>The six dial faces offered in the style picker (ui1).</summary>
    public static readonly (string Name, GaugeKind Kind)[] Faces =
    {
        ("Full dial (270°)", GaugeKind.Dial),
        ("Half arc (180°)", GaugeKind.Sweep),
        ("Segmented ring", GaugeKind.SegRing),
        ("Gradient ring (value / max)", GaugeKind.GradRing),
        ("Temperature bands", GaugeKind.TempBands),
        ("Twin needle (target / max)", GaugeKind.TwinNeedle),
    };

    /// <summary>Readouts that aren't dials, one level down in the picker.</summary>
    public static readonly (string Name, GaugeKind Kind)[] Readouts =
    {
        ("Horizontal bar", GaugeKind.Bar),
        ("Vertical bar / thermometer", GaugeKind.VBar),
        ("Digital", GaugeKind.Digital),
        ("Digital + bar", GaugeKind.DigitalBar),
        ("Graph", GaugeKind.Graph),
    };

    public const string MoreReadouts = "Bar, digital or graph…";

    /// <summary>Every style still offered, in picker order (the Dashboard cycles through these).</summary>
    public static readonly GaugeKind[] Offered = Faces.Concat(Readouts).Select(x => x.Kind).ToArray();

    /// <summary>A saved style mapped to the nearest one still offered (Ring, Classic and Led were retired in ui1).</summary>
    public static GaugeKind Normalize(GaugeKind kind) => kind switch
    {
        GaugeKind.Ring => GaugeKind.GradRing,
        GaugeKind.Classic => GaugeKind.TempBands,
        GaugeKind.Led => GaugeKind.SegRing,
        _ when !Enum.IsDefined(kind) => GaugeKind.Dial,
        _ => kind,
    };

    /// <summary>Drawn with the dial (SfDialGauge) template.</summary>
    public static bool IsDial(GaugeKind kind) => Normalize(kind) is GaugeKind.Dial or GaugeKind.SegRing or GaugeKind.GradRing
        or GaugeKind.TempBands or GaugeKind.TwinNeedle;

    public static bool ShowNeedle(GaugeKind k) => Normalize(k) is not (GaugeKind.SegRing or GaugeKind.GradRing);
    public static bool ShowBar(GaugeKind k) => Normalize(k) is not (GaugeKind.TempBands or GaugeKind.TwinNeedle);
    public static bool ShowScale(GaugeKind k) => Normalize(k) is GaugeKind.Dial or GaugeKind.TempBands or GaugeKind.TwinNeedle;
    public static int Segments(GaugeKind k) => Normalize(k) == GaugeKind.SegRing ? 24 : 0;
    public static bool BigReadout(GaugeKind k) => Normalize(k) is GaugeKind.SegRing or GaugeKind.GradRing;
    public static bool ShowBands(GaugeKind k) => Normalize(k) == GaugeKind.TempBands;
    public static bool ReadoutOfMax(GaugeKind k) => Normalize(k) == GaugeKind.GradRing;
    public static double ArcWidth(GaugeKind k) => Normalize(k) switch
    {
        GaugeKind.SegRing => 0.08,
        GaugeKind.GradRing => 0.13,
        GaugeKind.TempBands => 0.07,
        _ => 0.09,
    };

    /// <summary>
    /// The gradient ring always fills with a gradient: the reading's own scheme, or the shared
    /// limits' scheme, or Heat. The other styles keep the tile's colour choice.
    /// </summary>
    public static (GaugeColorMode Mode, GaugeScheme Scheme) Colours(GaugeKind kind, string key, GaugeScheme resolved)
    {
        if (Normalize(kind) != GaugeKind.GradRing || GaugeSchemes.ModeOf(resolved) == GaugeColorMode.Gradient)
            return (GaugeSchemes.ModeOf(resolved), resolved);
        var s = PidLimits.For(key)?.Scheme is { } ls && ls != GaugeScheme.Mono ? ls : GaugeScheme.Heat;
        return (GaugeColorMode.Gradient, s);
    }

    /// <summary>
    /// Twin needle: the reading the second needle shows. Commanded throttle against the throttle
    /// readings; everything else has no target PID in this app, so its second needle is the session max.
    /// </summary>
    public static string? TwinKey(string key) => key switch
    {
        LiveKeys.Tps or LiveKeys.RelThrottle or LiveKeys.AbsThrottleB => LiveKeys.DesiredThrottle,
        LiveKeys.App => LiveKeys.DesiredThrottle,
        _ => null,
    };

    /// <summary>Sets a dial's parts for a style.</summary>
    public static void Apply(SfDialGauge g, GaugeKind kind)
    {
        g.SweepAngle = Normalize(kind) == GaugeKind.Sweep ? 180 : 270;
        g.ShowNeedle = ShowNeedle(kind);
        g.ShowBar = ShowBar(kind);
        g.ShowScale = ShowScale(kind);
        g.Segments = Segments(kind);
        g.BigReadout = BigReadout(kind);
        g.ArcWidth = ArcWidth(kind);
        g.ShowBands = ShowBands(kind);
        g.ReadoutOfMax = ReadoutOfMax(kind);
    }
}
