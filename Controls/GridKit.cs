using Syncfusion.Maui.DataGrid;

namespace GTScan.Controls;

/// <summary>
/// vin2: one look for every Syncfusion data grid (the Logger's UDS table set the style): theme
/// colours, tap a header to sort, the filter icon on each header, and the header row fixed while
/// the rows scroll (each grid gets a bounded height, so it scrolls itself).
/// </summary>
public static class GridKit
{
    public static DataGridStyle Style() => new()
    {
        HeaderRowBackground = UiKit.Card2,
        HeaderRowTextColor = UiKit.Cyan,
        HeaderRowFontSize = 12,
        RowBackground = UiKit.Card,
        AlternateRowBackground = UiKit.Card2,
        RowTextColor = UiKit.Text,
        RowFontSize = 12,
        GridLineColor = UiKit.Edge,
        HeaderGridLineColor = UiKit.Edge,
        SortIconColor = UiKit.Cyan,
    };

    /// <summary>Applies the shared settings to a grid declared in XAML.</summary>
    public static SfDataGrid Apply(SfDataGrid g)
    {
        g.AutoGenerateColumnsMode = AutoGenerateColumnsMode.None;
        g.SortingMode = DataGridSortingMode.Single;
        g.AllowFiltering = true;
        g.SelectionMode = DataGridSelectionMode.None;
        // Android font scaling makes 12 pt text taller than a 34 px row: text columns rendered as clipped
        // slivers (DTC and Mode 06 grids). Rows sized for scaled text, plus a little padding.
        double scale = 1.0;
        try { scale = Math.Max(1.0, FontScale()); } catch { }
        g.RowHeight = Math.Ceiling(Row * scale);
        g.HeaderRowHeight = Math.Ceiling(Header * scale);
        g.DefaultStyle = Style();
        return g;
    }

    private const double Row = 48, Header = 48;

    /// <summary>The user's system font scale (Android "Font size"), 1.0 elsewhere.</summary>
    private static double FontScale()
    {
#if ANDROID
        return Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1f;
#else
        return 1.0;
#endif
    }

    public static SfDataGrid Make() => Apply(new SfDataGrid { ColumnWidthMode = ColumnWidthMode.Auto });

    public static DataGridTextColumn Text(string mapping, string header, string? format = null) =>
        new() { MappingName = mapping, HeaderText = header, Format = format ?? "" };

    /// <summary>Height for <paramref name="rows"/> rows plus the header, capped so long lists scroll inside the grid.</summary>
    public static double HeightFor(int rows, int maxRows = 12)
    {
        double sc = 1.0;
        try { sc = Math.Max(1.0, FontScale()); } catch { }
        return Math.Ceiling(Header * sc) + Math.Clamp(rows, 1, maxRows) * Math.Ceiling(Row * sc) + 2;
    }
}
