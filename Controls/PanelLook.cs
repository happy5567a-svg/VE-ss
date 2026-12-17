using Microsoft.Maui.Controls.Shapes;
using GTScan.Models;

namespace GTScan.Controls;

/// <summary>
/// look1 (8 Dec 2026): the rich-black panel look used by the AFM live panel and the Health Check, with the
/// user's own accent, card edge colour, edge thickness, corners, glow and background (Settings ▸ Appearance,
/// <see cref="Pages.AppearancePage"/>). Values are read when a page is built, so a change shows next time a page opens.
/// Amber and red stay fixed: they only ever mean "watch" and "fault".
/// </summary>
public static class PanelLook
{
    public static readonly (string Name, string Hex)[] Accents =
    {
        ("Silver", "#D8DEE0"), ("Rich red", "#C8102E"), ("Shiny blue", "#2F6BDF"),
        ("Green", "#7FD69B"), ("Cyan", "#7CC4E8"), ("Amber", "#E0B252"),
    };

    public static readonly (string Name, string Hex)[] Edges =
    {
        ("Charcoal", "#262626"), ("Dark red", "#5A1018"), ("Dark blue", "#1B3570"),
        ("Grey", "#3A3A3A"), ("Steel", "#2B3A4A"),
    };

    /// <summary>Background name, page colour, card colour.</summary>
    public static readonly (string Name, string Page, string Card)[] Backgrounds =
    {
        ("Rich black", "#050505", "#0C0C0C"),
        ("Midnight blue", "#050A16", "#0A1222"),
        ("Oxblood", "#0E0405", "#170809"),
    };

    public static readonly (string Name, int Px)[] Thicknesses = { ("None", 0), ("Thin", 1), ("Medium", 2), ("Bold", 3) };
    public static readonly (string Name, int Px)[] Corners = { ("Square", 2), ("Soft", 14), ("Round", 22) };

    private const string Prefix = "look.";
    private static string Get(string key, string fallback) => Preferences.Default.Get(Prefix + key, fallback);
    private static int Get(string key, int fallback) => Preferences.Default.Get(Prefix + key, fallback);

    public static string AccentHex { get => Get("accent", Accents[0].Hex); set => Preferences.Default.Set(Prefix + "accent", value); }
    public static string EdgeHex { get => Get("edge", Edges[0].Hex); set => Preferences.Default.Set(Prefix + "edge", value); }
    public static int EdgeWidth { get => Get("edgeWidth", 1); set => Preferences.Default.Set(Prefix + "edgeWidth", value); }
    public static int Radius { get => Get("radius", 14); set => Preferences.Default.Set(Prefix + "radius", value); }
    public static bool Glow { get => Preferences.Default.Get(Prefix + "glow", false); set => Preferences.Default.Set(Prefix + "glow", value); }
    public static string BackgroundName { get => Get("background", Backgrounds[0].Name); set => Preferences.Default.Set(Prefix + "background", value); }

    public static void Reset()
    {
        foreach (var k in new[] { "accent", "edge", "edgeWidth", "radius", "glow", "background" })
            Preferences.Default.Remove(Prefix + k);
    }

    private static (string Name, string Page, string Card) Bgs =>
        Backgrounds.FirstOrDefault(b => b.Name == BackgroundName) is { Name: not null } b ? b : Backgrounds[0];

    public static Color Accent => Safe(AccentHex, Accents[0].Hex);
    public static Color Edge => Safe(EdgeHex, Edges[0].Hex);
    public static Color Page => Safe(Bgs.Page, "#050505");
    public static Color CardBg => Safe(Bgs.Card, "#0C0C0C");
    public static Color Tile => Color.FromArgb("#141414");
    public static Color Divider => Color.FromArgb("#1E1E1E");
    public static Color Text => Color.FromArgb("#EDEDED");
    public static Color Muted => Color.FromArgb("#8A8A8A");
    public static Color Watch => Color.FromArgb("#E0B252");
    public static Color Fault => Color.FromArgb("#EF8A80");

    private static Color Safe(string hex, string fallback)
    {
        try { return Color.FromArgb(hex); } catch { return Color.FromArgb(fallback); }
    }

