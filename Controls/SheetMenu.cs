using Syncfusion.Maui.Toolkit.BottomSheet;

namespace GTScan.Controls;

/// <summary>
/// A bottom-sheet action menu that replaces <c>DisplayActionSheet</c> for choosing from a
/// list of options. Construct one per page after <c>InitializeComponent()</c>; it wraps the
/// page's content in an <see cref="SfBottomSheet"/> once and is reused for every menu.
///
/// <code>
///   _menu = new SheetMenu(this);
///   string? pick = await _menu.ShowAsync("Export as…", "CSV", "Text");
/// </code>
///
/// Returns the chosen option's text, or <c>null</c> if the sheet was dismissed (tap outside
/// or swipe down). Options whose text is <c>null</c>/blank render as a divider.
/// </summary>
public sealed class SheetMenu
{
    private readonly SfBottomSheet _sheet;
    private TaskCompletionSource<string?>? _pending;

    public SheetMenu(ContentPage page)
    {
        var original = page.Content;
        page.Content = null;

        _sheet = new SfBottomSheet
        {
            Content = original,
            IsModal = true,
            ShowGrabber = true,
            CollapseOnOverlayTap = false,
            AllowedState = BottomSheetAllowedState.HalfExpanded,
            CornerRadius = new CornerRadius(22, 22, 0, 0),
            ContentPadding = new Thickness(0),
            Background = new SolidColorBrush(Color.FromArgb("#0E1118")),
            GrabberBackground = new SolidColorBrush(Color.FromArgb("#2A3346")),
        };

        page.Content = _sheet;

        _sheet.StateChanged += (_, e) =>
        {
            if (e.NewState == BottomSheetState.Hidden)
                _pending?.TrySetResult(null);
        };
    }

    public Task<string?> ShowAsync(string title, params string[] options)
        => ShowAsync(title, null, options);

    public Task<string?> ShowAsync(string title, string? subtitle, IReadOnlyList<string> options)
    {
        // Any menu still open resolves to null before a new one opens.
        _pending?.TrySetResult(null);
        _pending = new TaskCompletionSource<string?>();

        _sheet.BottomSheetContent = BuildContent(title, subtitle, options);

        // Grow the sheet with the option count, but keep it within a sensible band.
        int rows = options.Count + (string.IsNullOrEmpty(subtitle) ? 0 : 1);
        _sheet.HalfExpandedRatio = Math.Clamp(0.24 + rows * 0.085, 0.3, 0.9);

        _sheet.Show();
        return _pending.Task;
    }

    private View BuildContent(string title, string? subtitle, IReadOnlyList<string> options)
    {
        var stack = new VerticalStackLayout { Spacing = 4, Padding = new Thickness(18, 6, 18, 24) };

        stack.Add(new Label
        {
            Text = title,
            FontSize = 17,
            FontAttributes = FontAttributes.Bold,
            TextColor = Color.FromArgb("#EAF2FF"),
            Margin = new Thickness(0, 4, 0, subtitle is null ? 10 : 2),
        });

        if (!string.IsNullOrEmpty(subtitle))
            stack.Add(new Label
            {
                Text = subtitle,
                FontSize = 12,
                TextColor = Color.FromArgb("#8A94A6"),
                Margin = new Thickness(0, 0, 0, 10),
            });

        foreach (var option in options)
        {
            if (string.IsNullOrWhiteSpace(option))
            {
                stack.Add(new BoxView { HeightRequest = 1, Color = Color.FromArgb("#1C2230"), Margin = new Thickness(0, 4) });
                continue;
            }

            string captured = option;
            var row = new Border
            {
                BackgroundColor = Color.FromArgb("#141A26"),
                Stroke = Color.FromArgb("#1C2230"),
                StrokeThickness = 1,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(12) },
                Padding = new Thickness(16, 14),
                Margin = new Thickness(0, 3),
                Content = new Label
                {
                    Text = captured,
                    FontSize = 15,
                    TextColor = Color.FromArgb("#EAF2FF"),
                    VerticalTextAlignment = TextAlignment.Center,
                },
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                _pending?.TrySetResult(captured);
                _sheet.Close();
            };
            row.GestureRecognizers.Add(tap);
            stack.Add(row);
        }

        return new ScrollView { Content = stack };
    }
}
