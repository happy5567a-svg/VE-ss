using System.Threading.Tasks;
using Microsoft.Maui.Controls;

namespace GTScan.Controls;

/// <summary>
/// A two-sided card. Tap it to flip between <see cref="Front"/> and <see cref="Back"/>
/// with a Y-axis rotation. Both sides are supplied as views in XAML; only one is shown
/// at a time. Fully self-contained: a flip that is interrupted resets cleanly.
/// </summary>
public class FlipCard : ContentView
{
    public static readonly BindableProperty FrontProperty =
        BindableProperty.Create(nameof(Front), typeof(View), typeof(FlipCard), null,
            propertyChanged: (b, _, __) => ((FlipCard)b).Rebuild());

    public static readonly BindableProperty BackProperty =
        BindableProperty.Create(nameof(Back), typeof(View), typeof(FlipCard), null,
            propertyChanged: (b, _, __) => ((FlipCard)b).Rebuild());

    public View? Front
    {
        get => (View?)GetValue(FrontProperty);
        set => SetValue(FrontProperty, value);
    }

    public View? Back
    {
        get => (View?)GetValue(BackProperty);
        set => SetValue(BackProperty, value);
    }

    private readonly Grid _root = new();
    private bool _showingBack;
    private bool _busy;

    public FlipCard()
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, __) => await FlipAsync();
        GestureRecognizers.Add(tap);
        Content = _root;
    }

    private void Rebuild()
    {
        _root.Children.Clear();
        if (Front != null)
        {
            Front.IsVisible = !_showingBack;
            _root.Children.Add(Front);
        }
        if (Back != null)
        {
            Back.IsVisible = _showingBack;
            _root.Children.Add(Back);
        }
    }

    public async Task FlipAsync()
    {
        if (_busy || Front == null || Back == null) return;
        _busy = true;
        try
        {
            await this.RotateYToAsync(90, 150, Easing.CubicIn);
            _showingBack = !_showingBack;
            Front.IsVisible = !_showingBack;
            Back.IsVisible = _showingBack;
            // Start the second half from the mirrored angle so the revealed side
            // isn't shown back-to-front.
            RotationY = -90;
            await this.RotateYToAsync(0, 150, Easing.CubicOut);
        }
        catch
        {
            RotationY = 0;
        }
        finally
        {
            _busy = false;
        }
    }
}
