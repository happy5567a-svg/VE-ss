using System.Collections;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace GTScan.Controls;

/// <summary>
/// A reusable checklist component displaying required vehicle states and pre-conditions
/// with visual checkmark indicators for safe bi-directional diagnostic routines.
/// </summary>
public class PreconditionChecklist : ContentView
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(
            nameof(Title),
            typeof(string),
            typeof(PreconditionChecklist),
            "⚠️ MANDATORY PRE-CONDITIONS:",
            propertyChanged: (bindable, oldValue, newValue) => ((PreconditionChecklist)bindable)._titleLabel.Text = (string)newValue);

    public static readonly BindableProperty TitleColorProperty =
        BindableProperty.Create(
            nameof(TitleColor),
            typeof(Color),
            typeof(PreconditionChecklist),
            Color.FromArgb("#F87171"),
            propertyChanged: (bindable, oldValue, newValue) => ((PreconditionChecklist)bindable)._titleLabel.TextColor = (Color)newValue);

    public static readonly BindableProperty CheckmarkColorProperty =
        BindableProperty.Create(
            nameof(CheckmarkColor),
            typeof(Color),
            typeof(PreconditionChecklist),
            Color.FromArgb("#34D399"),
            propertyChanged: (bindable, oldValue, newValue) => ((PreconditionChecklist)bindable).RebuildItems());

    public static readonly BindableProperty ItemTextColorProperty =
        BindableProperty.Create(
            nameof(ItemTextColor),
            typeof(Color),
            typeof(PreconditionChecklist),
            Color.FromArgb("#A0AEC0"),
            propertyChanged: (bindable, oldValue, newValue) => ((PreconditionChecklist)bindable).RebuildItems());

    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(
            nameof(ItemsSource),
            typeof(IEnumerable),
            typeof(PreconditionChecklist),
            null,
            propertyChanged: (bindable, oldValue, newValue) => ((PreconditionChecklist)bindable).RebuildItems());

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public Color TitleColor
    {
        get => (Color)GetValue(TitleColorProperty);
        set => SetValue(TitleColorProperty, value);
    }

    public Color CheckmarkColor
    {
        get => (Color)GetValue(CheckmarkColorProperty);
        set => SetValue(CheckmarkColorProperty, value);
    }

    public Color ItemTextColor
    {
        get => (Color)GetValue(ItemTextColorProperty);
        set => SetValue(ItemTextColorProperty, value);
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    private readonly Label _titleLabel;
    private readonly VerticalStackLayout _itemsStack;
    private readonly VerticalStackLayout _rootLayout;

    public PreconditionChecklist()
    {
        _titleLabel = new Label
        {
            Text = Title,
            FontSize = 10,
            FontAttributes = FontAttributes.Bold,
            TextColor = TitleColor
        };

        _itemsStack = new VerticalStackLayout
        {
            Spacing = 4
        };

        _rootLayout = new VerticalStackLayout
        {
            Spacing = 6,
            Children = { _titleLabel, _itemsStack }
        };

        Content = _rootLayout;
        RebuildItems();
    }

    private void RebuildItems()
    {
        if (_itemsStack == null) return;
        _itemsStack.Children.Clear();

        if (ItemsSource == null) return;

        foreach (var item in ItemsSource)
        {
            string text = item?.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text)) continue;

            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = GridLength.Star }
                },
                ColumnSpacing = 6,
                Margin = new Thickness(0, 2)
            };

            var check = new Label
            {
                Text = "✓",
                TextColor = CheckmarkColor,
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
                VerticalOptions = LayoutOptions.Center
            };
            Grid.SetColumn(check, 0);

            var label = new Label
            {
                Text = text,
                TextColor = ItemTextColor,
                FontSize = 11,
                LineBreakMode = LineBreakMode.WordWrap,
                VerticalOptions = LayoutOptions.Center
            };
            Grid.SetColumn(label, 1);

            row.Children.Add(check);
            row.Children.Add(label);

            _itemsStack.Children.Add(row);
        }
    }
}