    /// <summary>A card in the user's edge colour, thickness, corners and (optionally) glow.</summary>
    public static Border Card(View content, double pad = 16) => new()
    {
        BackgroundColor = CardBg,
        Stroke = new SolidColorBrush(Edge),
        StrokeThickness = EdgeWidth,
        StrokeShape = new RoundRectangle { CornerRadius = Radius },
        Padding = new Thickness(pad),
        Content = content,
        Shadow = Glow ? new Shadow { Brush = new SolidColorBrush(Accent), Radius = 18, Opacity = 0.45f, Offset = new Point(0, 0) } : null,
    };

    public static Label Caption(string text) => new()
    {
        Text = text.ToUpperInvariant(), FontSize = 11, CharacterSpacing = 1.2, TextColor = Muted,
    };

    public static Label Body(string text, double size = 14) => new()
    {
        Text = text, FontSize = size, TextColor = Text, LineBreakMode = LineBreakMode.WordWrap,
    };

    public static Label Note(string text) => new()
    {
        Text = text, FontSize = 12, TextColor = Muted, LineBreakMode = LineBreakMode.WordWrap,
    };

    /// <summary>Live values: monospace, for the terminal feel.</summary>
    public static Label Value(string text = "--", double size = 14, Color? color = null) => new()
    {
        Text = text, FontSize = size, FontFamily = UiKit.MonoFont, TextColor = color ?? Text,
    };

    public static Label Big(string text = "--") => new()
    {
        Text = text, FontSize = 44, FontFamily = UiKit.MonoFont, FontAttributes = FontAttributes.Bold, CharacterSpacing = 2,
        TextColor = Accent,
        Shadow = Glow ? new Shadow { Brush = new SolidColorBrush(Accent), Radius = 14, Opacity = 0.6f, Offset = new Point(0, 0) } : null,
    };

    public enum Status { Info, Ok, Watch, Fault }

    public static Color StatusColor(Status s) => s switch
    {
        Status.Watch => Watch,
        Status.Fault => Fault,
        _ => Muted,
    };

    /// <summary>A word and a shape as well as a colour, so status never depends on colour alone.</summary>
    public static string StatusText(Status s) => s switch
    {
        Status.Ok => "● OK",
        Status.Watch => "▲ WATCH",
        Status.Fault => "■ FAULT",
        _ => "· INFO",
    };

    /// <summary>Label and value on one line, value on the right in monospace.</summary>
    public static Grid KeyValue(string key, Label value)
    {
        var g = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 10 };
        g.Add(Body(key));
        value.HorizontalTextAlignment = TextAlignment.End;
        g.Add(value, 1, 0);
        return g;
    }

    public static Button Button(string text, EventHandler onClick, bool filled = false)
    {
        var b = new Button
        {
            Text = text, FontSize = 14, HeightRequest = 48, CornerRadius = Math.Min(Radius, 24),
            BackgroundColor = filled ? Color.FromArgb("#161616") : Colors.Transparent,
            TextColor = Text, BorderColor = Color.FromArgb("#2E2E2E"), BorderWidth = 1,
        };
        b.Clicked += onClick;
        return b;
    }

    /// <summary>The gear in a page header that opens Appearance.</summary>
    public static View AppearanceButton()
    {
        var b = new Button
        {
            Text = "Look", FontSize = 12, HeightRequest = 40, Padding = new Thickness(12, 0), CornerRadius = 20,
            BackgroundColor = Colors.Transparent, TextColor = Muted, BorderColor = Color.FromArgb("#2E2E2E"), BorderWidth = 1,
        };
        b.Clicked += async (_, _) => { try { await Shell.Current.GoToAsync(nameof(Pages.AppearancePage)); } catch { } };
        return b;
    }

    /// <summary>One $22 read: the data bytes after "62 hi lo", or null.</summary>
    public static async Task<byte[]?> ReadDidAsync(Services.IScantoolService scantool, uint req, uint rsp, ushort did, int timeoutMs = 600)
    {
        try
        {
            var r = await scantool.RequestModuleAsync(req, rsp, new byte[] { 0x22, (byte)(did >> 8), (byte)did }, timeoutMs, ObdProtocol.HSCAN);
            if (!r.IsPositive || r.Payload.Length < 4 || r.Payload[0] != 0x62 || r.Payload[1] != (byte)(did >> 8) || r.Payload[2] != (byte)did)
                return null;
            return r.Payload[3..];
        }
        catch { return null; }
    }
}
