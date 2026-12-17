using Syncfusion.Maui.Toolkit.Shimmer;

namespace GTScan.Controls;

/// <summary>
/// ui2: a Syncfusion (Toolkit) shimmer placeholder laid over a page's content while a slow job runs
/// (module identify, ECM probe, bin load, archive rebuild), so the page shows the shape of what is
/// coming instead of a blank area or stale values. Put it in the same grid cell as the content.
/// </summary>
public static class ShimmerKit
{
    public static SfShimmer Overlay(ShimmerType type = ShimmerType.Article, double height = 260) => new()
    {
        Type = type,
        IsActive = false,
        IsVisible = false,
        InputTransparent = true,
        HeightRequest = height,
        VerticalOptions = LayoutOptions.Start,
        BackgroundColor = UiKit.Bg,
        Fill = UiKit.Card2,
        WaveColor = UiKit.Edge,
    };

    public static void Show(SfShimmer shimmer, bool on)
    {
        try
        {
            shimmer.IsVisible = on;
            shimmer.IsActive = on;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Shimmer: {ex.Message}"); }
    }
}
