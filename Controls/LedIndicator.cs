using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace GTScan.Controls;

/// <summary>
/// A high-contrast automotive dashboard LED indicator with glowing shadow effect.
/// </summary>
public class LedIndicator : ContentView
{
    public static readonly BindableProperty IsOnProperty =
        BindableProperty.Create(
            nameof(IsOn),
            typeof(bool),
            typeof(LedIndicator),
            false,
            propertyChanged: (bindable, oldValue, newValue) => ((LedIndicator)bindable).UpdateVisualState());

    public static readonly BindableProperty ActiveColorProperty =
        BindableProperty.Create(
            nameof(ActiveColor),
            typeof(Color),
            typeof(LedIndicator),
            Color.FromArgb("#00E676"), // Neon Green default
            propertyChanged: (bindable, oldValue, newValue) => ((LedIndicator)bindable).UpdateVisualState());

    public static readonly BindableProperty OffColorProperty =
        BindableProperty.Create(
            nameof(OffColor),
            typeof(Color),
            typeof(LedIndicator),
            Color.FromArgb("#1B1B1B"), // Dim Charcoal default
            propertyChanged: (bindable, oldValue, newValue) => ((LedIndicator)bindable).UpdateVisualState());

    public static readonly BindableProperty OffStrokeColorProperty =
        BindableProperty.Create(
            nameof(OffStrokeColor),
            typeof(Color),
            typeof(LedIndicator),
            Color.FromArgb("#333333"),
            propertyChanged: (bindable, oldValue, newValue) => ((LedIndicator)bindable).UpdateVisualState());

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(
            nameof(Text),
            typeof(string),
            typeof(LedIndicator),
            string.Empty,
            propertyChanged: (bindable, oldValue, newValue) => ((LedIndicator)bindable)._label.Text = (string)newValue);

    public static readonly BindableProperty LedSizeProperty =
        BindableProperty.Create(
            nameof(LedSize),
            typeof(double),
            typeof(LedIndicator),
            12.0,
            propertyChanged: (bindable, oldValue, newValue) =>
            {
                var ctrl = (LedIndicator)bindable;
                double size = (double)newValue;
                ctrl._ellipse.WidthRequest = size;
                ctrl._ellipse.HeightRequest = size;
            });

    public static readonly BindableProperty GlowRadiusProperty =
        BindableProperty.Create(
            nameof(GlowRadius),
            typeof(float),
            typeof(LedIndicator),
            8.0f,
            propertyChanged: (bindable, oldValue, newValue) => ((LedIndicator)bindable).UpdateVisualState());

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    public Color ActiveColor
    {
        get => (Color)GetValue(ActiveColorProperty);
        set => SetValue(ActiveColorProperty, value);
    }

    public Color OffColor
    {
        get => (Color)GetValue(OffColorProperty);
        set => SetValue(OffColorProperty, value);
    }

    public Color OffStrokeColor
    {
        get => (Color)GetValue(OffStrokeColorProperty);
        set => SetValue(OffStrokeColorProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public double LedSize
    {
        get => (double)GetValue(LedSizeProperty);
        set => SetValue(LedSizeProperty, value);
    }

    public float GlowRadius
    {
        get => (float)GetValue(GlowRadiusProperty);
        set => SetValue(GlowRadiusProperty, value);
    }

    private readonly Ellipse _ellipse;
    private readonly Label _label;
    private readonly HorizontalStackLayout _layout;

    public LedIndicator()
    {
        _ellipse = new Ellipse
        {
            WidthRequest = LedSize,
            HeightRequest = LedSize,
            StrokeThickness = 1.5,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center
        };

        _label = new Label
        {
            Text = Text,
            FontSize = 11,
            FontAttributes = FontAttributes.Bold,
            TextColor = Color.FromArgb("#6B7A90"),
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(6, 0, 0, 0)
        };

        _layout = new HorizontalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { _ellipse, _label }
        };

        Content = _layout;
        UpdateVisualState();
    }

    private void UpdateVisualState()
    {
        if (_ellipse == null) return;

        if (IsOn)
        {
            _ellipse.Fill = new SolidColorBrush(ActiveColor);
            _ellipse.Stroke = new SolidColorBrush(ActiveColor);
            _ellipse.Shadow = new Shadow
            {
                Brush = new SolidColorBrush(ActiveColor),
                Radius = GlowRadius,
                Opacity = 0.95f,
                Offset = new Point(0, 0)
            };
            _label.TextColor = Colors.White;
        }
        else
        {
            _ellipse.Fill = new SolidColorBrush(OffColor);
            _ellipse.Stroke = new SolidColorBrush(OffStrokeColor);
            _ellipse.Shadow = new Shadow { Opacity = 0f };
            _label.TextColor = Color.FromArgb("#6B7A90");
        }
    }
}
