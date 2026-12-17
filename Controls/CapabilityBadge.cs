using GTScan.Core.Engine;

namespace GTScan.Controls;

/// <summary>
/// A small coloured badge for a value's PDF §10 capability level (Observed / Verified / Inferred),
/// so a live value's trust is visible at a glance instead of plain text. Green = verified enough to
/// emit a value (§5.1); blue = family-verified; amber = inferred (shown, never trusted into a figure);
/// grey = unknown / unavailable. Reusable across every data screen so provenance renders the same way.
/// </summary>
public static class CapabilityBadge
{
    public static View For(CapabilityLevel capability, ValueSource source)
    {
        var (fill, stroke, text, label) = Style(capability, source);
        return new Border
        {
            BackgroundColor = Color.FromArgb(fill),
            Stroke = Color.FromArgb(stroke),
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
            Padding = new Thickness(6, 2),
            VerticalOptions = LayoutOptions.Center,
            Content = new Label
            {
                Text = label,
                TextColor = Color.FromArgb(text),
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
            },
        };
    }

    /// <summary>The badge label for a capability/source (e.g. "verified·dpid", "inferred", "n/a"),
    /// for screens that render provenance as a bound chip in a virtualized list instead of the View.</summary>
    public static string Text(CapabilityLevel capability, ValueSource source) => Style(capability, source).label;

    /// <summary>The badge text colour for a capability level (source-independent).</summary>
    public static Color Colour(CapabilityLevel capability) => Color.FromArgb(Style(capability, ValueSource.Broadcast).text);

    private static (string fill, string stroke, string text, string label) Style(CapabilityLevel c, ValueSource s)
    {
        string src = s switch
        {
            ValueSource.Broadcast => "bcast",
            ValueSource.VerifiedDpid => "dpid",
            ValueSource.VerifiedPidDid => "pid",
            _ => "",
        };
        return c switch
        {
            CapabilityLevel.Observed       => ("#0F2E1C", "#00C853", "#69F0AE", Join("observed", src)),
            CapabilityLevel.ExactVerified  => ("#0F2E1C", "#00C853", "#69F0AE", Join("verified", src)),
            CapabilityLevel.FamilyVerified => ("#0D2140", "#448AFF", "#82B1FF", Join("family", src)),
            CapabilityLevel.Inferred       => ("#3A2E0D", "#FFB300", "#FFD54F", "inferred"),
            CapabilityLevel.Unsupported    => ("#1A2130", "#5B6473", "#8A94A6", "n/a"),
            _                              => ("#1A2130", "#5B6473", "#8A94A6", "unknown"),
        };
    }

    private static string Join(string a, string b) => b.Length == 0 ? a : $"{a}·{b}";
}
